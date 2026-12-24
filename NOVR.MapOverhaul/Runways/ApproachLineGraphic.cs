using System.Collections.Generic;
using NoMapOverhaul.Drawing;
using NoMapOverhaul.MapTools;
using TMPro;
using UnityEngine;
using FlatVector = System.Numerics.Vector2;

namespace NoMapOverhaul.Runways;

/// <summary>
/// The approaches to one runway end on the map. The straight-in line is dashes out from the threshold, crossed by a
/// mark at every whole distance unit, and the marks numbered beside it (<see cref="ApproachLineLayout"/>). A targeted
/// end adds its traffic pattern (<see cref="ApproachPattern"/>), a thin solid circuit with a chevron on each leg
/// pointing the way it's flown, its corners turned as a jet flies them (<see cref="TurnPath"/>). Its final leg is left
/// to the straight-in line unless that's off, or as far as the line doesn't reach. A carrier's deck with Orbit on
/// draws its orbit and the turn in from astern instead (<see cref="CarrierOrbit"/>), with chevrons the way the orbit is
/// flown and final left to the line the same way (<see cref="ApproachPattern.Drawn"/>). All of it is one
/// <see cref="FeatheredRectBatch"/>, rebuilt only when the runway moves or a setting changes, which off a carrier is
/// every refresh. Lengths are in meters, so they grow as you zoom in; widths and chevrons are in map icon units, so
/// they stay the same size on screen. The numbers sit on the right of a pilot landing there, outside a left-hand
/// pattern, and stand upright on the turning minimap.
/// <para>
/// A targeted end also gets the way in from the aircraft (<see cref="ApproachGuidance"/>): short dashes from the
/// aircraft to the entry and on to where it joins, turning there onto the leg it joins and ending in a chevron. It
/// moves with the aircraft, so it's a second
/// batch of its own, rebuilt on each refresh while the aircraft or runway moves and leaving the first alone. A third
/// marks the runway end the Runway tool would target, under the cursor: a bar across the threshold and a short stub of
/// centre line off it, in the line's colour at full strength.
/// </para>
/// </summary>
internal sealed class ApproachLineGraphic
{
    /// <summary>How far a mark reaches each side of the line, past the line's own half width, in map icon units.</summary>
    private const float MarkReach = 4f;

    /// <summary>The gap between a mark's end and its number, in map icon units.</summary>
    private const float NumberGap = 2f;

    /// <summary>A leg's chevron, in map icon units: how far its arms reach back from its tip, and out to each side.</summary>
    private const float ChevronBack = 5f;
    private const float ChevronSide = 4f;

    /// <summary>The guidance's dashes and gaps, in map icon units, and how far from the aircraft's icon it starts.</summary>
    private const float GuidanceDash = 6f;
    private const float GuidanceGap = 5f;
    private const float GuidanceClearance = 14f;

    /// <summary>The orbit's chevrons, between the bow and the turn in, at these angles counter-clockwise from the bow.</summary>
    private static readonly float[] OrbitChevronDegrees = { 45f, 135f, 225f, 315f };

    /// <summary>A guidance leg zoomed far in would need thousands of dashes; past this many they spread out instead.</summary>
    private const int MaxGuidanceDashes = 60;

    /// <summary>The hover mark, in map icon units: how far the bar reaches past the strip's edge, its stub's dashes and gaps.</summary>
    private const float HoverBarReach = 5f;
    private const float HoverDash = 6f;
    private const float HoverGap = 4f;
    private const int HoverDashes = 3;

    private readonly RectTransform _layer;
    private readonly FeatheredRectBatch _line;
    private readonly FeatheredRectBatch _guidance;
    private readonly FeatheredRectBatch _hover;
    private readonly List<OutlinedText> _numbers = new();
    private OutlinedText? _pilotGlide;
    private float _nextGlide;
    private readonly FlatVector[] _corners = new FlatVector[ApproachPattern.CornerCount];
    private readonly float[] _cuts = new float[ApproachPattern.CornerCount];
    private readonly FlatVector[] _arc = new FlatVector[TurnPath.MaxPoints(360f)];
    private readonly FlatVector[] _route = new FlatVector[4];
    private readonly FlatVector[] _routePath = new FlatVector[2 + 2 * TurnPath.MaxPoints(180f)];
    private ((Vector2 Threshold, Vector2 FarEnd, float Factor, float InverseScale, float Width, Color Color, float Rim, Color RimColor) Where,
        (bool Line, float Length, DistanceUnit Unit, int Marks) Line,
        (PatternPicture Picture, bool Left, float Offset, float Upwind, float Beside, float Stagger, float TurnRadius, bool Carrier, bool Vtol) Pattern) _drawnFor;
    private (Vector2 Aircraft, Vector2 Waypoint, Vector2 Join, Vector2 Onward, float Factor, float Radius, float InverseScale, float Width, Color Color, float Rim, Color RimColor)
        _guidanceFor;
    private (Vector2 Threshold, Vector2 FarEnd, float InverseScale, float StripWidth, float Width, Color Color, float Rim, Color RimColor) _hoverFor;

    public ApproachLineGraphic(RectTransform layer)
    {
        _layer = layer;
        _line = NewBatch("ApproachLine", layer);
        _guidance = NewBatch("ApproachGuidance", layer);
        _hover = NewBatch("RunwayHover", layer);
    }

    /// <param name="patternLeft">For the end the player targeted, the side its traffic pattern is on; null for the nearest runway's line.</param>
    /// <param name="carrier">True when the targeted end is a carrier's deck, which sizes its circuit for the aircraft.</param>
    /// <param name="orbit">True on a targeted carrier deck with Orbit on in the Runway tool: its orbit shows instead of the circuit and the way in leads onto it.</param>
    /// <param name="slot">The pilot's place in the landing queue, 1 to <see cref="ApproachPattern.SlotCount"/>, which turns base later.</param>
    /// <param name="vtol">True when the player's aircraft can hover, which flies a carrier's smaller circuit and orbit.</param>
    /// <param name="aircraft">The flying aircraft, in meters, which a targeted end draws the way in from; null while not flying.</param>
    /// <param name="colorOverride">A colour in place of the approach line's setting, as ATC mode gives each pattern its own.</param>
    public void Update(Airbase.Runway.RunwayUsage? approach, bool? patternLeft, bool carrier, bool orbit, int slot, bool vtol, FlatVector? aircraft, ModSettings settings,
        float factor,
        float inverseScale, TextMeshProUGUI? hudStyle, Color? colorOverride = null)
    {
        if (approach is not { } usage)
        {
            if (_pilotGlide != null) _pilotGlide.Visible = false;
            Rebuild(default);
            RebuildGuidance(default);
            HideNumbersFrom(0);
            return;
        }

        var unit = NavFormat.Resolve(settings.MapToolUnits.Value, PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric);
        var length = settings.ApproachLineLengthKm.Value * 1000f;
        var metersPerIconUnit = inverseScale / factor;
        var line = settings.ApproachLine.Value;
        var marks = line && settings.ApproachDistanceMarks.Value ? ApproachLineLayout.MarkCount(length, unit, metersPerIconUnit) : 0;
        var numbered = marks > 0 && ApproachLineLayout.NumbersShown(unit, metersPerIconUnit) ? marks : 0;
        var threshold = MapPoint(usage.GetStart(), factor);
        var farEnd = MapPoint(usage.GetEnd(), factor);
        var width = settings.ApproachLineWidth.Value * inverseScale;
        var (patternOffset, turnRadius, beside, slotStep) = ApproachPattern.Size(carrier, vtol, settings.ApproachPatternOffsetNm.Value * NavFormat.MetersPerNauticalMile);
        var (picture, stagger) = ApproachPattern.Drawn(patternLeft is not null && settings.ApproachPattern.Value, orbit, slot, slotStep);
        var upwind = settings.ApproachPatternUpwindNm.Value * NavFormat.MetersPerNauticalMile;
        var lineColor = colorOverride ?? settings.ApproachLineColor.Value;
        var rim = settings.ApproachBorderWidth.Value * inverseScale;
        var rimColor = settings.OutlineColor.Value;
        Rebuild(((threshold, farEnd, factor, inverseScale, width, lineColor, rim, rimColor), (line, length, unit, marks),
            (picture, patternLeft ?? true, patternOffset, upwind, beside, stagger, turnRadius, carrier, vtol)));

        var route = patternLeft is { } left && aircraft is { } flying && settings.ApproachJoinGuidance.Value
            ? ApproachGuidance.Choose(flying, Flat(threshold / factor), Flat(farEnd / factor), left, patternOffset, upwind,
                orbit ? CarrierOrbit.Of(Flat(threshold / factor), Flat(farEnd / factor), left, vtol) : null, stagger)
            : default;
        RebuildGuidance(route.Kind == JoinKind.None
            ? default
            : (Map(aircraft!.Value, factor), Map(route.Waypoint, factor), Map(route.Join, factor), new Vector2(route.Onward.X, route.Onward.Y), factor,
                turnRadius, inverseScale, width, lineColor, rim, rimColor));

        var outward = (threshold - farEnd).normalized;
        var right = new Vector2(-outward.y, outward.x);
        var labelSize = DynamicMap.mapMaximized ? settings.RunwayLabelSize.Value : settings.MinimapRunwayLabelSize.Value;
        var color = lineColor;
        color.a = 1f;
        for (var mark = 1; mark <= numbered; mark++)
        {
            if (_numbers.Count < mark)
            {
                var created = new OutlinedText("ApproachNumber", _layer, new Vector2(0.5f, 0.5f), TextAlignmentOptions.Center);
                created.Rect.rotation = Quaternion.identity;
                _numbers.Add(created);
            }

            var label = _numbers[mark - 1];
            label.Visible = true;
            TransformWrites.SetLocalScale(label.Rect, Vector3.one * inverseScale);
            label.Set(ApproachLineLayout.MarkNumber(mark, unit), labelSize, color, settings.OutlineColor.Value, hudStyle, settings.TextOutlineWidth.Value);

            // The upright text's box measured across the line, in the layer's frame, so its near edge clears the mark.
            var size = label.PreferredSize;
            var upright = Quaternion.Inverse(_layer.rotation);
            var across = Mathf.Abs(Vector2.Dot(upright * Vector3.right, right)) * size.x + Mathf.Abs(Vector2.Dot(upright * Vector3.up, right)) * size.y;
            var offset = width * 0.5f + (MarkReach + NumberGap + across * 0.5f) * inverseScale;
            TransformWrites.SetLocalPosition(label.Rect,
                threshold + outward * (ApproachLineLayout.MarkMeters(mark, unit) * factor) + right * offset);
        }

        HideNumbersFrom(numbered);
        if (aircraft is { } position && picture == PatternPicture.Circuit && DynamicMap.mapMaximized && settings.MapToolGlideScale.Value)
        {
            if (Time.unscaledTime >= _nextGlide)
            {
                _nextGlide = Time.unscaledTime + 1f;
                var pilot = SceneSingleton<CombatHUD>.i?.aircraft;
                if (pilot != null && pilot.definition != null && ApproachRunways.GlideDeviation(pilot, usage, _corners) is { } deviation)
                {
                    _pilotGlide ??= new OutlinedText("PilotGlide", _layer, new Vector2(1f, 0f), TextAlignmentOptions.BottomRight);
                    _pilotGlide.Set(GlidePath.PilotLabel(ApproachRunways.HeightAboveRunway(pilot, usage), deviation, unit), labelSize * 1.2f, color,
                        settings.OutlineColor.Value, hudStyle, settings.TextOutlineWidth.Value);
                    _pilotGlide.Visible = true;
                }
                else if (_pilotGlide != null) _pilotGlide.Visible = false;
            }

            if (_pilotGlide != null && _pilotGlide.Rect.gameObject.activeSelf)
            {
                TransformWrites.SetLocalScale(_pilotGlide.Rect, Vector3.one * inverseScale);
                TransformWrites.SetLocalPosition(_pilotGlide.Rect, Map(position, factor) + new Vector2(-16f, 16f) * inverseScale);
            }
        }
        else if (_pilotGlide != null) _pilotGlide.Visible = false;
    }

    /// <summary>Called as the heading-up minimap turns, like the runway numbers.</summary>
    public void KeepLabelsUpright()
    {
        foreach (var label in _numbers)
        {
            label.Rect.rotation = Quaternion.identity;
        }
    }

    private void HideNumbersFrom(int first)
    {
        for (var i = first; i < _numbers.Count; i++)
        {
            _numbers[i].Visible = false;
        }
    }

    /// <summary>Per frame: marks the end the Runway tool would target, or with null takes the mark away.</summary>
    public void UpdateHover(Airbase.Runway.RunwayUsage? hovered, ModSettings settings, float factor, float inverseScale)
    {
        var key = default((Vector2 Threshold, Vector2 FarEnd, float InverseScale, float StripWidth, float Width, Color Color, float Rim, Color RimColor));
        if (hovered is { } usage)
        {
            var color = settings.ApproachLineColor.Value;
            color.a = 1f;
            key = (MapPoint(usage.GetStart(), factor), MapPoint(usage.GetEnd(), factor), inverseScale,
                Mathf.Max(usage.Runway.GetWidth() * factor, settings.RunwayMinWidth.Value * inverseScale),
                settings.ApproachLineWidth.Value * 2f * inverseScale, color, settings.ApproachBorderWidth.Value * inverseScale, settings.OutlineColor.Value);
        }

        if (key == _hoverFor)
        {
            return;
        }

        _hoverFor = key;
        _hover.Clear();
        if (key.InverseScale > 0f && key.Threshold != key.FarEnd)
        {
            var where = (key.Threshold, key.FarEnd, 1f, key.InverseScale, key.Width, key.Color, key.Rim, key.RimColor);
            var outward = (key.Threshold - key.FarEnd).normalized;
            var across = new Vector2(-outward.y, outward.x) * (key.StripWidth * 0.5f + HoverBarReach * key.InverseScale);
            AddSegment(_hover, where, key.Threshold - across, key.Threshold + across);
            for (var i = 0; i < HoverDashes; i++)
            {
                var from = key.Threshold + outward * ((HoverGap + i * (HoverDash + HoverGap)) * key.InverseScale);
                AddSegment(_hover, where, from, from + outward * (HoverDash * key.InverseScale));
            }
        }

        _hover.Apply();
    }

    private void Rebuild(((Vector2 Threshold, Vector2 FarEnd, float Factor, float InverseScale, float Width, Color Color, float Rim, Color RimColor) Where,
        (bool Line, float Length, DistanceUnit Unit, int Marks) Line,
        (PatternPicture Picture, bool Left, float Offset, float Upwind, float Beside, float Stagger, float TurnRadius, bool Carrier, bool Vtol) Pattern) key)
    {
        if (key == _drawnFor)
        {
            return;
        }

        _drawnFor = key;
        _line.Clear();
        var where = key.Where;
        if (where.Factor > 0f && where.Threshold != where.FarEnd)
        {
            var outward = (where.Threshold - where.FarEnd).normalized;
            if (key.Line.Line)
            {
                AddLine(where, outward, key.Line.Length, key.Line.Unit, key.Line.Marks);
            }

            if (key.Pattern.Picture == PatternPicture.Circuit)
            {
                AddPattern(where, key.Pattern, key.Line.Line ? key.Line.Length : 0f);
            }

            if (key.Pattern.Picture == PatternPicture.Orbit)
            {
                AddOrbit(where, key.Pattern.Left, key.Pattern.Vtol, key.Line.Line ? key.Line.Length : 0f);
            }
        }

        _line.Apply();
    }

    /// <summary>
    /// Dashes from just clear of the aircraft's icon to the waypoint and on to the join, turning there onto the leg
    /// joined, with a chevron where the turn ends.
    /// </summary>
    private void RebuildGuidance(
        (Vector2 Aircraft, Vector2 Waypoint, Vector2 Join, Vector2 Onward, float Factor, float Radius, float InverseScale, float Width, Color Color, float Rim, Color RimColor) key)
    {
        if (key == _guidanceFor)
        {
            return;
        }

        _guidanceFor = key;
        _guidance.Clear();
        if (key.InverseScale > 0f)
        {
            var where = (key.Aircraft, key.Join, 1f, key.InverseScale, key.Width, key.Color, key.Rim, key.RimColor);
            var clearance = GuidanceClearance * key.InverseScale;
            var count = 0;
            var first = Vector2.Distance(key.Aircraft, key.Waypoint) > clearance ? key.Waypoint : key.Join;
            var start = Vector2.Distance(key.Aircraft, first) > clearance ? key.Aircraft + (first - key.Aircraft).normalized * clearance : key.Aircraft;
            _route[count++] = Flat(start);
            if (first != key.Join)
            {
                _route[count++] = Flat(key.Waypoint);
            }

            var radius = key.Radius * key.Factor;
            _route[count++] = Flat(key.Join);
            _route[count++] = Flat(key.Join + key.Onward * (radius * 4f));
            var points = TurnPath.Round(_route, count, radius, _cuts, _routePath) - 1;
            AddDashes(where, _routePath, points);
            var end = Map(_routePath[points - 1], 1f);
            var along = points > 1 ? end - Map(_routePath[points - 2], 1f) : key.Onward;
            if (along.sqrMagnitude > 1e-6f)
            {
                AddChevron(_guidance, where, end, along.normalized);
            }
        }

        _guidance.Apply();
    }

    /// <summary>Dashes along the first <paramref name="count"/> points of <paramref name="path"/>, carried on round its bends.</summary>
    private void AddDashes((Vector2 Threshold, Vector2 FarEnd, float Factor, float InverseScale, float Width, Color Color, float Rim, Color RimColor) where,
        FlatVector[] path, int count)
    {
        var length = 0f;
        for (var i = 1; i < count; i++)
        {
            length += FlatVector.Distance(path[i - 1], path[i]);
        }

        var cycle = Mathf.Max((GuidanceDash + GuidanceGap) * where.InverseScale, length / MaxGuidanceDashes);
        var dash = cycle * GuidanceDash / (GuidanceDash + GuidanceGap);
        var walked = 0f;
        for (var i = 1; i < count; i++)
        {
            var from = Map(path[i - 1], 1f);
            var to = Map(path[i], 1f);
            var chord = Vector2.Distance(from, to);
            if (chord < 1e-6f)
            {
                continue;
            }

            var along = (to - from) / chord;
            for (var k = Mathf.Floor(walked / cycle); k * cycle < walked + chord; k++)
            {
                var a = Mathf.Max(k * cycle - walked, 0f);
                var b = Mathf.Min(k * cycle + dash - walked, chord);
                if (b > a)
                {
                    AddSegment(_guidance, where, from + along * a, from + along * b);
                }
            }

            walked += chord;
        }
    }

    private void AddLine((Vector2 Threshold, Vector2 FarEnd, float Factor, float InverseScale, float Width, Color Color, float Rim, Color RimColor) where,
        Vector2 outward, float length, DistanceUnit unit, int marks)
    {
        var dashes = ApproachLineLayout.DashCount(length, unit);
        for (var i = 0; i < dashes; i++)
        {
            var (from, to) = ApproachLineLayout.Dash(i, length, unit);
            AddSegment(_line, where, where.Threshold + outward * (from * where.Factor), where.Threshold + outward * (to * where.Factor));
        }

        var across = new Vector2(-outward.y, outward.x) * (where.Width * 0.5f + MarkReach * where.InverseScale);
        for (var mark = 1; mark <= marks; mark++)
        {
            var center = where.Threshold + outward * (ApproachLineLayout.MarkMeters(mark, unit) * where.Factor);
            AddSegment(_line, where, center - across, center + across);
        }
    }

    /// <summary>
    /// The legs from beside the threshold round to the threshold, each with a chevron at the middle of its straight part
    /// and each corner turned. With the straight-in line drawn, at <paramref name="lineLength"/> above 0, final stops where
    /// the line starts, and has no chevron.
    /// </summary>
    private void AddPattern((Vector2 Threshold, Vector2 FarEnd, float Factor, float InverseScale, float Width, Color Color, float Rim, Color RimColor) where,
        (PatternPicture Picture, bool Left, float Offset, float Upwind, float Beside, float Stagger, float TurnRadius, bool Carrier, bool Vtol) pattern, float lineLength)
    {
        ApproachPattern.Corners(Flat(where.Threshold / where.Factor), Flat(where.FarEnd / where.Factor), pattern.Left, pattern.Offset, pattern.Upwind,
            pattern.Beside, pattern.Stagger, _corners);
        TurnPath.Cuts(_corners, ApproachPattern.CornerCount, pattern.TurnRadius, _cuts);
        var finalLeg = ApproachPattern.CornerCount - 2;
        for (var leg = 0; leg <= finalLeg; leg++)
        {
            var corner = Map(_corners[leg], where.Factor);
            var next = Map(_corners[leg + 1], where.Factor);
            var along = (next - corner).normalized;
            var from = corner + along * (_cuts[leg] * where.Factor);
            var to = next - along * (_cuts[leg + 1] * where.Factor);
            if (leg == finalLeg && lineLength > 0f)
            {
                var lineEnd = where.Threshold - along * (lineLength * where.Factor);
                if (Vector2.Dot(lineEnd - from, along) > 0f)
                {
                    AddSegment(_line, where, from, lineEnd);
                }

                break;
            }

            AddSegment(_line, where, from, to);
            if ((to - from).sqrMagnitude > Square(ChevronBack * where.InverseScale))
            {
                AddChevron(_line, where, (from + to) * 0.5f + along * (ChevronBack * 0.5f * where.InverseScale), along);
            }

            if (leg < finalLeg)
            {
                AddPath(where, TurnPath.Arc(_corners[leg], _corners[leg + 1], _corners[leg + 2], _cuts[leg + 1], _arc));
            }
        }
    }

    /// <summary>
    /// The carrier's orbit, with chevrons the way it's flown, the turn in from it onto final, and final from the roll out
    /// to the deck, which stops where the straight-in line starts as the circuit's final does.
    /// </summary>
    private void AddOrbit((Vector2 Threshold, Vector2 FarEnd, float Factor, float InverseScale, float Width, Color Color, float Rim, Color RimColor) where,
        bool left, bool vtol, float lineLength)
    {
        var orbit = CarrierOrbit.Of(Flat(where.Threshold / where.Factor), Flat(where.FarEnd / where.Factor), left, vtol);
        var bow = FlatVector.Normalize(Flat(where.FarEnd - where.Threshold));
        AddPath(where, TurnPath.Around(orbit.Ship, orbit.Ship + bow * orbit.Radius, 2f * Mathf.PI, _arc));
        foreach (var degrees in OrbitChevronDegrees)
        {
            var angle = degrees * Mathf.Deg2Rad;
            var radial = new FlatVector(bow.X * Mathf.Cos(angle) - bow.Y * Mathf.Sin(angle), bow.X * Mathf.Sin(angle) + bow.Y * Mathf.Cos(angle));
            var point = orbit.Ship + radial * orbit.Radius;
            var heading = orbit.Heading(point);
            AddChevron(_line, where, Map(point, where.Factor), new Vector2(heading.X, heading.Y));
        }

        var turnIn = TurnPath.Around(orbit.TurnCenter, orbit.Leave, orbit.Sweep, _arc);
        AddPath(where, turnIn);
        var middle = Map(_arc[turnIn / 2], where.Factor);
        AddChevron(_line, where, middle, (middle - Map(_arc[turnIn / 2 - 1], where.Factor)).normalized);

        var landing = (where.FarEnd - where.Threshold).normalized;
        var rollOut = Map(orbit.RollOut, where.Factor);
        var finalEnd = where.Threshold - landing * (lineLength * where.Factor);
        if (Vector2.Dot(finalEnd - rollOut, landing) > 0f)
        {
            AddSegment(_line, where, rollOut, finalEnd);
        }
    }

    /// <summary>Joins the first <paramref name="count"/> points of <see cref="_arc"/>, in meters, with solid segments.</summary>
    private void AddPath((Vector2 Threshold, Vector2 FarEnd, float Factor, float InverseScale, float Width, Color Color, float Rim, Color RimColor) where,
        int count)
    {
        for (var i = 1; i < count; i++)
        {
            AddSegment(_line, where, Map(_arc[i - 1], where.Factor), Map(_arc[i], where.Factor));
        }
    }

    private static float Square(float value) => value * value;

    private static void AddChevron(FeatheredRectBatch batch,
        (Vector2 Threshold, Vector2 FarEnd, float Factor, float InverseScale, float Width, Color Color, float Rim, Color RimColor) where, Vector2 tip,
        Vector2 along)
    {
        var back = tip - along * (ChevronBack * where.InverseScale);
        var side = new Vector2(-along.y, along.x) * (ChevronSide * where.InverseScale);
        AddSegment(batch, where, back + side, tip);
        AddSegment(batch, where, back - side, tip);
    }

    private static void AddSegment(FeatheredRectBatch batch,
        (Vector2 Threshold, Vector2 FarEnd, float Factor, float InverseScale, float Width, Color Color, float Rim, Color RimColor) where, Vector2 from,
        Vector2 to)
    {
        var along = to - from;
        var length = along.magnitude;
        if (length > 1e-5f)
        {
            batch.Add((from + to) * 0.5f, along / length, new Vector2(length * 0.5f, where.Width * 0.5f), where.Color, where.Rim, where.RimColor,
                EdgeProfile.AntiAliasWidth * where.InverseScale);
        }
    }

    private static FeatheredRectBatch NewBatch(string name, RectTransform layer)
    {
        var batch = new GameObject(name, typeof(RectTransform)).AddComponent<FeatheredRectBatch>();
        batch.rectTransform.SetParent(layer, false);
        batch.raycastTarget = false;
        batch.RimsUnder = true;
        return batch;
    }

    private static FlatVector Flat(Vector2 point) => new(point.x, point.y);

    private static Vector2 Map(FlatVector meters, float factor) => new Vector2(meters.X, meters.Y) * factor;

    private static Vector2 MapPoint(Transform transform, float factor)
    {
        var global = transform.GlobalPosition();
        return new Vector2(global.x, global.z) * factor;
    }
}
