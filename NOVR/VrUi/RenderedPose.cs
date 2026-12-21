using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace NOVR.VrUi.HarmonyPatches;

/// <summary>
/// The pose a camera is actually rendered from in the headset: the centre of the two XR eye
/// poses the display returns for it, cached per frame. Falls back to the camera's transform when
/// XR gives nothing (flat screen, display not running).
/// </summary>
internal static class RenderedPose
{
    private static readonly List<XRDisplaySubsystem> Displays = new();
    private static XRDisplaySubsystem? _display;

    private static readonly Dictionary<Camera, (int Frame, Vector3 Position, Quaternion Rotation)> Cache = new();
    private static readonly Dictionary<Camera, float> NextLog = new();

    public static Vector3 TransformDirection(Camera camera, Vector3 localDirection)
    {
        Get(camera, out _, out var rotation);
        return rotation * localDirection;
    }

    public static Vector3 InverseTransformDirection(Camera camera, Vector3 worldDirection)
    {
        Get(camera, out _, out var rotation);
        return Quaternion.Inverse(rotation) * worldDirection;
    }

    public static Vector3 InverseTransformPoint(Camera camera, Vector3 worldPosition)
    {
        Get(camera, out var position, out var rotation);
        return Quaternion.Inverse(rotation) * (worldPosition - position);
    }

    public static void Get(Camera camera, out Vector3 position, out Quaternion rotation)
    {
        if (Cache.TryGetValue(camera, out var cached) && cached.Frame == Time.frameCount)
        {
            position = cached.Position;
            rotation = cached.Rotation;
            return;
        }

        var t = camera.transform;
        position = t.position;
        rotation = t.rotation;

        if (camera.stereoEnabled && TryGetEyeCentre(camera, out var eyePosition, out var eyeForward, out var eyeUp) &&
            (eyePosition - position).sqrMagnitude < 25f)
        {
            if (!NextLog.TryGetValue(camera, out var nextLog) || Time.unscaledTime >= nextLog)
            {
                NextLog[camera] = Time.unscaledTime + 10f;
                Debug.Log($"[NOVR] Rendered pose of '{camera.name}': {(eyePosition - position).magnitude:F3} m and " +
                          $"{Vector3.Angle(eyeForward, t.forward):F1} deg from its transform.");
            }

            position = eyePosition;
            rotation = Quaternion.LookRotation(eyeForward, eyeUp);
        }

        if (Cache.Count > 8) Cache.Clear();
        Cache[camera] = (Time.frameCount, position, rotation);
    }

    private static bool TryGetEyeCentre(Camera camera, out Vector3 position, out Vector3 forward, out Vector3 up)
    {
        position = Vector3.zero;
        forward = Vector3.forward;
        up = Vector3.up;
        if (!XRSettings.enabled) return false;

        if (_display == null || !_display.running)
        {
            _display = null;
            SubsystemManager.GetSubsystems(Displays);
            foreach (var display in Displays)
            {
                if (display != null && display.running)
                {
                    _display = display;
                    break;
                }
            }
        }

        if (_display == null) return false;

        var positionSum = Vector3.zero;
        var forwardSum = Vector3.zero;
        var upSum = Vector3.zero;
        var count = 0;
        var passes = _display.GetRenderPassCount();
        for (var p = 0; p < passes; p++)
        {
            _display.GetRenderPass(p, out var pass);
            var parameters = pass.GetRenderParameterCount();
            for (var i = 0; i < parameters; i++)
            {
                pass.GetRenderParameter(camera, i, out var parameter);
                var cameraToWorld = parameter.view.inverse;
                var f = -(Vector3)cameraToWorld.GetColumn(2);
                var u = (Vector3)cameraToWorld.GetColumn(1);
                if (f.sqrMagnitude < 1e-6f) continue;
                positionSum += (Vector3)cameraToWorld.GetColumn(3);
                forwardSum += f.normalized;
                upSum += u.normalized;
                count++;
            }
        }

        if (count == 0 || forwardSum.sqrMagnitude < 1e-6f) return false;
        position = positionSum / count;
        forward = forwardSum.normalized;
        up = upSum.sqrMagnitude > 1e-6f ? upSum.normalized : Vector3.up;
        return true;
    }
}
