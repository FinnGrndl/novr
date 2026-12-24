using System.Reflection;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;

namespace NoMapOverhaul.Hud;

/// <summary>
/// The game's 3D HUD, the only HUD a player has from game 0.35 on (<c>HUDModeManager</c> defaults to it and nothing
/// switches back). Its texts are TextMeshPro meshes on the head-mounted layer (<c>PhysicalHMDCenter</c>), which the HUD's
/// own camera draws, placed in that layer's local space at the collimation distance from a screen point
/// (<c>CameraHelper.ScreenToCollimatedLocal</c>), as the game places its target and friendly labels. The mod's HUD texts
/// are made the same way, in the font and material of a game text beside them, so they read as part of the HUD. The
/// layer is switched off while the cockpit boots, which hides them with it.
/// </summary>
internal static class PhysicalHud
{
    /// <summary>TextMeshPro draws a 3D text's font size at a tenth of a local unit per point.</summary>
    public const float UnitsPerPoint = 0.1f;

    /// <summary>The layer has about a tenth as many units across the screen as the canvas HUD.</summary>
    public const float UnitsPerCanvasUnit = 0.1f;

    private static readonly FieldInfo? AimPointField = AccessTools.DeclaredField(typeof(PhysicalAirbaseOverlay), "glideslopeAimPointRenderer");

    public static bool Active => SceneSingleton<HUDModeManager>.i is { } modes && modes.IsPhysical3D;

    /// <summary>The head-mounted layer, or null outside a mission.</summary>
    public static Transform? Layer => SceneSingleton<PhysicalHMDCenter>.i is { } hmd ? hmd.transform : null;

    /// <summary>A point on the screen, in pixels, as a position on <see cref="Layer"/>.</summary>
    public static Vector3 FromScreen(Camera camera, Vector2 screen)
    {
        var root = SceneSingleton<PhysicalHUDRoot>.i;
        return camera.ScreenToCollimatedLocal(screen, root != null ? root.CollimationDistance : PhysicalHUDRoot.DefaultBaseCollimationDistance);
    }

    /// <summary>A hidden 3D text on <paramref name="parent"/> in <paramref name="style"/>'s font, material, layer and draw order.</summary>
    public static TextMeshPro NewText(string name, TextMeshPro style, Transform parent, Vector2 pivot, TextAlignmentOptions alignment)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.gameObject.layer = style.gameObject.layer;
        rect.SetParent(parent, false);
        rect.pivot = pivot;
        rect.sizeDelta = new Vector2(30f, 6f);
        var text = rect.gameObject.AddComponent<TextMeshPro>();
        text.font = style.font;
        text.fontSharedMaterial = style.fontSharedMaterial;
        text.fontStyle = style.fontStyle;
        text.fontSize = style.fontSize;
        text.sortingLayerID = style.sortingLayerID;
        text.sortingOrder = style.sortingOrder;
        text.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        text.renderer.receiveShadows = false;
        text.richText = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        text.alignment = alignment;
        text.enabled = false;
        return text;
    }

    /// <summary>
    /// A hidden flat icon on <paramref name="parent"/>, drawn with the mesh and material of the HUD's glideslope aim point
    /// (<c>PhysicalAirbaseOverlay</c>); its texture and colour are set as the game sets its own (<c>HUDMeshRendererHelper</c>).
    /// Null while the HUD has no aim point.
    /// </summary>
    public static MeshRenderer? NewIcon(string name, Transform parent)
    {
        var overlay = Layer is { } layer ? layer.GetComponentInChildren<PhysicalAirbaseOverlay>(true) : null;
        if (overlay == null || AimPointField?.GetValue(overlay) is not MeshRenderer aimPoint || aimPoint == null)
        {
            return null;
        }

        var filter = aimPoint.GetComponent<MeshFilter>();
        if (filter == null)
        {
            return null;
        }

        var icon = new GameObject(name) { layer = aimPoint.gameObject.layer };
        icon.transform.SetParent(parent, false);
        icon.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
        var renderer = icon.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = aimPoint.sharedMaterial;
        renderer.sortingLayerID = aimPoint.sortingLayerID;
        renderer.sortingOrder = aimPoint.sortingOrder;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = false;
        return renderer;
    }
}
