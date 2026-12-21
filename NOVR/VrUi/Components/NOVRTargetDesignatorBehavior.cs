using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace NOVR.VrUi.SpecialBehavior;

/// <summary>
/// Places the target designator diamond (the look-to-select aim point) at the centre of what the
/// headset actually shows.
///
/// The HUD layer is rendered with the XR display's own per-eye view matrices for the HUD camera,
/// not with the camera's transform. The transform is posed separately from NOVR's headset data
/// (recenter yaw, and a frame earlier than the late-latched render pose), so a diamond aimed
/// along the transform drifted away from the real view centre, most of all after an in-game
/// recenter and while turning the head. The direction is therefore read from the same render
/// parameters the HUD pass draws with, averaged over both eyes; the transform is only the
/// fallback when the display gives none.
/// </summary>
public class NOVRTargetDesignatorBehavior : UIRenderedCanvasBehavior
{
    private const float Offset = 1000f;

    private static readonly List<XRDisplaySubsystem> Displays = new();
    private static XRDisplaySubsystem? _display;
    private float _nextLog;

    private void LateUpdate()
    {
        var hudCamera = APIBus.CockpitHudCamera;
        if (hudCamera == null) return;

        var fromRender = TryGetRenderedForward(hudCamera, out var forward);
        if (!fromRender) forward = hudCamera.transform.forward;

        var overshoot = ModConfiguration.Instance.TargetDesignatorOvershoot.Value;
        var rotation = Quaternion.LookRotation(forward, hudCamera.transform.up);
        transform.rotation = Quaternion.SlerpUnclamped(Quaternion.identity, rotation, overshoot);
        transform.position = transform.forward * Offset;

        if (Time.unscaledTime >= _nextLog)
        {
            _nextLog = Time.unscaledTime + 10f;
            Debug.Log($"[NOVR] Target designator: from {(fromRender ? "XR render pose" : "camera transform")}, " +
                      $"{Vector3.Angle(forward, hudCamera.transform.forward):F1} deg off the HUD camera transform, " +
                      $"{Vector3.Angle(forward, APIBus.CockpitHudReference.transform.forward):F1} deg off the HMD panel centre.");
        }
    }

    private static bool TryGetRenderedForward(Camera camera, out Vector3 forward)
    {
        forward = Vector3.forward;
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

        var sum = Vector3.zero;
        var count = 0;
        var passes = _display.GetRenderPassCount();
        for (var p = 0; p < passes; p++)
        {
            _display.GetRenderPass(p, out var pass);
            var parameters = pass.GetRenderParameterCount();
            for (var i = 0; i < parameters; i++)
            {
                pass.GetRenderParameter(camera, i, out var parameter);
                // View matrices look down -Z; the eye's forward in world is the inverse's -Z.
                var eyeForward = -parameter.view.inverse.GetColumn(2);
                var v = new Vector3(eyeForward.x, eyeForward.y, eyeForward.z);
                if (v.sqrMagnitude < 1e-6f) continue;
                sum += v.normalized;
                count++;
            }
        }

        if (count == 0 || sum.sqrMagnitude < 1e-6f) return false;
        forward = sum.normalized;
        return true;
    }
}
