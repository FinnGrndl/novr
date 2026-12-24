using System.Collections.Generic;
using NoMapOverhaul.Diagnostics;
using System.Reflection;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;

namespace NoMapOverhaul.Hud;

/// <summary>
/// Shows a rough time to reach the target beside the game's own target readout
/// (<c>CombatHUD.targetInfo</c>: the type above the marker and the range below it). Like that readout it sits on the first
/// target in the target list. It shows only while the game's readout does and only for a target not on the player's
/// side. The ETA follows formation info's rule (<see cref="FormationReadout.EtaSeconds"/>) and uses only what the game
/// already shows about the target: the cockpit target screen gives its closure (REL) for a single aircraft or missile
/// target whose tracked position is within 20 m (<c>TargetScreenUI</c>, <c>FactionHQ.IsTargetPositionAccurate</c>), and
/// the ETA asks that and that the side is spotting it now (<c>FactionHQ.IsTargetBeingTracked</c>). Otherwise, a ground
/// target, a stale or lost track, or several targets, it reads a dash. The text is a child of the game's readout, so it
/// moves with it, in its font, size and colour. A single target also gets the selected bomb's fall time
/// (<c>HUDBombingState</c>) while tracked live, or the selected missile's estimate (<see cref="MissileEta"/>), which stays
/// after a shot; each missile in flight shows its own time by its icon (<see cref="InFlightLabels"/>). On the canvas HUD the
/// ETA sits right of the marker and the weapon time left of it. On the game's 3D HUD the readout is
/// <c>PhysicalHMDCenter.targetInfo</c> and the texts are 3D ones (<see cref="PhysicalHud"/>), centred above and below the
/// readout: beside the marker they ran into the HUD's fixed speed and altitude columns whenever the target was off centre.
/// </summary>
internal sealed class TargetEta
{
    private const float RefreshSeconds = 0.25f;

    /// <summary>From the marker's centre to either text's near edge, in the HUD canvas's units.</summary>
    private const float BesideMarker = 40f;

    /// <summary>On the 3D HUD, the gap between the readout and the texts above and below it, as a share of its font size.</summary>
    private const float ReadoutGapLines = 0.25f;

    /// <summary>The accuracy the target screen asks of a tracked position before it shows the target's closure.</summary>
    private const float AccurateWithinMeters = 20f;

    private static readonly FieldInfo? LabelField = AccessTools.DeclaredField(typeof(CombatHUD), "targetInfo");
    private static readonly FieldInfo? PhysicalLabelField = AccessTools.DeclaredField(typeof(PhysicalHMDCenter), "targetInfo");

    private readonly ModSettings _settings;
    private CombatHUD? _hud;
    private TMP_Text? _label;
    private TMP_Text? _eta;
    private TMP_Text? _weaponEta;
    private Unit? _shownTarget;
    private WeaponStation? _shownStation;
    private int _targetCount;
    private float _nextRefreshTime;

    private readonly MissileEta _missileEta;
    private readonly InFlightLabels _inFlight;

    public TargetEta(ModSettings settings, MissileEta missileEta)
    {
        _settings = settings;
        _missileEta = missileEta;
        _inFlight = new InFlightLabels(missileEta);
    }

    /// <summary>False when this game version renamed the target readout's field: no target ETA.</summary>
    public static bool FieldFound => PhysicalHud.Active ? PhysicalLabelField is not null : LabelField is not null;

    public void Update()
    {
        if ((!_settings.TargetEta.Value && !_settings.WeaponEta.Value) || !FieldFound)
        {
            Reset();
            return;
        }

        var hud = SceneSingleton<CombatHUD>.i;
        if (hud == null || !EnsureText(hud))
        {
            return;
        }

        if (_settings.WeaponEta.Value)
        {
            var labels = ModTimings.Start();
            _inFlight.Update(hud, _label!);
            ModTimings.Stop(ModSection.MissileLabels, labels);
        }
        else
        {
            _inFlight.Reset();
        }

        UpdateTarget(hud.aircraft, hud.GetTargetList(), hud.GetWeaponStation());
    }

    private void UpdateTarget(Aircraft? own, List<Unit> targets, WeaponStation? station)
    {
        var target = _label!.enabled && own != null && targets.Count > 0 ? targets[0] : null;
        if (target == null || target.NetworkHQ == own!.NetworkHQ)
        {
            if (_shownTarget is not null)
            {
                _shownTarget = null;
                _eta!.enabled = false;
                _weaponEta!.enabled = false;
            }

            return;
        }

        if (target == _shownTarget && station == _shownStation && targets.Count == _targetCount && Time.unscaledTime < _nextRefreshTime)
        {
            return;
        }

        _nextRefreshTime = Time.unscaledTime + RefreshSeconds;
        _shownTarget = target;
        _shownStation = station;
        _targetCount = targets.Count;
        var line = _settings.TargetEta.Value && targets.Count == 1 && target is Aircraft or Missile && own.NetworkHQ != null && LiveTrack(own.NetworkHQ, target)
            ? EtaLine(own, target)
            : "ETA " + FormationReadout.NoEta;
        SetLine(_eta!, _settings.TargetEta.Value ? line : "");
        SetLine(_weaponEta!, WeaponLine(own, target, station, targets.Count));
        if (_label is TextMeshPro)
        {
            var gap = ReadoutGapLines * _label.fontSize * PhysicalHud.UnitsPerPoint;
            var bounds = _label.textBounds;
            _eta!.rectTransform.localPosition = new Vector3(bounds.center.x, bounds.max.y + gap, 0f);
            _weaponEta!.rectTransform.localPosition = new Vector3(bounds.center.x, bounds.min.y - gap, 0f);
        }
    }

    /// <summary>The selected bomb's fall time, or the estimate for the selected missile, before and after a shot (Show weapon ETA).</summary>
    private string WeaponLine(Aircraft own, Unit target, WeaponStation? station, int targets)
    {
        if (station == null || station.WeaponInfo == null || !_settings.WeaponEta.Value)
        {
            return "";
        }

        var info = station.WeaponInfo;
        var timer = WeaponReadout.Select(targets, info.bomb, info.missile, station.Ammo);
        var hq = own.NetworkHQ;
        if (timer == WeaponTimer.None || target.disabled || hq == null || !hq.TryGetKnownPosition(target, out var known))
        {
            return "";
        }

        if (WeaponReadout.NeedsLiveTrack(timer, missileInFlight: false) && !hq.IsTargetBeingTracked(target))
        {
            return "";
        }

        if (timer == WeaponTimer.Bomb)
        {
            var height = own.GlobalPosition().y - (known.y + info.airburstHeight);
            return height > 0f ? WeaponReadout.FallTime(Kinematics.FallTime(height, own.rb.linearVelocity.y)) : "";
        }

        return _missileEta.Seconds is { } seconds ? WeaponReadout.Estimate(seconds) : "";
    }

    private void SetLine(TMP_Text text, string line)
    {
        text.enabled = line.Length != 0;
        if (text.enabled)
        {
            if (text.text != line)
            {
                text.text = line;
            }

            text.fontSize = _label!.fontSize;
            text.color = _label.color;
        }
    }

    /// <summary>The side spotted the unit in the last 4 s and tracks it within 20 m: when the target screen shows its closure.</summary>
    private static bool LiveTrack(FactionHQ hq, Unit unit) => hq.IsTargetBeingTracked(unit) && hq.IsTargetPositionAccurate(unit, AccurateWithinMeters);

    private static string EtaLine(Aircraft own, Unit unit) =>
        FormationReadout.EtaLine(FormationReadout.Measure(Numerics(unit.GlobalPosition() - own.GlobalPosition()), Numerics(own.rb.linearVelocity), Numerics(unit.rb.linearVelocity)));

    /// <summary>Takes the texts down; the next update builds new ones.</summary>
    public void Reset()
    {
        if (_eta != null)
        {
            Object.Destroy(_eta.gameObject);
        }

        if (_weaponEta != null)
        {
            Object.Destroy(_weaponEta.gameObject);
        }

        _inFlight.Reset();
        _hud = null;
        _label = null;
        _eta = null;
        _weaponEta = null;
        _shownTarget = null;
        _shownStation = null;
    }

    /// <summary>A new mission brings a new HUD and destroys the old one with the text on it.</summary>
    private bool EnsureText(CombatHUD hud)
    {
        if (hud == _hud && _label != null && _eta != null && _weaponEta != null)
        {
            return true;
        }

        Reset();
        var label = PhysicalHud.Active
            ? SceneSingleton<PhysicalHMDCenter>.i is { } hmd ? PhysicalLabelField!.GetValue(hmd) as TMP_Text : null
            : LabelField!.GetValue(hud) as TMP_Text;
        if (label == null)
        {
            return false;
        }

        _hud = hud;
        _label = label;
        _eta = BesideMarkerText("BaanishTargetEta", label, left: false);
        _weaponEta = BesideMarkerText("BaanishWeaponEta", label, left: true);
        return true;
    }

    private static TMP_Text BesideMarkerText(string name, TMP_Text label, bool left)
    {
        if (label is TextMeshPro physical)
        {
            return PhysicalHud.NewText(name, physical, label.transform, new Vector2(0.5f, left ? 1f : 0f),
                left ? TextAlignmentOptions.Top : TextAlignmentOptions.Bottom);
        }

        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(label.transform, false);
        rect.pivot = new Vector2(left ? 1f : 0f, 0.5f);
        rect.sizeDelta = new Vector2(300f, 100f);
        rect.localPosition = new Vector3(left ? -BesideMarker : BesideMarker, 0f, 0f);
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = label.font;
        text.fontSharedMaterial = label.fontSharedMaterial;
        text.fontStyle = label.fontStyle;
        text.raycastTarget = false;
        text.richText = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.alignment = left ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
        text.enabled = false;
        return text;
    }

    private static System.Numerics.Vector3 Numerics(Vector3 vector) => new(vector.x, vector.y, vector.z);
}
