using System;
using System.Collections.Generic;
using System.Numerics;
using NoMapOverhaul.MapTools.Circle;

namespace NoMapOverhaul.MapTools;

/// <summary>Where the map placed the labels of the shapes in the store, which may be a slot or a leader away from their first.</summary>
public interface ILabelPlacements
{
    /// <summary>
    /// The box of <paramref name="shape"/>'s label at <paramref name="index"/>, counted in the order its draw adds
    /// labels, in icon units. False if the map hasn't placed it.
    /// </summary>
    bool TryGetBox(MapShape shape, int index, out LabelBox box);
}

/// <summary>
/// Finds the shape under a click by drawing each shape into itself and measuring how close every stroke passes, so any
/// shape a tool can draw can be picked without the picker knowing its type. Distances are meters.
/// </summary>
public sealed class ShapeHitTest : IMapCanvas, ICircleNames
{
    private static readonly float BarbCos = MathF.Cos(MapCanvasMetrics.ArrowBarbDegrees * MathF.PI / 180f);
    private static readonly float BarbSin = MathF.Sin(MapCanvasMetrics.ArrowBarbDegrees * MathF.PI / 180f);

    private readonly IMapToolContext _view;
    private readonly ILabelPlacements? _placements;
    private Vector2 _point;
    private float _nearest;
    private MapShape? _shape;
    private int _labelIndex;

    public ShapeHitTest(IMapToolContext view, ILabelPlacements? placements = null)
    {
        _view = view;
        _placements = placements;
    }

    public DistanceUnit Units => _view.Units;
    public float MetersPerIconUnit => _view.MetersPerIconUnit;
    public float TextSize => _view.TextSize;
    public MapPoint? OwnAircraft => _view.OwnAircraft;

    /// <summary>The shape drawn nearest the point, within reach; on a tie the topmost. Null if none is in reach.</summary>
    public MapShape? Find(IReadOnlyList<MapShape> shapes, Vector2 point, float reach) =>
        Find(shapes, Array.Empty<MapShape>(), point, reach);

    public MapShape? Find(IReadOnlyList<MapShape> local, IReadOnlyList<MapShape> received, Vector2 point, float reach)
    {
        _point = point;
        MapShape? best = null;
        var bestDistance = float.MaxValue;
        for (var i = local.Count + received.Count - 1; i >= 0; i--)
        {
            _nearest = float.MaxValue;
            _shape = i >= local.Count ? received[i - local.Count] : local[i];
            if (_shape.Color.A == 0) continue;
            _labelIndex = 0;
            _shape.Draw(this);
            if (_nearest <= reach && _nearest < bestDistance)
            {
                best = _shape;
                bestDistance = _nearest;
            }
        }

        _shape = null;
        return best;
    }

    public bool TryResolve(MapPoint point, out Vector2 position) => _view.TryResolve(point, out position);

    string? ICircleNames.CircleName(CircleShape circle, bool cockpit) => circle.NameOn(_view, cockpit);

    public bool TryResolveWorld(MapPoint point, out Vector3 position) => _view.TryResolveWorld(point, out position);

    public void Line(Vector2 from, Vector2 to, ShapeColor color) => Measure(SegmentDistance(from, to));

    /// <summary>The shaft and both barbs, sized as the map draws them: the barbs of a wide line reach well past the eraser's reach from the shaft.</summary>
    public void Arrow(Vector2 from, Vector2 to, ShapeColor color)
    {
        Measure(SegmentDistance(from, to));
        var shaft = to - from;
        var length = shaft.Length();
        if (length <= 0f)
        {
            return;
        }

        var back = -shaft / length * MathF.Min(MapCanvasMetrics.ArrowHeadPerLineWidth * _view.LineWidth * MetersPerIconUnit, length);
        Measure(SegmentDistance(to, to + new Vector2(back.X * BarbCos - back.Y * BarbSin, back.X * BarbSin + back.Y * BarbCos)));
        Measure(SegmentDistance(to, to + new Vector2(back.X * BarbCos + back.Y * BarbSin, back.Y * BarbCos - back.X * BarbSin)));
    }

    public void Polyline(IReadOnlyList<Vector2> points, ShapeColor color)
    {
        if (points.Count == 1)
        {
            Measure(Vector2.Distance(_point, points[0]));
        }

        for (var i = 1; i < points.Count; i++)
        {
            Measure(SegmentDistance(points[i - 1], points[i]));
        }
    }

    public void Circle(Vector2 center, float radius, ShapeColor color) =>
        Measure(MathF.Abs(Vector2.Distance(_point, center) - radius));

    public void Marker(Vector2 position, ShapeColor color) =>
        Measure(MathF.Max(0f, Vector2.Distance(_point, position) - MapCanvasMetrics.MarkerRadius * MetersPerIconUnit));

    /// <summary>
    /// The label's box where the map placed it, so a click anywhere on the plate counts. A label the map hasn't placed
    /// is boxed by its longest line and its line count, in its first slot.
    /// </summary>
    public void Label(LabelAnchor anchor, string text, ShapeColor color, Runways.GlideScale? glide = null, LineAccent? accent = null, float textScale = 1f)
    {
        var unit = MetersPerIconUnit;
        if (_placements == null || _shape == null || !_placements.TryGetBox(_shape, _labelIndex++, out var box))
        {
            var (columns, lines) = TextExtent(text);
            var size = TextSize * textScale;
            var half = LabelLayout.HalfSize(anchor.Kind, new Vector2(columns * size * MapCanvasMetrics.CharWidth, lines * size), size);
            LabelLayout.Candidate(anchor.Scaled(1f / unit), half, 0, out _, out var center);
            box = LabelBox.Around(center, half);
        }

        var point = _point / unit;
        Measure(Vector2.Distance(box.Nearest(point), point) * unit);
    }

    private static (int Columns, int Lines) TextExtent(string text)
    {
        int columns = 0, lines = 1, run = 0;
        foreach (var character in text)
        {
            if (character == '\n')
            {
                lines++;
                run = 0;
            }
            else
            {
                columns = Math.Max(columns, ++run);
            }
        }

        return (columns, lines);
    }

    private void Measure(float distance) => _nearest = MathF.Min(_nearest, distance);

    private float SegmentDistance(Vector2 from, Vector2 to)
    {
        var along = to - from;
        var lengthSquared = along.LengthSquared();
        var t = lengthSquared > 0f ? Math.Clamp(Vector2.Dot(_point - from, along) / lengthSquared, 0f, 1f) : 0f;
        return Vector2.Distance(_point, from + along * t);
    }
}
