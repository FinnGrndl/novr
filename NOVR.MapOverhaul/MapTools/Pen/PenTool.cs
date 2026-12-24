using System;
using System.Collections.Generic;
using System.Numerics;

namespace NoMapOverhaul.MapTools.Pen;

/// <summary>
/// Pen strokes: drag freehand or hold Shift to draw a straight segment. Freehand points closer than
/// <see cref="MinPointGap"/> to the last one are dropped as the pen moves, and the finished stroke is simplified with
/// <see cref="StrokeSimplifier"/>, so a stroke costs few of the MaxPenPoints budget. A stroke that runs out of budget
/// stops where it ran out, is kept up to there, and the menu says why.
/// </summary>
public sealed class PenTool : MapTool
{
    /// <summary>Closest the next kept point may be to the last, in icon units: a few screen pixels.</summary>
    public const float MinPointGap = 3f;

    /// <summary>How far the simplified stroke may stray from the drawn one, in icon units: well under the line width, so it looks the same.</summary>
    public const float Tolerance = 0.75f;

    private const string IdleStatus = "Drag on the map to draw.";
    private const string LimitStatus = "Pen point limit reached: erase or undo a stroke to draw more.";

    private readonly List<Vector2> _points = new();
    private readonly Func<bool>? _straightModifier;
    private readonly Func<Vector2>? _screenPointerInIconUnits;
    private int _lastStrokeId;
    private Vector2 _mouseDown;
    private bool _shiftClick;
    private bool _straightEnd;
    private bool _drawing;
    private bool _stopped;
    private bool _squeezed;
    private int? _limitedAt;
    private int _room;
    private float _gapSquared;
    private float _tolerance;

    public PenTool(IMapToolContext context, Func<bool>? straightModifier = null, Func<Vector2>? screenPointerInIconUnits = null)
        : base(context)
    {
        _straightModifier = straightModifier;
        _screenPointerInIconUnits = screenPointerInIconUnits;
    }

    public override string Name => "Pen";

    public override bool CapturesDrag => true;

    public override bool InProgress => _drawing;

    /// <summary>
    /// Empty at the shape cap, so the menu shows its own limit message. The pen's own limit message lasts until the
    /// drawings change, since an erase or undo may have made room.
    /// </summary>
    public override string Status => Warning ? LimitStatus : Context.Shapes.IsFull ? string.Empty : IdleStatus;

    public override bool Warning => _stopped || _limitedAt == Context.Shapes.Version;

    public override void OnActivate() => _lastStrokeId = 0;

    public override void OnDeactivate() => Drop();

    public override void OnMissionStart()
    {
        OnDeactivate();
        _lastStrokeId = 0;
        _limitedAt = null;
    }

    public override void OnPointerDown(MapPointer pointer)
    {
        Drop();
        InvalidateOverlay();
        var shapes = Context.Shapes;
        _room = shapes.MaxPoints - shapes.PointCount;
        _limitedAt = _room < 1 ? shapes.Version : null;
        var shift = _straightModifier?.Invoke() == true;
        if (_limitedAt != null || (shapes.IsFull && (!shift || LastStroke(shapes) == null)))
        {
            return;
        }

        // Pan and zoom are blocked while the button is held, so the scale holds for the whole stroke.
        var metersPerUnit = Context.MetersPerIconUnit;
        _gapSquared = MinPointGap * metersPerUnit * (MinPointGap * metersPerUnit);
        _tolerance = Tolerance * metersPerUnit;
        _points.Add(pointer.Position);
        _shiftClick = shift;
        _mouseDown = shift && _screenPointerInIconUnits != null ? _screenPointerInIconUnits() : pointer.Position;
        _drawing = true;
    }

    public override void OnPointerDrag(MapPointer pointer)
    {
        if (_drawing)
        {
            MoveStroke(pointer.Position);
        }
    }

    /// <summary>A click leaves a dot unless it extends a stroke.</summary>
    public override void OnPointerUp(MapPointer pointer)
    {
        if (!_drawing)
        {
            return;
        }

        MoveStroke(pointer.Position);
        var shapes = Context.Shapes;
        var previous = _shiftClick ? LastStroke(shapes) : null;
        if (previous != null)
        {
            if (pointer.Position == previous.Points[previous.PointCount - 1])
            {
                Drop();
                InvalidateOverlay();
                return;
            }
            _points.Clear();
            _points.AddRange(previous.Points);
            _points.Add(pointer.Position);
        }
        else
        {
            if (_shiftClick)
            {
                _points[0] = pointer.Position;
            }
            StrokeSimplifier.Simplify(_points, _tolerance);
        }

        var stroke = new PenStroke(_points.ToArray(), previous?.Color ?? Context.Color);
        var limited = _stopped;
        Drop();
        InvalidateOverlay();
        if (previous == null ? shapes.Add(stroke) : shapes.Replace(previous, stroke))
        {
            _lastStrokeId = stroke.Id;
        }
        else if (!shapes.IsFull)
        {
            limited = true; // a redo during the drag took the room
        }

        if (limited)
        {
            _limitedAt = shapes.Version;
        }
    }

    private PenStroke? LastStroke(ShapeStore shapes)
    {
        if (_lastStrokeId != 0)
        {
            var drawings = shapes.Shapes;
            for (var i = drawings.Count - 1; i >= 0; i--)
            {
                if (drawings[i] is PenStroke pen && pen.Id == _lastStrokeId && pen.Channel == shapes.DrawingChannel)
                {
                    return pen;
                }
            }
        }

        return null;
    }

    internal void ObserveModifier()
    {
        if ((_straightEnd || _shiftClick) && _straightModifier?.Invoke() != true)
        {
            _straightEnd = false;
            _shiftClick = false;
        }
    }

    private void MoveStroke(Vector2 point)
    {
        var straight = _straightModifier?.Invoke() == true;
        if (_shiftClick)
        {
            var gap = _screenPointerInIconUnits == null ? _gapSquared : MinPointGap * MinPointGap;
            _shiftClick = straight && Vector2.DistanceSquared(_screenPointerInIconUnits?.Invoke() ?? point, _mouseDown) < gap;
            if (_shiftClick)
            {
                return;
            }
        }

        if (straight && _straightEnd)
        {
            var end = _points.Count - 1;
            if (_points[end] == point)
            {
                return;
            }
            if (Vector2.DistanceSquared(point, _points[end - 1]) < _gapSquared)
            {
                _points.RemoveAt(end);
                _straightEnd = false;
            }
            else
            {
                _points[end] = point;
            }
            InvalidateOverlay();
            return;
        }

        _straightEnd = Append(point) && straight;
    }

    public override void DrawOverlay(IMapCanvas canvas)
    {
        if (_drawing && !Context.Shapes.IsFull)
        {
            canvas.Polyline(_points, Context.Color);
        }
    }

    /// <summary>
    /// At the budget, simplifying what's drawn so far may make room; if not, the stroke ends here. A pass that frees less
    /// than an eighth of the budget is the last, and the stroke ends once that room fills, so a long stroke near the cap
    /// isn't simplified again on every drag.
    /// </summary>
    private bool Append(Vector2 point)
    {
        if (_stopped || Vector2.DistanceSquared(point, _points[_points.Count - 1]) < _gapSquared)
        {
            return false;
        }

        InvalidateOverlay(); // a point is kept, or the stroke is simplified to make room

        if (_points.Count >= _room)
        {
            if (!_squeezed)
            {
                StrokeSimplifier.Simplify(_points, _tolerance);
                _squeezed = _room - _points.Count < _room / 8;
            }

            if (_points.Count >= _room)
            {
                _stopped = true;
                return false;
            }
        }

        _points.Add(point);
        return true;
    }

    private void Drop()
    {
        _points.Clear();
        _drawing = false;
        _stopped = false;
        _squeezed = false;
        _shiftClick = false;
        _straightEnd = false;
    }
}
