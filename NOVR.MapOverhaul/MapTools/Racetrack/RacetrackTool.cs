using System;
using System.Collections.Generic;
using System.Numerics;
using NoMapOverhaul.MapTools.BearingRange;
using NoMapOverhaul.MapTools.Pen;

namespace NoMapOverhaul.MapTools.Racetrack;

/// <summary>
/// Draws a racetrack holding pattern: click where the inbound leg starts, click the fix it ends at, then click to the
/// side the pattern turns, as far out as it is wide. An arrow previews the leg and then the whole pattern follows the
/// cursor. Clicking the start again cancels. The pattern is stored as a <see cref="PenStroke"/>, so it shares, erases,
/// recolours and counts against MaxPenPoints as a pen line does, and teammates on releases without this tool see it too.
/// </summary>
public sealed class RacetrackTool : MapTool
{
    private const string PickStart = "Click where the inbound leg starts.";
    private const string PickFix = "Click the fix the inbound leg ends at, or its start again to cancel.";
    private const string PickWidth = "Click on the side the pattern turns, as far out as it is wide.";
    private const string LimitStatus = "Pen point limit reached: erase or undo a drawing to add a racetrack.";

    private readonly List<Vector2> _outline = new(RacetrackOutline.PointCount);
    private Vector2? _start;
    private Vector2? _fix;
    private Vector2? _hover;
    private int? _limitedAt;

    public RacetrackTool(IMapToolContext context)
        : base(context)
    {
    }

    public override string Name => "Racetrack";

    public override bool InProgress => _start is not null;

    /// <summary>Empty at the shape cap, so the menu shows its own limit message.</summary>
    public override string Status =>
        Warning ? LimitStatus
        : Context.Shapes.IsFull ? string.Empty
        : _start is null ? PickStart
        : _fix is null ? PickFix
        : PickWidth;

    public override bool Warning => _limitedAt == Context.Shapes.Version;

    public override void OnDeactivate() => Forget();

    public override void OnMissionStart()
    {
        Forget();
        _limitedAt = null;
    }

    public override void OnPointerMove(MapPointer pointer)
    {
        if (_start is not null)
        {
            _hover = pointer.Position;
            InvalidateOverlay();
        }
    }

    public override void OnClick(MapPointer pointer)
    {
        var at = pointer.Position;
        _hover = at;
        InvalidateOverlay();
        if (_start is not { } start)
        {
            _start = at;
            return;
        }

        var reach = BearingRangeTool.SamePointReach * Context.MetersPerIconUnit;
        if (_fix is not { } fix)
        {
            if (Vector2.Distance(start, at) <= reach)
            {
                Forget();
            }
            else
            {
                _fix = at;
            }

            return;
        }

        var width = RacetrackOutline.Width(start, fix, at);
        if (Math.Abs(width) <= reach)
        {
            return;
        }

        Forget();
        RacetrackOutline.Build(_outline, start, fix, width);
        var shapes = Context.Shapes;
        if (!shapes.Add(new PenStroke(_outline.ToArray(), Context.Color)) && !shapes.IsFull)
        {
            _limitedAt = shapes.Version;
        }
    }

    public override void DrawOverlay(IMapCanvas canvas)
    {
        if (_start is not { } start || _hover is not { } hover)
        {
            return;
        }

        if (_fix is not { } fix)
        {
            canvas.Arrow(start, hover, Context.Color);
            return;
        }

        var width = RacetrackOutline.Width(start, fix, hover);
        if (Math.Abs(width) <= BearingRangeTool.SamePointReach * Context.MetersPerIconUnit)
        {
            canvas.Arrow(start, fix, Context.Color);
            return;
        }

        RacetrackOutline.Build(_outline, start, fix, width);
        canvas.Polyline(_outline, Context.Color);
    }

    private void Forget()
    {
        _start = null;
        _fix = null;
        _hover = null;
    }
}
