using System.Collections.Generic;
using System.Runtime.CompilerServices;
using NoMapOverhaul.Airbases;
using NoMapOverhaul.Drawing;
using NoMapOverhaul.MapTools;
using TMPro;
using UnityEngine;

namespace NoMapOverhaul.Runways;

/// <summary>
/// Draws runway strips, end numbers, and the approach line on the DynamicMap. The game uses one DynamicMap
/// for both the minimap and the full map, so a layer under its icon layer shows on both and inherits
/// their pan, zoom, and rotation. The approach line, its pattern, the way in and the hover mark have a layer of their
/// own under the airbase names and the runways, so a runway number or a name is never crossed out by a line. Sizes
/// are in map units times the inverse map scale, the same convention
/// the game's own icons use, so they read the same at every zoom.
/// </summary>
internal sealed class RunwayMapOverlay
{
    private const float LabelGap = 14f;

    /// <summary>How much of the runway's width a number painted on it spans.</summary>
    private const float PaintedSpan = 0.8f;

    /// <summary>How far in from the threshold a painted number starts, as a share of its height.</summary>
    private const float PaintedInset = 0.4f;

    /// <summary>A long runway zoomed far in would need thousands of dashes, mostly off screen; past this many the rest are left out.</summary>
    private const int MaxCentreLineDashes = 400;

    /// <summary>The shortest a centre line dash is drawn, in map icon units; zoomed out past it the line goes.</summary>
    private const float MinCentreLineDash = 2f;

    /// <summary>
    /// One square of the game's map grid, in meters: the map image is sized so 81920 m spans the grid's 16 squares
    /// (<c>MapSettings.MapSize / 81920 * 900</c> in <c>DynamicMap</c>), whatever the map. Its size on screen is a zoom
    /// level that means the same on every map.
    /// </summary>
    private const float GridSquareMeters = 5120f;

    private readonly ModSettings _settings;
    private readonly Dictionary<Airbase.Runway, RunwayGraphic> _graphics = new();
    private readonly HashSet<Airbase.Runway> _seen = new();
    private readonly List<Airbase.Runway> _stale = new();
    /// <summary>The approach line's layer name, which the names layer looks for to take the slot after it.</summary>
    public const string LineLayerName = "BaanishApproachLayer";

    private RectTransform? _layer;
    private RectTransform? _lineLayer;
    private ApproachLineGraphic? _approachLine;
    private readonly List<ApproachLineGraphic> _atcLines = new();
    private Quaternion _uprightFor = Quaternion.identity;

    public RunwayMapOverlay(ModSettings settings) => _settings = settings;

    /// <param name="patternLeft">For an end the player targeted, the side of its traffic pattern; null for the nearest runway's line.</param>
    /// <param name="carrier">True when the targeted end is a carrier's deck, which adds its orbit.</param>
    /// <param name="vtol">True when the player's aircraft can hover, which flies a carrier's smaller circuit and orbit.</param>
    /// <param name="aircraft">The flying aircraft, in meters, for a targeted end's way in; null while not flying.</param>
    /// <param name="atcPatterns">In ATC mode, the runway ends drawn with their patterns in their own colours; empty otherwise.</param>
    public void Render(DynamicMap map, IReadOnlyList<Airbase.Runway> runways, Airbase.Runway.RunwayUsage? approach, bool? patternLeft, bool carrier,
        bool orbit, int slot, bool vtol, System.Numerics.Vector2? aircraft, TextMeshProUGUI? hudStyle, IReadOnlyList<AtcPattern> atcPatterns)
    {
        var layer = EnsureLayer(map);
        var factor = map.mapDisplayFactor;
        var inverseScale = 1f / map.mapImage.transform.localScale.x;

        // Zoomed far out on the full map, every runway's numbers pile onto its airbase's name and units, so all of them
        // hide at one zoom. The minimap's own zoom keeps runways short too, but there the numbers are wanted.
        var numbersShown = !DynamicMap.mapMaximized ||
                           GridSquareMeters * factor / inverseScale >= _settings.RunwayNumbersMinGridSquare.Value;

        _seen.Clear();
        if (_settings.MapRunways.Value)
        {
            foreach (var runway in runways)
            {
                if (!_graphics.TryGetValue(runway, out var graphic))
                {
                    graphic = new RunwayGraphic(layer, runway);
                    _graphics.Add(runway, graphic);
                }

                graphic.Update(_settings, factor, inverseScale, numbersShown, hudStyle);
                _seen.Add(runway);
            }
        }

        _stale.Clear();
        foreach (var pair in _graphics)
        {
            if (!_seen.Contains(pair.Key))
            {
                pair.Value.Destroy();
                _stale.Add(pair.Key);
            }
        }
        foreach (var runway in _stale)
        {
            _graphics.Remove(runway);
        }

        KeepLineLayerUnderNames();
        _approachLine ??= new ApproachLineGraphic(_lineLayer!);
        _approachLine.Update(approach, patternLeft, carrier, orbit, slot, vtol, aircraft, _settings, factor, inverseScale, hudStyle);

        while (_atcLines.Count < atcPatterns.Count)
        {
            _atcLines.Add(new ApproachLineGraphic(_lineLayer!));
        }

        for (var i = 0; i < _atcLines.Count; i++)
        {
            if (i < atcPatterns.Count)
            {
                var pattern = atcPatterns[i];
                _atcLines[i].Update(pattern.Usage, pattern.PatternLeft, pattern.Carrier, pattern.Orbit, pattern.Slot, pattern.Vtol, aircraft: null, _settings, factor,
                    inverseScale, hudStyle, pattern.Color);
            }
            else
            {
                _atcLines[i].Update(null, null, false, false, 1, false, null, _settings, factor, inverseScale, hudStyle);
            }
        }
    }

    /// <summary>Per frame, so the mark keeps up with the cursor: marks the end the Runway tool would target, or none.</summary>
    public void UpdateHover(DynamicMap? map, Airbase.Runway.RunwayUsage? hovered)
    {
        if (_layer == null || map == null)
        {
            return;
        }

        _approachLine?.UpdateHover(hovered, _settings, map.mapDisplayFactor, 1f / map.mapImage.transform.localScale.x);
    }

    /// <summary>
    /// Per frame: numbers stand upright again once the heading-up minimap has turned <see cref="MinimapHeading.UprightStepDegrees"/>
    /// since they last did; a smaller tilt doesn't show, and every transform written has Unity re-batch the layer. Nothing
    /// to do while the map holds still, as the full map does, since each number is made upright when it's created.
    /// </summary>
    public void KeepLabelsUpright()
    {
        if (_layer == null)
        {
            return; // destroyed with the old scene's map; the next refresh rebuilds everything
        }

        var rotation = _layer.rotation;
        var step = DynamicMap.mapMaximized ? 0f : MinimapHeading.UprightStepDegrees;
        if (!MinimapHeading.Turned(_uprightFor.eulerAngles.z, rotation.eulerAngles.z, step))
        {
            return;
        }

        _uprightFor = rotation;
        foreach (var graphic in _graphics.Values)
        {
            graphic.KeepLabelsUpright();
        }

        _approachLine?.KeepLabelsUpright();
        foreach (var line in _atcLines)
        {
            line.KeepLabelsUpright();
        }
    }

    public void Reset()
    {
        if (_layer != null)
        {
            Object.Destroy(_layer.gameObject);
        }

        if (_lineLayer != null)
        {
            Object.Destroy(_lineLayer.gameObject);
        }

        _layer = null;
        _lineLayer = null;
        _approachLine = null;
        _atcLines.Clear();
        _graphics.Clear();
        _uprightFor = Quaternion.identity; // how every number is made
    }

    /// <summary>A scene change destroys the map and our layer with it, so a missing layer means every cached graphic is gone too.</summary>
    private RectTransform EnsureLayer(DynamicMap map)
    {
        if (_layer != null && _layer.parent == map.iconLayer.transform)
        {
            return _layer;
        }

        Reset();
        _layer = NewRect("BaanishRunwayLayer", map.iconLayer.transform);
        // A canvas of its own: Unity re-batches a whole canvas when anything in it moves, and the game's icons move every frame.
        _layer.gameObject.AddComponent<Canvas>();
        _layer.SetAsFirstSibling();
        _lineLayer = NewRect(LineLayerName, map.iconLayer.transform);
        _lineLayer.gameObject.AddComponent<Canvas>();
        return _layer;
    }

    /// <summary>
    /// Keeps the line layer in the slot after the boundary layer, which keeps the first, so the lines draw over the
    /// map and the boundary and under the names, the runways, and everything after them. It moves only when out of
    /// place, since each move re-sorts the map's canvas.
    /// </summary>
    private void KeepLineLayerUnderNames()
    {
        var first = _lineLayer!.parent.GetChild(0);
        var slot = first != _lineLayer && first.name == AirbaseBoundaryOverlay.LayerName ? 1 : 0;
        if (_lineLayer.GetSiblingIndex() != slot)
        {
            _lineLayer.SetSiblingIndex(slot);
        }
    }

    /// <summary>A dark rim keeps green graphics readable over the map's own bright green linework (Feldspar, cities).</summary>
    private static void ApplyEdges(FeatheredRect shape, ModSettings settings, float inverseScale) =>
        shape.SetEdges(settings.OutlineWidth.Value * inverseScale, settings.OutlineColor.Value, EdgeProfile.AntiAliasWidth * inverseScale);

    /// <summary>
    /// The numbers for a runway's Start and End, shared by the map labels and the HUD callout. Every number comes
    /// from the runway heading, as the game's clearance numbers it, then with <paramref name="painted"/> the paint
    /// table. A runway's <c>name</c> is ignored: missions set names that disagree with the paint (Ignus free flight
    /// calls a runway painted 06 "Runway 07"). A parallel runway adds its side letter, as Feldspar's 06L and 06R.
    /// </summary>
    internal static (string Start, string End) EndNumbers(Airbase.Runway runway, bool painted)
    {
        var airbase = painted ? runway.airbase?.SavedAirbase?.DisplayName : null; // no airbase, no paint override
        var side = ParallelSide(runway);
        return (RunwayNames.Painted(airbase, HeadingNumber(runway.GetDirection(reverse: false))) + side,
                RunwayNames.Painted(airbase, HeadingNumber(runway.GetDirection(reverse: true))) + RunwayNames.Mirrored(side));
    }

    private static readonly ConditionalWeakTable<Airbase.Runway, string> LandSides = new();

    /// <summary>The side letter for landing at the runway's Start, among every runway at its airbase.</summary>
    internal static string ParallelSide(Airbase.Runway runway)
    {
        return runway.airbase != null && !runway.airbase.AttachedAirbase && runway.airbase.runways != null
            ? LandSides.GetValue(runway, MeasureParallelSide)
            : MeasureParallelSide(runway);
    }

    private static string MeasureParallelSide(Airbase.Runway runway)
    {
        var runways = runway.airbase?.runways;
        if (runways == null)
        {
            return string.Empty;
        }

        var lines = new List<RunwayLine>(runways.Length);
        var index = -1;
        foreach (var other in runways)
        {
            if (other?.Start == null || other.End == null)
            {
                continue;
            }

            if (ReferenceEquals(other, runway))
            {
                index = lines.Count;
            }

            var start = other.Start.GlobalPosition();
            var end = other.End.GlobalPosition();
            lines.Add(new RunwayLine(new System.Numerics.Vector2(start.x, start.z), new System.Numerics.Vector2(end.x, end.z)));
        }

        return index < 0 ? string.Empty : RunwayNames.ParallelSide(lines, index);
    }

    /// <summary>The same arithmetic as <c>Airbase.Runway.GetName</c> for an unnamed runway, so the numbers match its clearance.</summary>
    private static string HeadingNumber(Vector3 direction)
    {
        var number = Mathf.RoundToInt(Quaternion.LookRotation(direction, Vector3.up).eulerAngles.y * 0.1f);
        return (number == 0 ? 36 : number).ToString("00");
    }

    private static Vector2 MapPoint(Transform transform, float factor)
    {
        var global = transform.GlobalPosition();
        return new Vector2(global.x, global.z) * factor;
    }

    /// <summary>Rotates a rect so its up axis points along <paramref name="direction"/> in map space (x east, y north).</summary>
    private static Quaternion MapRotation(Vector2 direction) =>
        Quaternion.Euler(0f, 0f, -Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg);

    private static RectTransform NewRect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static FeatheredRect NewFeatheredRect(string name, Transform parent, Vector2 pivot)
    {
        var shape = NewRect(name, parent).gameObject.AddComponent<FeatheredRect>();
        shape.raycastTarget = false;
        shape.rectTransform.pivot = pivot;
        return shape;
    }

    private sealed class RunwayGraphic
    {
        private readonly Airbase.Runway _runway;
        private readonly FeatheredRect _strip;
        private readonly FeatheredRectBatch _centreLine;
        private (Vector2 Start, Vector2 End, float InverseScale, float Width, float Dash, float Gap, Color Color, float Margin) _centreLineFor;
        private readonly OutlinedText _startLabel;
        private readonly OutlinedText _endLabel;
        private bool _startTurned;
        private bool _endTurned;
        private bool? _numbersPainted;
        private (string Start, string End) _numbers = (string.Empty, string.Empty);

        public RunwayGraphic(Transform layer, Airbase.Runway runway)
        {
            _runway = runway;
            _strip = NewFeatheredRect("RunwayStrip", layer, new Vector2(0.5f, 0.5f));
            _centreLine = NewRect("RunwayCentreLine", layer).gameObject.AddComponent<FeatheredRectBatch>(); // over its strip, under the numbers
            _centreLine.raycastTarget = false;
            _startLabel = new OutlinedText("RunwayLabel", layer, new Vector2(0.5f, 0.5f), TextAlignmentOptions.Center);
            _endLabel = new OutlinedText("RunwayLabel", layer, new Vector2(0.5f, 0.5f), TextAlignmentOptions.Center);
            KeepLabelsUpright();
        }

        public void Update(ModSettings settings, float factor, float inverseScale, bool numbersShown, TextMeshProUGUI? hudStyle)
        {
            var start = MapPoint(_runway.Start, factor);
            var end = MapPoint(_runway.End, factor);
            var axis = (end - start).normalized;

            var rect = _strip.rectTransform;
            TransformWrites.SetLocalPosition(rect, (start + end) * 0.5f);
            TransformWrites.SetLocalRotation(rect, MapRotation(axis));
            TransformWrites.SetSizeDelta(rect, new Vector2(
                Mathf.Max(_runway.GetWidth() * factor, settings.RunwayMinWidth.Value * inverseScale),
                Vector2.Distance(start, end)));
            _strip.color = settings.RunwayColor.Value;
            ApplyEdges(_strip, settings, inverseScale);

            var realWidth = _runway.GetWidth() * factor;
            UpdateCentreLine(start, end, axis, Mathf.Max(realWidth, settings.RunwayMinWidth.Value * inverseScale), settings, factor, inverseScale);

            // A number names the end a pilot lands at, so it sits by that end: past it, or painted on the runway there.
            // A land runway never turns (carriers get no runway graphic), so only the paint setting changes its numbers.
            var painted = settings.RunwayPaintedNumbers.Value;
            if (_numbersPainted != painted)
            {
                _numbers = EndNumbers(_runway, painted);
                _numbersPainted = painted;
            }

            var (startNumber, endNumber) = _numbers;
            var width = _runway.GetWidth() * factor;
            _startTurned = PlaceLabel(_startLabel, startNumber, start, axis, width, _startTurned, settings, inverseScale, hudStyle);
            _endTurned = PlaceLabel(_endLabel, endNumber, end, -axis, width, _endTurned, settings, inverseScale, hudStyle);

            _startLabel.Visible = numbersShown;
            _endLabel.Visible = numbersShown && (_runway.Reversable || settings.RunwayBothEnds.Value);
        }

        /// <summary>
        /// Dashes down the strip's middle, the pattern centred between the ends, kept clear of each end by one and a half
        /// strip widths, where a number painted on the runway sits. Dashes and gaps are in metres, so they grow as you zoom
        /// in like the paint; the line's width is in map icon units, so it stays a thin line. Zoomed out, once a dash
        /// would be shorter than <see cref="MinCentreLineDash"/>, the line isn't drawn. Rebuilt only when the runway's
        /// place on the map or a setting changes.
        /// </summary>
        private void UpdateCentreLine(Vector2 start, Vector2 end, Vector2 axis, float stripWidth, ModSettings settings, float factor, float inverseScale)
        {
            var dash = settings.CentreLineDash.Value * factor;
            var shown = settings.CentreLine.Value && dash >= MinCentreLineDash * inverseScale;
            var key = shown
                ? (start, end, inverseScale, settings.CentreLineWidth.Value, settings.CentreLineDash.Value, settings.CentreLineGap.Value,
                    settings.CentreLineColor.Value, stripWidth)
                : default;
            if (key == _centreLineFor)
            {
                return;
            }

            _centreLineFor = key;
            _centreLine.Clear();
            if (shown)
            {
                var cycle = dash + settings.CentreLineGap.Value * factor;
                var room = Vector2.Distance(start, end) - 3f * stripWidth;
                var count = room < dash ? 0 : Mathf.Min(MaxCentreLineDashes, Mathf.FloorToInt((room - dash) / cycle) + 1);
                var first = (start + end) * 0.5f - axis * ((count - 1) * cycle * 0.5f);
                var halfWidth = settings.CentreLineWidth.Value * inverseScale * 0.5f;
                var feather = EdgeProfile.AntiAliasWidth * inverseScale;
                Color32 color = settings.CentreLineColor.Value;
                for (var i = 0; i < count; i++)
                {
                    var center = first + axis * (i * cycle);
                    _centreLine.AddLine(center - axis * (dash * 0.5f), center + axis * (dash * 0.5f), halfWidth, color, feather);
                }
            }

            _centreLine.Apply();
        }

        /// <summary>A number turned with its runway keeps the runway's turn; every other number stands upright.</summary>
        public void KeepLabelsUpright()
        {
            if (!_startTurned)
            {
                _startLabel.Rect.rotation = Quaternion.identity;
            }

            if (!_endTurned)
            {
                _endLabel.Rect.rotation = Quaternion.identity;
            }
        }

        public void Destroy()
        {
            Object.Destroy(_strip.gameObject);
            Object.Destroy(_centreLine.gameObject);
            _startLabel.Destroy();
            _endLabel.Destroy();
        }

        /// <summary>
        /// Places the number for the end at <paramref name="threshold"/>, where a pilot flying <paramref name="landing"/>
        /// touches down. Once the runway is wide enough to hold the upright number across it at least "On runway from"
        /// times as large as it shows beside it, the number goes on the runway just past the threshold, growing with the
        /// runway as you zoom in. It stays upright, or with "Turn with runway" it turns to read for that pilot, like the
        /// paint. Returns whether it's turned.
        /// </summary>
        private static bool PlaceLabel(OutlinedText label, string number, Vector2 threshold, Vector2 landing, float runwayWidth,
            bool wasTurned, ModSettings settings, float inverseScale, TextMeshProUGUI? hudStyle)
        {
            var size = label.PreferredSize; // zero until the label first typesets, so it starts beside the runway
            // The text's box measured across the runway and along it, in the layer's frame. Upright, the box turns with
            // the minimap; turned, its up is the landing direction.
            var turn = settings.RunwayNumbersTurn.Value;
            var rotation = turn ? MapRotation(landing) : Quaternion.Inverse(label.Rect.parent.rotation);
            var right = (Vector2)(rotation * Vector3.right);
            var up = (Vector2)(rotation * Vector3.up);
            var across = new Vector2(-landing.y, landing.x);
            var acrossExtent = Mathf.Abs(Vector2.Dot(right, across)) * size.x + Mathf.Abs(Vector2.Dot(up, across)) * size.y;
            var alongExtent = Mathf.Abs(Vector2.Dot(right, landing)) * size.x + Mathf.Abs(Vector2.Dot(up, landing)) * size.y;
            var scale = acrossExtent > 0f ? PaintedSpan * runwayWidth / acrossExtent : 0f;
            var painted = settings.RunwayNumbersOnRunway.Value && scale >= inverseScale * settings.RunwayNumbersOnRunwayFrom.Value;
            var rimWidth = settings.TextOutlineWidth.Value;
            var turned = painted && turn;
            if (turned)
            {
                TransformWrites.SetLocalRotation(label.Rect, rotation);
            }
            else if (wasTurned)
            {
                label.Rect.rotation = Quaternion.identity;
            }

            if (painted)
            {
                TransformWrites.SetLocalPosition(label.Rect, threshold + landing * (alongExtent * scale * (0.5f + PaintedInset)));
                TransformWrites.SetLocalScale(label.Rect, Vector3.one * scale);
                rimWidth *= inverseScale / scale; // the rim keeps its width on screen as the number grows
            }
            else
            {
                // Parallel runways' numbers would land on each other past their thresholds when zoomed out, so an L or R
                // number steps aside, towards its own side, by half its width.
                var side = number.EndsWith("L") ? 1f : number.EndsWith("R") ? -1f : 0f;
                var left = new Vector2(-landing.y, landing.x);
                TransformWrites.SetLocalPosition(label.Rect,
                    threshold - landing * (LabelGap * inverseScale) + left * (side * size.x * 0.5f * inverseScale));
                TransformWrites.SetLocalScale(label.Rect, Vector3.one * inverseScale);
            }

            var labelSize = DynamicMap.mapMaximized ? settings.RunwayLabelSize.Value : settings.MinimapRunwayLabelSize.Value;
            label.Set(number, labelSize, settings.RunwayLabelColor.Value, settings.OutlineColor.Value, hudStyle,
                rimWidth);
            return turned;
        }
    }
}
