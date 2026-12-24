using System;
using System.Numerics;
using NoMapOverhaul.MapTools.BearingRange;

namespace NoMapOverhaul.MapTools.Circle;

/// <summary>Draws from the centre to the edge, or places a unit's weapon range ring in one click.</summary>
public sealed class CircleTool : MapTool
{
    public const float ClickReach = 6f;

    private readonly Func<uint, CircleRanges>? _readRanges;
    private readonly Func<bool>? _rangesEnabled;
    private readonly Func<bool>? _freeRadius;
    private readonly DoubleTap _keyTap = new();
    private readonly MeasureLabel _previewLabel = new();
    private MapPoint? _center;
    private CircleRanges _ranges;
    private Vector2 _edge;
    private Vector2 _pressAt;
    private bool _pressPlacedCenter;
    private bool _threat;
    private bool _noWeaponRange;
    private bool _wasFree;
    private bool _usedRanges;

    public CircleTool(IMapToolContext context, Func<uint, CircleRanges>? readRanges = null,
        Func<bool>? rangesEnabled = null, Func<bool>? freeRadius = null)
        : base(context)
    {
        _readRanges = readRanges;
        _rangesEnabled = rangesEnabled;
        _freeRadius = freeRadius;
    }

    public override string Name => "Circle";

    public override bool CapturesDrag => !_threat;

    public override bool SnapsToUnits => true;

    public override bool InProgress => _center is not null || _threat;

    internal uint CenterUnitId => _center?.UnitId ?? 0;

    public override string Status =>
        Context.Shapes.IsFull ? string.Empty
        : _threat && _noWeaponRange ? "No visible weapon range. Click another unit."
        : _threat ? "Threat circle: click a unit with a weapon ring."
        : _center is null ? "Drag from the centre, or click centre then edge."
        : RangesEnabled ? "Click the edge. Hold Alt for a free radius."
        : "Click the edge.";

    public override bool Warning => _noWeaponRange;

    private bool RangesEnabled => _readRanges != null && _rangesEnabled?.Invoke() != false;

    public override void OnDeactivate()
    {
        _keyTap.Reset();
        Forget();
    }

    public override void OnMissionStart() => OnDeactivate();

    internal bool OnKeyPress(float time)
    {
        if (_threat)
        {
            Forget();
            return true;
        }

        if (!RangesEnabled || !_keyTap.Press(time))
        {
            return false;
        }

        Forget();
        _threat = true;
        return true;
    }

    internal void ObserveModifiers()
    {
        var useRanges = RangesEnabled;
        var free = _freeRadius?.Invoke() == true;
        if (!useRanges && _threat)
        {
            Forget();
        }

        if (_center is { } center && (free != _wasFree || useRanges != _usedRanges))
        {
            if (useRanges && !_usedRanges)
            {
                _ranges = ReadRanges(center);
            }

            InvalidateOverlay();
        }

        _wasFree = free;
        _usedRanges = useRanges;
    }

    public override void OnClick(MapPointer pointer)
    {
        if (!_threat || pointer.Unit is not { } unit)
        {
            return;
        }

        var ranges = ReadRanges(unit);
        if (ranges.Weapon is > 0f and var radius)
        {
            Add(unit, radius);
        }
        else
        {
            _noWeaponRange = true;
        }
    }

    public override void OnPointerMove(MapPointer pointer)
    {
        if (_center is not null)
        {
            SetEdge(pointer.Position);
        }
    }

    public override void OnPointerDown(MapPointer pointer)
    {
        SetEdge(pointer.Position);
        _pressAt = pointer.Position;
        _pressPlacedCenter = _center is null;
        if (_center is null)
        {
            _center = pointer.Point;
            _ranges = ReadRanges(pointer.Point);
        }
    }

    public override void OnPointerDrag(MapPointer pointer) => SetEdge(pointer.Position);

    public override void OnPointerUp(MapPointer pointer)
    {
        SetEdge(pointer.Position);
        if (_center is not { } center)
        {
            return;
        }

        var reach = ClickReach * Context.MetersPerIconUnit;
        if (_pressPlacedCenter && Vector2.Distance(_pressAt, pointer.Position) <= reach)
        {
            return;
        }

        Context.TryResolve(center, out var middle);
        var radius = Vector2.Distance(middle, pointer.Position);
        if (radius <= reach)
        {
            Forget();
            return;
        }

        var snapped = SnappedRadius(radius);
        Add(center, snapped ?? radius);
    }

    public override void DrawOverlay(IMapCanvas canvas)
    {
        if (_center is not { } center)
        {
            return;
        }

        var found = canvas.TryResolve(center, out var middle);
        var offset = _edge - middle;
        var radius = offset.Length();
        if (radius <= ClickReach * canvas.MetersPerIconUnit)
        {
            return;
        }

        var snapped = SnappedRadius(radius);
        var drawnRadius = snapped ?? radius;
        canvas.Line(middle, middle + offset * (drawnRadius / radius), Context.Color);
        var label = _previewLabel.Radius(drawnRadius, canvas.Units, !found, snapped.HasValue ? _ranges.UnitName : null);
        CircleShape.DrawRing(canvas, middle, drawnRadius, center.IsAnchored, Context.Color);
        canvas.Label(LabelAnchor.Cursor(_edge), label, Context.Color);
    }

    public override void OnFrame(IWorldLabels? labels)
    {
        if (labels == null)
        {
            return;
        }

        var shapes = Context.Shapes.Shapes;
        for (var i = shapes.Count - 1; i >= 0; i--)
        {
            if (shapes[i] is CircleShape circle)
            {
                circle.AddWorldRing(Context, labels);
            }
        }
    }

    private CircleRanges ReadRanges(MapPoint point) =>
        point.IsAnchored && RangesEnabled ? _readRanges!(point.UnitId) : default;

    private float? SnappedRadius(float radius) =>
        RangesEnabled ? _ranges.Snap(radius, _freeRadius?.Invoke() == true) : null;

    private void Add(MapPoint center, float radius)
    {
        var elevation = center.IsAnchored ? 0f : Context.GroundElevation(center.Position);
        var circle = new CircleShape(center, radius, elevation, Context.Color);
        Forget();
        Context.Shapes.Add(circle);
    }

    private void SetEdge(Vector2 edge)
    {
        _edge = edge;
        InvalidateOverlay();
    }

    private void Forget()
    {
        _center = null;
        _ranges = default;
        _threat = false;
        _noWeaponRange = false;
        InvalidateOverlay();
    }
}
