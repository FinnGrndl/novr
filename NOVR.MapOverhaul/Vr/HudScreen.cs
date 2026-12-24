using NOVR;
using UnityEngine;
using UnityEngine.XR;

namespace NoMapOverhaul.Vr;

/// <summary>
/// NOVR adaptation for everything the mod draws in the 3D view. The original places HUD texts and lines in screen
/// pixels on the game's screen-space HUD canvas. In VR NOVR draws that canvas with its HUD camera and places the
/// game's own markers on a sphere <see cref="Distance"/> away in that camera's space, along the direction the marker
/// has from the main (head) camera. This class gives the mod a virtual screen there: a plane <see cref="Distance"/>
/// in front of the HUD camera, as many virtual pixels across as the real screen, seen through
/// <see cref="FieldOfView"/>. A point projected onto it and placed back from it lands in the same direction the game's
/// markers use, so the mod's labels line up with them; pixel offsets keep the original layout.
/// </summary>
internal static class HudScreen
{
    /// <summary>NOVR's HUD distance (VrHudProjectionHelper.HudDistance).</summary>
    public const float Distance = 1000f;

    private const float MinFieldOfView = 90f;

    public static bool Vr => XRSettings.enabled && APIBus.MainCamera != null && APIBus.CockpitHudCamera != null;

    public static float Width => Screen.width;

    public static float Height => Screen.height;

    /// <summary>The vertical field of view of the virtual screen: at least <see cref="MinFieldOfView"/>, so labels a little off the centre still show.</summary>
    public static float FieldOfView(Camera camera) => Vr ? Mathf.Max(camera.fieldOfView, MinFieldOfView) : camera.fieldOfView;

    /// <summary>Half the screen height over the tangent of half the vertical field of view, in pixels.</summary>
    public static float Focal(Camera camera) => Height * 0.5f / Mathf.Tan(FieldOfView(camera) * 0.5f * Mathf.Deg2Rad);

    /// <summary>Like <see cref="Camera.WorldToScreenPoint(Vector3)"/>; in VR, on the virtual screen. Z is the depth, negative behind.</summary>
    public static Vector3 WorldToScreen(Camera camera, Vector3 world)
    {
        if (!Vr)
        {
            return camera.WorldToScreenPoint(world);
        }

        var local = APIBus.MainCamera.transform.InverseTransformPoint(world);
        if (local.z <= 1e-4f)
        {
            return new Vector3(0f, 0f, local.z <= 0f ? local.z : -1f);
        }

        var focal = Focal(camera);
        return new Vector3(Width * 0.5f + local.x / local.z * focal, Height * 0.5f + local.y / local.z * focal, local.z);
    }

    /// <summary>World size of one virtual pixel on the plane (1 on a flat screen, where world units are pixels).</summary>
    public static float PixelWorldSize(Camera camera) => Vr ? Distance / Focal(camera) : 1f;

    /// <summary>A virtual screen point as a world position in the HUD camera's space (a flat screen: the point itself).</summary>
    public static Vector3 ScreenToWorld(Camera camera, Vector2 screen)
    {
        if (!Vr)
        {
            return new Vector3(screen.x, screen.y, 0f);
        }

        var size = PixelWorldSize(camera);
        return APIBus.CockpitHudCamera.transform.TransformPoint(
            new Vector3((screen.x - Width * 0.5f) * size, (screen.y - Height * 0.5f) * size, Distance));
    }

    /// <summary>Puts a HUD element at a screen point, facing the HUD camera in VR.</summary>
    public static void Place(Transform transform, Camera camera, Vector2 screen)
    {
        var position = ScreenToWorld(camera, screen);
        if (transform.position != position)
        {
            transform.position = position;
        }

        if (Vr)
        {
            var rotation = APIBus.CockpitHudCamera.transform.rotation;
            if (transform.rotation != rotation)
            {
                transform.rotation = rotation;
            }
        }
    }

    /// <summary>Screen pixels per local unit of <paramref name="transform"/> (its lossy scale on a flat screen).</summary>
    public static float PixelScale(Transform transform, Camera camera) => transform.lossyScale.y / PixelWorldSize(camera);

    /// <summary>
    /// In VR, lays a container out over the virtual screen: one local unit a pixel, turned with the HUD camera, its origin
    /// on the screen's centre or bottom-left corner, on its parent's layer so NOVR's HUD camera draws it. Returns the
    /// container's pixels per local unit, which is 1 in VR.
    /// </summary>
    public static bool FitRoot(Transform root, Camera camera, bool centered)
    {
        if (!Vr)
        {
            return false;
        }

        var hud = APIBus.CockpitHudCamera.transform;
        root.SetPositionAndRotation(ScreenToWorld(camera, centered ? new Vector2(Width * 0.5f, Height * 0.5f) : Vector2.zero), hud.rotation);
        var parentScale = root.parent != null ? root.parent.lossyScale.x : 1f;
        var local = PixelWorldSize(camera) / Mathf.Max(parentScale, 1e-12f);
        if (Mathf.Abs(root.localScale.x - local) > local * 1e-4f)
        {
            root.localScale = new Vector3(local, local, local);
        }

        if (root.parent != null)
        {
            SetLayer(root, root.parent.gameObject.layer);
        }

        return true;
    }

    private static void SetLayer(Transform transform, int layer)
    {
        if (transform.gameObject.layer != layer)
        {
            transform.gameObject.layer = layer;
        }

        foreach (Transform child in transform)
        {
            SetLayer(child, layer);
        }
    }
}
