using NOVR;
using NOVR.VrUi;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR;

namespace NoMapOverhaul.Vr;

/// <summary>
/// NOVR adaptation. The original mod assumes the full map sits on a screen-space overlay canvas, where a world position
/// is a screen pixel and the mouse is the pointer. In VR NOVR turns the map into a world-space canvas drawn by its HUD
/// camera and drives it with the VR cursor (mouse or controller laser). This class gives the mod one consistent
/// "screen" in both cases: on a flat screen it is the real screen, in VR it is the map's root canvas in its own units
/// (bottom-left origin), which keeps the original layout maths intact.
/// </summary>
internal static class MapScreen
{
    private static Canvas? _root;
    private static RectTransform? _rootRect;

    /// <summary>Per frame, from the host: the canvas the full map lives on.</summary>
    public static void Bind(DynamicMap? map)
    {
        var canvas = map != null ? map.GetComponentInParent<Canvas>() : null;
        canvas = canvas != null ? canvas.rootCanvas : null;
        if (!ReferenceEquals(canvas, _root))
        {
            _root = canvas;
            _rootRect = canvas != null ? (RectTransform)canvas.transform : null;
        }

        if (_boundFrame != Time.frameCount)
        {
            _boundFrame = Time.frameCount;
            _triggerWasHeld = _triggerHeldThisFrame;
            _triggerHeldThisFrame = TriggerHeld;
        }
    }

    /// <summary>True when the map is on a VR world-space canvas and the VR cursor is the pointer.</summary>
    public static bool Vr =>
        XRSettings.enabled && _root != null && _root.renderMode != RenderMode.ScreenSpaceOverlay &&
        VrUiCursor.I != null && APIBus.CockpitHudCamera != null;

    public static float Width => Vr ? _rootRect!.rect.width : Screen.width;

    public static float Height => Vr ? _rootRect!.rect.height : Screen.height;

    /// <summary>The pointer on this screen.</summary>
    public static Vector2 Mouse
    {
        get
        {
            if (!Vr)
            {
                return Input.mousePosition;
            }

            var cursor = VrUiCursor.I!;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_rootRect!, cursor.GetScreenPoint(), APIBus.CockpitHudCamera, out var local);
            return LocalToScreen(local);
        }
    }

    /// <summary>The pointer in the event system's terms (real pixels of the camera the canvas is raycast with).</summary>
    public static Vector2 EventPointer => Vr ? VrUiCursor.I!.GetScreenPoint() : (Vector2)Input.mousePosition;

    /// <summary>A world position on the map's canvas as a point on this screen.</summary>
    public static Vector2 ToScreen(Vector3 world)
    {
        if (!Vr)
        {
            return world;
        }

        return LocalToScreen(_rootRect!.InverseTransformPoint(world));
    }

    /// <summary>A point on this screen as a world position on the map's canvas plane.</summary>
    public static Vector3 ToWorld(Vector2 screen)
    {
        if (!Vr)
        {
            return new Vector3(screen.x, screen.y, 0f);
        }

        var rect = _rootRect!.rect;
        return _rootRect.TransformPoint(new Vector3(screen.x + rect.xMin, screen.y + rect.yMin, 0f));
    }

    /// <summary>A transform's scale in screen pixels per local unit.</summary>
    public static float Scale(Transform transform)
    {
        var scale = transform.lossyScale.x;
        return Vr ? scale / Mathf.Max(_rootRect!.lossyScale.x, 1e-9f) : scale;
    }

    /// <summary>The pointer in <paramref name="rect"/>'s local space.</summary>
    public static Vector2 PointerIn(RectTransform rect) => rect.InverseTransformPoint(ToWorld(Mouse));

    /// <summary>The left button (or the VR controller trigger) is held.</summary>
    public static bool Button0 => Input.GetMouseButton(0) || (Vr && VrUiCursor.I!.IsControllerTriggerHeld);

    /// <summary>The left button (or the VR controller trigger) went down this frame.</summary>
    public static bool Button0Down => Input.GetMouseButtonDown(0) || (TriggerHeld && !_triggerWasHeld);

    private static bool TriggerHeld => Vr && VrUiCursor.I!.IsControllerTriggerHeld;

    private static bool _triggerWasHeld;
    private static bool _triggerHeldThisFrame;
    private static int _boundFrame = -1;

    /// <summary>Whether the pointer is over <paramref name="rect"/>, for hover checks NOVR's simplified pointer events miss.</summary>
    public static bool Over(RectTransform rect) =>
        rect.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(rect, EventPointer, Vr ? APIBus.CockpitHudCamera : null);

    private static Vector2 LocalToScreen(Vector3 local)
    {
        var rect = _rootRect!.rect;
        return new Vector2(local.x - rect.xMin, local.y - rect.yMin);
    }
}

/// <summary>
/// NOVR's VR pointer sends enter and down events to the nearest ancestor with a click handler; this marks the map
/// tools' pointer catcher as such so it receives them itself.
/// </summary>
internal sealed class VrEventRoot : MonoBehaviour, IPointerClickHandler
{
    void IPointerClickHandler.OnPointerClick(PointerEventData eventData)
    {
    }
}
