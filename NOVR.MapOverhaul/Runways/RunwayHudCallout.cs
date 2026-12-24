using System.Reflection;
using HarmonyLib;
using NoMapOverhaul.Drawing;
using NoMapOverhaul.Hud;
using NoMapOverhaul.MapTools;
using NuclearOption.PhysicalHUD;
using TMPro;
using NoMapOverhaul.Vr;
using UnityEngine;

namespace NoMapOverhaul.Runways;

/// <summary>
/// Pins "RWY 27" over the threshold of the nearest or targeted runway end, so an ATC call can be read
/// straight off the HUD. A targeted end adds the aircraft's distance to its threshold (<see cref="RunwayCalloutText"/>). A carrier deck gets none: its lanes are named, not numbered, and they overlap, so a number
/// worked out from its heading would be wrong as a call. The label is a clone of the game's own airbase label from <see cref="AirbaseOverlay"/>,
/// so it shares the HUD canvas, font, and visibility (it hides with the HUD and when the map is open). On the game's 3D
/// HUD the callout is a 3D text in the font of that HUD's runway label (<c>PhysicalAirbaseOverlay.runwayLabel</c>), and
/// the canvas copy stays hidden, kept as the style the map labels borrow.
/// </summary>
internal sealed class RunwayHudCallout
{
    private const float BelowThreshold = 30f;

    private static readonly FieldInfo? AirbaseLabelField = AccessTools.DeclaredField(typeof(AirbaseOverlay), "airbaseLabel");
    private static readonly FieldInfo? PhysicalLabelField = AccessTools.DeclaredField(typeof(PhysicalAirbaseOverlay), "runwayLabel");

    private readonly ModSettings _settings;
    private AirbaseOverlay? _overlay;
    private TextMeshProUGUI? _label;
    private TextMeshPro? _physicalStyle;
    private TextMeshPro? _physicalLabel;
    private float _nextSearchTime;
    private Airbase.Runway? _textRunway;
    private bool _textReverse;
    private bool _textWithName;
    private bool _textPainted;
    private string _callout = string.Empty;
    private readonly RunwayCalloutText _text = new();

    public RunwayHudCallout(ModSettings settings) => _settings = settings;

    /// <summary>False when this game version has no <c>AirbaseOverlay.airbaseLabel</c>: no callout, and map numbers keep TextMeshPro's default font.</summary>
    public static bool LabelFieldFound => AirbaseLabelField is not null;

    /// <summary>The game's HUD label style (font, material, weight), borrowed by the map labels so both read the same.</summary>
    public TextMeshProUGUI? HudStyle => _label;

    /// <summary>The 3D HUD's runway label, the style of the mod's texts on that HUD; null until the callout first draws there.</summary>
    public TextMeshPro? PhysicalHudStyle => _physicalStyle;

    /// <param name="targeted">True when <paramref name="approach"/> is the end targeted with the Runway tool, which adds its distance.</param>
    public void Render(Airbase.Runway.RunwayUsage? approach, bool targeted)
    {
        if (!EnsureLabel())
        {
            return;
        }

        TMP_Text? label = PhysicalHud.Active ? EnsurePhysicalLabel() : _label;
        TMP_Text? unused = ReferenceEquals(label, _label) ? _physicalLabel : _label;
        if (unused != null && unused.enabled) unused.enabled = false;
        if (label == null)
        {
            return;
        }

        if (!label.transform.parent.gameObject.activeInHierarchy)
        {
            if (label.enabled) label.enabled = false;
            return;
        }

        var camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (!_settings.HudCallout.Value || approach is not { } usage || usage.Runway.airbase?.AttachedAirbase == true ||
            camera == null || !GearAllowsCallout())
        {
            if (label.enabled) label.enabled = false;
            return;
        }

        var threshold = usage.GetStart();
        if (threshold == null)
        {
            if (label.enabled) label.enabled = false;
            return;
        }

        var screen = HudScreen.WorldToScreen(camera, threshold.position);
        if (screen.z <= 0f)
        {
            if (label.enabled) label.enabled = false;
            return;
        }

        var withName = _settings.HudAirbaseName.Value;
        var painted = _settings.RunwayPaintedNumbers.Value;
        if (!ReferenceEquals(_textRunway, usage.Runway) || _textReverse != usage.Reverse || _textWithName != withName || _textPainted != painted)
        {
            var (startNumber, endNumber) = RunwayMapOverlay.EndNumbers(usage.Runway, painted);
            var airbaseName = withName ? usage.Runway.airbase?.SavedAirbase?.DisplayName : null;
            _callout = RunwayNames.Callout(usage.Reverse ? endNumber : startNumber, airbaseName);
            _textRunway = usage.Runway;
            _textReverse = usage.Reverse;
            _textWithName = withName;
            _textPainted = painted;
        }

        var aircraft = targeted ? SceneSingleton<CombatHUD>.i?.aircraft : null;
        var meters = aircraft != null ? HorizontalDistance(aircraft.transform.position, threshold.position) : (float?)null;
        var unit = NavFormat.Resolve(_settings.MapToolUnits.Value, PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric);
        var text = _text.Text(_callout, meters, unit);
        if (!ReferenceEquals(text, label.text))
        {
            label.text = text;
        }

        float fontSize;
        if (label is TextMeshPro)
        {
            TransformWrites.SetLocalPosition(label.transform, PhysicalHud.FromScreen(camera, new Vector2(screen.x, screen.y - BelowThreshold)));
            fontSize = _physicalStyle != null ? _physicalStyle.fontSize : label.fontSize;
        }
        else
        {
            HudScreen.Place(label.transform, camera, new Vector2(screen.x, screen.y - BelowThreshold));
            fontSize = (int)PlayerSettings.overlayTextSize;
        }

        if (label.fontSize != fontSize) label.fontSize = fontSize;
        var color = _settings.HudColor.Value;
        if (label.color != color) label.color = color;
        if (!label.enabled) label.enabled = true;
    }

    public void Reset()
    {
        if (_label != null)
        {
            Object.Destroy(_label.gameObject);
        }

        if (_physicalLabel != null)
        {
            Object.Destroy(_physicalLabel.gameObject);
        }

        _physicalStyle = null;
        _physicalLabel = null;

        _overlay = null;
        _label = null;
        _textRunway = null;
    }

    private static float HorizontalDistance(Vector3 from, Vector3 to) => new Vector2(to.x - from.x, to.z - from.z).magnitude;

    /// <summary><c>gearDeployed</c> follows the gear lever, so the callout shows as the gear starts extending, not once it locks.</summary>
    private bool GearAllowsCallout()
    {
        if (!_settings.HudGearDownOnly.Value)
        {
            return true;
        }

        var hud = SceneSingleton<CombatHUD>.i;
        return hud != null && hud.aircraft != null && hud.aircraft.gearDeployed;
    }

    /// <summary>The 3D callout on the 3D HUD's head-mounted layer, made once that HUD's runway label exists.</summary>
    private TextMeshPro? EnsurePhysicalLabel()
    {
        if (_physicalLabel != null)
        {
            return _physicalLabel;
        }

        var layer = PhysicalHud.Layer;
        var overlay = layer != null ? layer.GetComponentInChildren<PhysicalAirbaseOverlay>(true) : null;
        if (overlay == null || PhysicalLabelField?.GetValue(overlay) is not TextMeshPro style)
        {
            return null;
        }

        _physicalStyle = style;
        _physicalLabel = PhysicalHud.NewText("BaanishRunwayCallout", style, layer!, new Vector2(0.5f, 0.5f), TextAlignmentOptions.Center);
        return _physicalLabel;
    }

    private bool EnsureLabel()
    {
        if (_overlay != null && _label != null)
        {
            return true;
        }

        Reset();
        if (Time.unscaledTime < _nextSearchTime)
        {
            return false;
        }

        _nextSearchTime = Time.unscaledTime + 1f;
        // Includes inactive objects: the overlay can be hidden (spawn screen, map open) while the map still needs its font.
        var overlay = System.Array.Find(
            Resources.FindObjectsOfTypeAll<AirbaseOverlay>(), candidate => candidate.gameObject.scene.IsValid());
        if (overlay == null || AirbaseLabelField?.GetValue(overlay) is not TextMeshProUGUI source)
        {
            return false;
        }

        _overlay = overlay;
        _label = Object.Instantiate(source, source.transform.parent);
        _label.name = "BaanishRunwayCallout";
        _label.raycastTarget = false;
        _label.enabled = false;
        return true;
    }
}
