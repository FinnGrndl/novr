using System.Collections.Generic;
using NoMapOverhaul.Diagnostics;
using NoMapOverhaul.Drawing;
using NoMapOverhaul.Hud;
using NoMapOverhaul.Runways;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NoMapOverhaul.Airbases;

/// <summary>
/// Names the player's side's airbases on the full map, under the game's icon for each and below the base's units as the
/// map zooms in, so a base named on comms
/// is easy to find. Full map only, like the game's airbase icons: it is north-up there, so map-space down is screen
/// down and the labels need no per-frame work. With **Supply glyphs** on, an airbase with ammo or fuel sources gets the
/// matching glyphs after its name, in place of a glyph on each of its units.
/// </summary>
internal sealed class AirbaseLabelOverlay
{
    /// <summary>From the airbase centre to the top of its label, clearing the game's icon. The least it ever sits below.</summary>
    private const float IconClearance = 22f;

    /// <summary>
    /// The most a label sits below its airbase centre, in icon units. Zoomed in, the base's units spread over its capture
    /// circle, so the label follows that circle's edge down to here; past it, the label would leave the screen.
    /// </summary>
    private const float MaxClearance = 90f;

    /// <summary>How often each airbase's supplies are looked up again: trucks come and go, and a depot can fall.</summary>
    private const float SupplySeconds = 2f;

    private const float GlyphGap = 4f;

    private readonly ModSettings _settings;
    private readonly Dictionary<Airbase, OutlinedText> _labels = new();
    private readonly Dictionary<Airbase, (Image Ammo, Image Fuel)> _glyphs = new();
    private readonly Dictionary<Airbase, (bool Ammo, bool Fuel)> _supplies = new();
    private readonly List<Unit> _units = new();
    private float _nextSupplyTime;
    private readonly HashSet<Airbase> _seen = new();
    private readonly List<Airbase> _stale = new();
    private RectTransform? _layer;

    public AirbaseLabelOverlay(ModSettings settings) => _settings = settings;

    /// <summary>
    /// The name the game shows for an airbase: its map tooltip and spawn menu read <c>SavedAirbase.DisplayName</c>. A
    /// mission editor airbase whose author cleared that name falls back to its unique name, which the editor fills the
    /// name in from. Null if it has neither.
    /// </summary>
    public static string? NameOf(Airbase airbase)
    {
        var saved = airbase.SavedAirbase;
        return saved == null ? null
            : !string.IsNullOrWhiteSpace(saved.DisplayName) ? saved.DisplayName
            : !string.IsNullOrWhiteSpace(saved.UniqueName) ? saved.UniqueName
            : null;
    }

    public void Render(DynamicMap map, IReadOnlyList<Airbase> airbases, TextMeshProUGUI? hudStyle)
    {
        var layer = EnsureLayer(map);
        var factor = map.mapDisplayFactor;
        var inverseScale = 1f / map.mapImage.transform.localScale.x;

        _seen.Clear();
        var supplies = _settings.SupplyMapGlyphs.Value;
        if (_settings.ShowAirbaseNames.Value && DynamicMap.mapMaximized)
        {
            var rescan = supplies && Time.unscaledTime >= _nextSupplyTime;
            if (rescan)
            {
                _nextSupplyTime = Time.unscaledTime + SupplySeconds;
                _supplies.Clear();
            }

            foreach (var airbase in airbases)
            {
                if (!_labels.TryGetValue(airbase, out var label))
                {
                    label = new OutlinedText("AirbaseLabel", layer, new Vector2(0.5f, 1f), TextAlignmentOptions.Top);
                    _labels.Add(airbase, label);
                }

                var center = airbase.center.GlobalPosition();
                var circleEdge = airbase.GetRadius() * factor / inverseScale;
                var clearance = Mathf.Clamp(circleEdge, IconClearance, MaxClearance);
                label.Rect.localPosition = new Vector2(center.x, center.z) * factor + Vector2.down * (clearance * inverseScale);
                label.Rect.localScale = Vector3.one * inverseScale;
                label.Set(NameOf(airbase) ?? string.Empty, _settings.AirbaseNameSize.Value, _settings.AirbaseNameColor.Value,
                    _settings.OutlineColor.Value, hudStyle, _settings.TextOutlineWidth.Value);
                if (rescan)
                {
                    var scan = ModTimings.Start();
                    _supplies[airbase] = SupplySources.AtAirbase(airbase, _units);
                    ModTimings.Stop(ModSection.SupplySources, scan);
                }

                PlaceGlyphs(airbase, label, supplies && _supplies.TryGetValue(airbase, out var kinds) ? kinds : default);
                _seen.Add(airbase);
            }
        }

        _stale.Clear();
        foreach (var pair in _labels)
        {
            if (!_seen.Contains(pair.Key))
            {
                pair.Value.Destroy();
                _stale.Add(pair.Key);
            }
        }
        foreach (var airbase in _stale)
        {
            _labels.Remove(airbase);
            _glyphs.Remove(airbase);
        }
    }

    /// <summary>The airbase's ammo glyph, then its fuel glyph, after the name on its first line, each the height of the text.</summary>
    private void PlaceGlyphs(Airbase airbase, OutlinedText label, (bool Ammo, bool Fuel) kinds)
    {
        if (!_glyphs.TryGetValue(airbase, out var glyphs))
        {
            if (!kinds.Ammo && !kinds.Fuel)
            {
                return;
            }

            glyphs = (NewGlyph(label.Rect, SupplyKind.Ammo), NewGlyph(label.Rect, SupplyKind.Fuel));
            _glyphs.Add(airbase, glyphs);
        }

        var size = _settings.AirbaseNameSize.Value;
        var text = label.PreferredSize;
        var color = ThemeManager.Active?.ColorTheme.MapIconFriendly ?? Color.white;
        var x = text.x / 2f + GlyphGap + size / 2f;
        Place(glyphs.Ammo, kinds.Ammo);
        Place(glyphs.Fuel, kinds.Fuel);

        void Place(Image image, bool shown)
        {
            shown &= label.Ready;
            if (image.enabled != shown)
            {
                image.enabled = shown;
            }

            if (!shown)
            {
                return;
            }

            TransformWrites.SetSizeDelta(image.rectTransform, new Vector2(size, size));
            TransformWrites.SetLocalPosition(image.transform, new Vector3(x, -size / 2f, 0f));
            if (image.color != color) image.color = color;
            x += size + GlyphGap;
        }
    }

    private static Image NewGlyph(Transform parent, SupplyKind kind)
    {
        var image = new GameObject("SupplyGlyph", typeof(RectTransform)).AddComponent<Image>();
        image.rectTransform.SetParent(parent, false);
        image.sprite = SupplyGlyphs.For(kind, forMap: true);
        image.preserveAspect = true;
        image.raycastTarget = false;
        image.enabled = false;
        return image;
    }

    public void Reset()
    {
        if (_layer != null)
        {
            Object.Destroy(_layer.gameObject);
        }

        _layer = null;
        _labels.Clear();
        _glyphs.Clear();
        _supplies.Clear();
    }

    /// <summary>
    /// Takes the slot after the boundary layer, which keeps the first, and the approach line's layer, which keeps the
    /// one after it: over the boundary and the lines, under the runways and the game's unit icons. It moves only when
    /// out of place, since each move re-sorts the map's canvas.
    /// </summary>
    private RectTransform EnsureLayer(DynamicMap map)
    {
        if (_layer == null || _layer.parent != map.iconLayer.transform)
        {
            Reset();
            _layer = new GameObject("BaanishAirbaseLabelLayer", typeof(RectTransform)).GetComponent<RectTransform>();
            _layer.SetParent(map.iconLayer.transform, false);
            _layer.gameObject.AddComponent<Canvas>(); // so the game's icons moving every frame don't re-batch the names
        }

        var parent = _layer.parent;
        var slot = 0;
        while (slot < parent.childCount && parent.GetChild(slot) is { } child && child != _layer &&
               (child.name == AirbaseBoundaryOverlay.LayerName || child.name == RunwayMapOverlay.LineLayerName))
        {
            slot++;
        }
        if (_layer.GetSiblingIndex() != slot)
        {
            _layer.SetSiblingIndex(slot);
        }

        return _layer;
    }
}
