using System;
using System.Collections.Generic;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;

namespace NoMapOverhaul.Hud;

/// <summary>
/// Puts a fired missile's time to its target (<c>TTI 18s</c>) beside its HUD icon, whatever weapon is selected now: on
/// the newest of each type of missile at each target, at most four, the soonest to hit
/// (<see cref="WeaponReadout.PickLabelled"/>), so a mixed salvo can be timed to land together. The time is the
/// estimate the missile was fired on, counted down (<see cref="WeaponReadout.InFlightSeconds"/>), or the map tooltip's
/// time (<c>MapToolTip.RefreshMissileUnitTooltip</c>) where there is none. A missile whose target the side isn't tracking
/// live gets no label, since the time counts down to where the target is now. The icon is the game's own marker for the
/// missile (<c>CombatHUD.TryGetMarker</c>); the label is a sibling on the same layer, moved to it every frame and shown
/// only while the icon is, stacked a line down where missiles close together would put labels on top of each other
/// (<see cref="WeaponReadout.StackLabels"/>), in the target readout's font, colour and on-screen size (that layer is scaled differently, so
/// the font size is scaled to match). On the game's 3D HUD the icon is its marker on the head-mounted layer
/// (<c>PhysicalHUDMarkerManager.TryGetMarker</c>) and the label a 3D text on that layer (<see cref="PhysicalHud"/>).
/// </summary>
internal sealed class InFlightLabels
{
    private const float RefreshSeconds = 0.25f;

    /// <summary>
    /// How far a label's spot may drift before the label is moved, in the HUD canvas's units: well under a pixel, and
    /// each move costs Unity a transform change and a canvas rebatch.
    /// </summary>
    private const float StillWithin = 0.5f;

    /// <summary>From the icon's centre to the label's left edge, in the HUD canvas's units.</summary>
    private const float BesideIcon = 12f;

    private static readonly Comparison<Flying> NewestFirst = (a, b) => b.LaunchedAt.CompareTo(a.LaunchedAt);

    private readonly MissileEta _missileEta;
    private readonly List<TMP_Text?> _texts = new();
    private readonly List<Missile?> _missiles = new();
    private readonly List<Flying> _flying = new();
    private readonly List<(WeaponInfo Type, Unit Target, float Seconds)> _pairs = new();
    private readonly List<int> _picked = new();
    /// <summary>Each label's whole seconds and size, so its text is set and measured again only when the second changes.</summary>
    private readonly List<int> _textSeconds = new();

    /// <inheritdoc cref="_textSeconds"/>
    private readonly List<System.Numerics.Vector2> _textSizes = new();
    /// <summary>The slots of the labels shown this frame.</summary>
    private readonly List<int> _shown = new();

    /// <summary>Where each label was last put, so one whose icon has barely moved isn't moved again.</summary>
    private readonly List<System.Numerics.Vector2> _textSpots = new();
    private readonly List<System.Numerics.Vector2> _anchors = new();
    private readonly List<System.Numerics.Vector2> _sizes = new();
    private readonly List<System.Numerics.Vector2> _placed = new();
    private float _nextRefreshTime;

    public InFlightLabels(MissileEta missileEta) => _missileEta = missileEta;

    private readonly struct Flying
    {
        public Flying(Missile missile, WeaponInfo info, Unit target, Transform layer, float launchedAt, float seconds)
        {
            Missile = missile;
            Target = target;
            Layer = layer;
            Info = info;
            LaunchedAt = launchedAt;
            Seconds = seconds;
        }

        public Missile Missile { get; }
        public WeaponInfo Info { get; }
        public Unit Target { get; }
        public Transform Layer { get; }
        public float LaunchedAt { get; }
        public float Seconds { get; }
    }

    public void Update(CombatHUD hud, TMP_Text style)
    {
        var unit = style is TextMeshPro ? PhysicalHud.UnitsPerCanvasUnit : 1f;
        if (Time.unscaledTime >= _nextRefreshTime)
        {
            _nextRefreshTime = Time.unscaledTime + RefreshSeconds;
            Refresh(hud, style);
        }

        _shown.Clear();
        _anchors.Clear();
        _sizes.Clear();
        for (var i = 0; i < _texts.Count; i++)
        {
            var text = _texts[i];
            var missile = i < _missiles.Count ? _missiles[i] : null;
            if (text == null)
            {
                continue;
            }

            if (missile == null || missile.disabled || !TryGetIcon(hud, missile, style, out _, out var anchor))
            {
                if (text.enabled)
                {
                    text.enabled = false;
                }

                continue;
            }

            _shown.Add(i);
            _anchors.Add(new System.Numerics.Vector2(anchor.x + BesideIcon * unit, anchor.y));
            _sizes.Add(_textSizes[i]);
        }

        WeaponReadout.StackLabels(_anchors, _sizes, _placed);
        for (var i = 0; i < _shown.Count; i++)
        {
            var slot = _shown[i];
            var text = _texts[slot]!;
            var spot = _placed[i];
            var last = _textSpots[slot];
            if (!text.enabled || MathF.Abs(spot.X - last.X) >= StillWithin * unit || MathF.Abs(spot.Y - last.Y) >= StillWithin * unit)
            {
                text.rectTransform.localPosition = new Vector3(spot.X, spot.Y, 0f);
                _textSpots[slot] = spot;
            }

            if (!text.enabled)
            {
                text.enabled = true;
            }
        }
    }

    /// <summary>The layer the missile's HUD icon is on and the icon's place on it, while the icon shows.</summary>
    private static bool TryGetIcon(CombatHUD hud, Missile missile, TMP_Text style, out Transform layer, out Vector3 at)
    {
        if (style is TextMeshPro)
        {
            var camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
            var physicalLayer = PhysicalHud.Layer;
            if (camera != null && physicalLayer != null && PhysicalHUDMarkerManager.i is { } markers && markers.TryGetMarker(missile, out var physical))
            {
                layer = physicalLayer;
                at = PhysicalHud.FromScreen(camera, physical.screenPos);
                return true;
            }
        }
        else if (hud.TryGetMarker(missile, out var marker) && marker.image != null && marker.image.enabled)
        {
            layer = marker.image.rectTransform.parent;
            at = marker.image.rectTransform.localPosition;
            return true;
        }

        layer = null!;
        at = default;
        return false;
    }

    private void Refresh(CombatHUD hud, TMP_Text style)
    {
        var own = hud.aircraft;
        var hq = own != null ? own.NetworkHQ : null;
        _flying.Clear();
        var units = UnitRegistry.allUnits;
        for (var i = 0; hq != null && i < units.Count; i++)
        {
            if (units[i] is not Missile missile || missile.owner != own || missile.disabled || missile.GetWeaponInfo() is not { } info ||
                !UnitRegistry.TryGetUnit(missile.targetID, out var target) ||
                WeaponReadout.NeedsLiveTrack(WeaponTimer.Missile, missileInFlight: true) && !hq.IsTargetBeingTracked(target) ||
                !hq.TryGetKnownPosition(target, out var known) || !TryGetIcon(hud, missile, style, out var layer, out _))
            {
                continue;
            }

            var now = Time.timeSinceLevelLoad;
            var launchedAt = _missileEta.TryGetLaunch(missile, out var predicted, out var at) ? at : now - missile.timeSinceSpawn;
            var position = missile.GlobalPosition();
            var speed = Vector3.Dot(missile.rb.linearVelocity, FastMath.NormalizedDirection(position, known));
            var mapSeconds = FastMath.Distance(position, known) / Mathf.Max(speed, 0.1f);
            _flying.Add(new Flying(missile, info, target, layer, launchedAt, WeaponReadout.InFlightSeconds(predicted, now - launchedAt, mapSeconds)));
        }

        _flying.Sort(NewestFirst);
        _pairs.Clear();
        foreach (var flying in _flying)
        {
            _pairs.Add((flying.Info, flying.Target, flying.Seconds));
        }

        WeaponReadout.PickLabelled(_pairs, _picked);
        _missiles.Clear();
        foreach (var index in _picked)
        {
            var flying = _flying[index];
            if (WeaponReadout.WholeSeconds(flying.Seconds) is not { } seconds)
            {
                continue;
            }

            var slot = _missiles.Count;
            if (slot == _texts.Count)
            {
                _texts.Add(null);
                _textSeconds.Add(-1);
                _textSizes.Add(default);
                _textSpots.Add(default);
            }

            if (_texts[slot] == null)
            {
                _texts[slot] = NewText(flying.Layer, style);
                _textSeconds[slot] = -1;
            }

            var text = _texts[slot]!;
            if (text.rectTransform.parent != flying.Layer)
            {
                text.rectTransform.SetParent(flying.Layer, false);
            }

            var fontSize = style.fontSize * style.rectTransform.lossyScale.y / Mathf.Max(text.rectTransform.lossyScale.y, 1e-6f);
            if (seconds != _textSeconds[slot] || fontSize != text.fontSize)
            {
                var measure = fontSize != text.fontSize || Digits(seconds) != Digits(_textSeconds[slot]);
                text.text = WeaponReadout.TimeToImpact(seconds);
                text.fontSize = fontSize;
                _textSeconds[slot] = seconds;
                if (measure)
                {
                    _textSizes[slot] = new System.Numerics.Vector2(text.preferredWidth, text is TextMeshPro ? fontSize * PhysicalHud.UnitsPerPoint : fontSize);
                }
            }

            text.color = style.color;
            _missiles.Add(flying.Missile);
        }
    }

    /// <summary>The digits in a label's seconds, which is all that changes its width; none for a label not yet set.</summary>
    private static int Digits(int seconds)
    {
        if (seconds < 0)
        {
            return 0;
        }

        var digits = 1;
        for (var rest = seconds / 10; rest > 0; rest /= 10)
        {
            digits++;
        }

        return digits;
    }

    /// <summary>Takes the labels down; the next update builds new ones.</summary>
    public void Reset()
    {
        foreach (var text in _texts)
        {
            if (text != null)
            {
                UnityEngine.Object.Destroy(text.gameObject);
            }
        }

        _texts.Clear();
        _missiles.Clear();
        _textSeconds.Clear();
        _textSizes.Clear();
        _textSpots.Clear();
        _flying.Clear();
        _nextRefreshTime = 0f;
    }

    private static TMP_Text NewText(Transform layer, TMP_Text style)
    {
        if (style is TextMeshPro physical)
        {
            return PhysicalHud.NewText("BaanishMissileTti", physical, layer, new Vector2(0f, 0.5f), TextAlignmentOptions.MidlineLeft);
        }

        var rect = new GameObject("BaanishMissileTti", typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(layer, false);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(200f, 60f);
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = style.font;
        text.fontSharedMaterial = style.fontSharedMaterial;
        text.fontStyle = style.fontStyle;
        text.raycastTarget = false;
        text.richText = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.enabled = false;
        return text;
    }
}
