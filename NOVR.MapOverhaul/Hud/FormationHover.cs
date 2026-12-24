using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using NoMapOverhaul.Drawing;
using NuclearOption.PhysicalHUD;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine;

namespace NoMapOverhaul.Hud;

/// <summary>
/// Shows range and relative altitude left of the triangle of the friendly aircraft the game names near the HUD's aim
/// (<see cref="AllyInfo"/>), and closure and a rough ETA right of it. The two readout texts sit on a holder that is a
/// child of the game's label, so they move with it, in its font and size and the theme's friendly colour, and they show
/// while the label does and the friendly is within range. The game's label itself is left as the game wrote it. Vanilla Icons Plus can stop the
/// game naming friendlies (its Disable Vanilla Friendly Hover Names skips <c>AllyInfo.UpdateAllyInfoOnHover</c>); while
/// it does, the readout makes the game's pick itself, by the game's rule, and puts the holder on the friendly's marker as
/// the game would put its label. The game only ever hovers its own faction's aircraft, and the readout checks the faction
/// again, so an enemy or neutral never gets one. On the game's 3D HUD the label is <c>PhysicalAllyInfo</c>'s, which
/// Vanilla Icons Plus doesn't touch, and the readout texts are 3D ones beside it (<see cref="PhysicalHud"/>).
/// </summary>
internal sealed class FormationHover
{
    private const float RefreshSeconds = 0.25f;

    /// <summary>From the marker's centre to each readout text's near edge, in the HUD canvas's units: clear of the triangle.</summary>
    private const float BesideMarker = 40f;

    /// <summary><see cref="BesideMarker"/> on the 3D HUD, in its layer's units: the same share of the screen.</summary>
    private const float BesideMarkerPhysical = 4f;

    /// <summary>The game names a hovered friendly only while its marker is within 200 units of the HUD's centre (<c>AllyInfo.UpdateAllyInfoOnHover</c>).</summary>
    private const float NameRadiusSquared = 40000f;

    private const string VanillaIconsPlusGuid = "com.hellcat92.vanillaiconsplus";

    private static readonly FieldInfo? LabelField = AccessTools.DeclaredField(typeof(AllyInfo), "hoveredAllyInfo");
    private static readonly FieldInfo? AllyField = AccessTools.DeclaredField(typeof(AllyInfo), "hoveredAlly");
    private static readonly AccessTools.FieldRef<AllyInfo, Aircraft>? AllyRef =
        AllyField is { FieldType: var type } && type == typeof(Aircraft)
            ? AccessTools.FieldRefAccess<AllyInfo, Aircraft>(AllyField)
            : null;

    private static readonly FieldInfo? PhysicalLabelField = AccessTools.DeclaredField(typeof(PhysicalAllyInfo), "hoveredAllyInfo");
    private static readonly FieldInfo? PhysicalAllyField = AccessTools.DeclaredField(typeof(PhysicalAllyInfo), "hoveredAlly");
    private static readonly AccessTools.FieldRef<PhysicalAllyInfo, Aircraft>? PhysicalAllyRef =
        PhysicalAllyField is { FieldType: var physicalType } && physicalType == typeof(Aircraft)
            ? AccessTools.FieldRefAccess<PhysicalAllyInfo, Aircraft>(PhysicalAllyField)
            : null;

    private readonly ModSettings _settings;
    private MonoBehaviour? _allyInfo;
    private TMP_Text? _label;
    private RectTransform? _holder;
    private TMP_Text? _left;
    private TMP_Text? _right;
    private Aircraft? _refreshedAlly;
    private Aircraft? _pickedAlly;
    private float _nextRefreshTime;
    private float _nextPickTime;
    private float _nextSearchTime;
    private bool _hoverNameSettingLooked;
    private ConfigEntry<bool>? _hoverNameOff;

    public FormationHover(ModSettings settings) => _settings = settings;

    /// <summary>The aircraft the readout is showing on under the game's own name label, or 0, so a track's HUD block can leave out what the two already show.</summary>
    public static uint ShownUnitId { get; private set; }

    /// <summary>False when this game version renamed the hover label's fields: no readout.</summary>
    public static bool FieldsFound => PhysicalHud.Active
        ? PhysicalLabelField is not null && PhysicalAllyRef is not null
        : LabelField is not null && AllyField is not null;

    public void Update()
    {
        if (!_settings.FormationInfo.Value || !FieldsFound)
        {
            Reset();
            return;
        }

        var hud = SceneSingleton<CombatHUD>.i;
        var own = hud != null ? hud.aircraft : null;
        if (!EnsureReadout(hud))
        {
            return;
        }

        Aircraft? ally = null;
        if (hud != null && own != null && own.NetworkHQ != null)
        {
            if (_allyInfo is PhysicalAllyInfo physical)
            {
                ally = _label!.enabled ? PhysicalAllyRef!(physical) : null;
            }
            else if (HoverNameOff())
            {
                ally = PlaceOnOwnPick(hud, own);
            }
            else
            {
                if (_holder!.localPosition != Vector3.zero)
                {
                    _holder.localPosition = Vector3.zero;
                }

                ally = _label!.enabled
                    ? AllyRef != null ? AllyRef((AllyInfo)_allyInfo!) : AllyField!.GetValue(_allyInfo) as Aircraft
                    : null;
            }
        }

        if (ally == null)
        {
            _refreshedAlly = null;
            SetShown(null);
            return;
        }

        if (ally == _refreshedAlly && Time.unscaledTime < _nextRefreshTime)
        {
            return;
        }

        if (ally.disabled || ally.NetworkHQ == null || ally.NetworkHQ != own!.NetworkHQ || hud!.jamAccumulation != 0f || hud.GetTargetList().Contains(ally))
        {
            _refreshedAlly = null;
            SetShown(null);
            return;
        }

        _nextRefreshTime = Time.unscaledTime + RefreshSeconds;
        _refreshedAlly = ally;
        var state = FormationReadout.Measure(Numerics(ally.GlobalPosition() - own.GlobalPosition()), Numerics(own.rb.linearVelocity), Numerics(ally.rb.linearVelocity));
        if (!FormationRange.Includes(state.RangeMeters, _settings.FormationRangeNm.Value))
        {
            SetShown(null);
            return;
        }

        var units = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric ? FormationUnits.Metric : FormationUnits.Imperial;
        var color = ThemeManager.Active?.ColorTheme.HudUnitFriendly ?? _label!.color;
        color.a = 1f;
        Refresh(_left!, FormationReadout.PositionLines(state, units), color);
        Refresh(_right!, FormationReadout.RateLines(state, units), color);
        SetShown(ally);
    }

    /// <summary>
    /// While the game's hover name is off, stands in for it: the game's pick every half second, made here four times a
    /// second, and its label's place on the marker, set every frame. Null while the game would hide its label.
    /// </summary>
    private Aircraft? PlaceOnOwnPick(CombatHUD hud, Aircraft own)
    {
        if (Time.unscaledTime >= _nextPickTime)
        {
            _nextPickTime = Time.unscaledTime + RefreshSeconds;
            var pick = PickAlly(own);
            _pickedAlly = pick != null && hud.TryGetMarker(pick, out var pickMarker) && pickMarker.GetLocalPosition().sqrMagnitude < NameRadiusSquared ? pick : null;
        }

        if (_pickedAlly == null || !hud.TryGetMarker(_pickedAlly, out var marker) || marker.image == null || hud.jamAccumulation != 0f || hud.GetTargetList().Contains(_pickedAlly))
        {
            return null;
        }

        TransformWrites.SetPosition(_holder!, marker.image.transform.position);
        if (_holder!.rotation != marker.image.transform.rotation) _holder.rotation = marker.image.transform.rotation; // NOVR: face the VR HUD camera like the marker
        return _pickedAlly;
    }

    /// <summary>The game's hover pick (<c>AllyInfo.UpdateAllyInfoOnHover</c>): the faction's aircraft closest to the camera's forward, if any is ahead of it.</summary>
    private static Aircraft? PickAlly(Aircraft own)
    {
        var camera = SceneSingleton<CameraStateManager>.i;
        if (camera == null)
        {
            return null;
        }

        var forward = camera.transform.forward;
        var eye = camera.transform.GlobalPosition();
        Aircraft? best = null;
        var bestDot = 0f;
        foreach (var aircraft in UnitRegistry.allAircraft)
        {
            if (aircraft == own || aircraft.NetworkHQ != own.NetworkHQ)
            {
                continue;
            }

            var dot = Vector3.Dot(forward, FastMath.NormalizedDirection(eye, aircraft.GlobalPosition()));
            if (dot > bestDot)
            {
                bestDot = dot;
                best = aircraft;
            }
        }

        return best;
    }

    /// <summary>Vanilla Icons Plus's Disable Vanilla Friendly Hover Names, read live; false without that mod.</summary>
    private bool HoverNameOff()
    {
        if (!_hoverNameSettingLooked)
        {
            _hoverNameSettingLooked = true;
            if (Chainloader.PluginInfos.TryGetValue(VanillaIconsPlusGuid, out var info) && info.Instance != null)
            {
                info.Instance.Config.TryGetEntry("Settings", "Disable Vanilla Friendly Hover Names", out _hoverNameOff);
            }
        }

        return _hoverNameOff?.Value == true;
    }

    /// <summary>Takes the readout down; the next update finds the HUD again and builds a new one.</summary>
    public void Reset()
    {
        if (_holder != null)
        {
            Object.Destroy(_holder.gameObject);
        }

        _allyInfo = null;
        _label = null;
        _holder = null;
        _left = null;
        _right = null;
        _refreshedAlly = null;
        _pickedAlly = null;
        ShownUnitId = 0;
    }

    private void Refresh(TMP_Text text, string value, Color color)
    {
        if (text.text != value)
        {
            text.text = value;
        }

        var fontSize = _label!.fontSize;
        if (text.fontSize != fontSize)
        {
            text.fontSize = fontSize;
        }

        if (text.color != color)
        {
            text.color = color;
        }
    }

    private void SetShown(Aircraft? ally)
    {
        var shown = ally != null;
        ShownUnitId = ally != null && (_allyInfo is PhysicalAllyInfo || !HoverNameOff()) ? ally.persistentID.Id : 0;

        if (_left!.enabled != shown)
        {
            _left.enabled = shown;
            _right!.enabled = shown;
        }
    }

    /// <summary>
    /// Only look for the readout while in an aircraft, and then on the HUD's icon layer, where the game keeps it, rather
    /// than across the whole scene, which costs milliseconds in a busy mission. Retry at most once a second until
    /// leaving the aircraft.
    /// </summary>
    private bool EnsureReadout(CombatHUD? hud)
    {
        var inAircraft = hud != null && hud.aircraft != null;
        if (!inAircraft)
        {
            _nextSearchTime = 0f;
        }

        if (_allyInfo != null && _label != null && _holder != null && _left != null && _right != null)
        {
            return true;
        }

        Reset();
        if (!inAircraft || Time.unscaledTime < _nextSearchTime)
        {
            return false;
        }

        _nextSearchTime = Time.unscaledTime + 1f;
        MonoBehaviour? allyInfo = PhysicalHud.Active
            ? SceneSingleton<PhysicalHMDCenter>.i?.GetComponentInChildren<PhysicalAllyInfo>(true)
            : FindAllyInfo(hud!);
        var labelField = allyInfo is PhysicalAllyInfo ? PhysicalLabelField : LabelField;
        if (allyInfo == null || labelField!.GetValue(allyInfo) is not TMP_Text label)
        {
            return false;
        }

        _allyInfo = allyInfo;
        _label = label;
        _holder = new GameObject("BaanishFormation", typeof(RectTransform)).GetComponent<RectTransform>();
        _holder.gameObject.layer = label.gameObject.layer;
        _holder.SetParent(label.transform, false);
        _left = CreateText(_holder, label, "BaanishFormationLeft", 1f, -BesideMarker, TextAlignmentOptions.MidlineRight);
        _right = CreateText(_holder, label, "BaanishFormationRight", 0f, BesideMarker, TextAlignmentOptions.MidlineLeft);
        return true;
    }

    /// <summary>
    /// The game's hover label, which sits on the HUD's icon layer among the markers: looked for there and among the HUD's
    /// own children rather than through every object in the scene.
    /// </summary>
    private static AllyInfo? FindAllyInfo(CombatHUD hud) =>
        (hud.iconLayer != null ? hud.iconLayer.GetComponentInChildren<AllyInfo>() : null) ?? hud.GetComponentInChildren<AllyInfo>();

    /// <summary>A hidden text in the label's font, its near edge <paramref name="x"/> units from the holder's centre.</summary>
    private static TMP_Text CreateText(RectTransform holder, TMP_Text label, string name, float pivotX, float x, TextAlignmentOptions alignment)
    {
        if (label is TextMeshPro physical)
        {
            var text3d = PhysicalHud.NewText(name, physical, holder, new Vector2(pivotX, 0.5f), alignment);
            text3d.rectTransform.localPosition = new Vector3(x / BesideMarker * BesideMarkerPhysical, 0f, 0f);
            return text3d;
        }

        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(holder, false);
        rect.pivot = new Vector2(pivotX, 0.5f);
        rect.sizeDelta = new Vector2(300f, 100f);
        rect.localPosition = new Vector3(x, 0f, 0f);
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = label.font;
        text.fontSharedMaterial = label.fontSharedMaterial;
        text.fontStyle = label.fontStyle;
        text.raycastTarget = false;
        text.richText = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.alignment = alignment;
        text.enabled = false;
        return text;
    }

    private static System.Numerics.Vector3 Numerics(Vector3 vector) => new(vector.x, vector.y, vector.z);
}
