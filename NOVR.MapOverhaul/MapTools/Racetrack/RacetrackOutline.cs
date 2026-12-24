using System.Collections.Generic;
using System.Numerics;

namespace NoMapOverhaul.MapTools.Racetrack;

/// <summary>
/// A racetrack holding pattern as the points of one pen line. The inbound leg runs from its start to the fix, the
/// pattern lies to one side of it at a set width, and each end turns in a half circle as wide as the pattern. An
/// arrowhead halfway along the inbound leg points the way it is flown. Positions are map meters, X east and Y north.
/// </summary>
public static class RacetrackOutline
{
    /// <summary>Straight segments in each half-circle turn.</summary>
    public const int TurnSegments = 24;

    /// <summary>The arrowhead's length as a share of the shorter of the inbound leg and the width.</summary>
    public const float ArrowSize = 0.2f;

    /// <summary>
    /// The tip, both turns, the tip again to close the inbound leg, then each arm out and back. The arms retrace the
    /// tip so the whole pattern stays one line.
    /// </summary>
    public const int PointCount = 2 * (TurnSegments + 1) + 5;

    /// <summary>
    /// How far <paramref name="point"/> lies from the line through the inbound leg: positive to the right of the way it
    /// is flown, negative to the left. The inbound start and the fix must differ.
    /// </summary>
    public static float Width(Vector2 inboundStart, Vector2 fix, Vector2 point)
    {
        var along = Vector2.Normalize(fix - inboundStart);
        return Vector2.Dot(point - inboundStart, new Vector2(along.Y, -along.X));
    }

    /// <summary>
    /// Replaces <paramref name="points"/> with the pattern's line, <see cref="PointCount"/> points. A positive
    /// <paramref name="width"/> puts the pattern right of the inbound leg (right turns), a negative one left.
    /// </summary>
    public static void Build(List<Vector2> points, Vector2 inboundStart, Vector2 fix, float width)
    {
        points.Clear();
        var along = Vector2.Normalize(fix - inboundStart);
        var right = new Vector2(along.Y, -along.X);
        var across = right * width;
        var radius = System.Math.Abs(width) * 0.5f;
        var tip = (inboundStart + fix) * 0.5f;
        points.Add(tip);
        AddTurn(points, fix + across * 0.5f, -across * 0.5f, along * radius);
        AddTurn(points, inboundStart + across * 0.5f, across * 0.5f, -along * radius);
        points.Add(tip);
        var arrow = ArrowSize * System.Math.Min(Vector2.Distance(inboundStart, fix), System.Math.Abs(width));
        var back = tip - along * arrow;
        points.Add(back + right * (arrow * 0.6f));
        points.Add(tip);
        points.Add(back - right * (arrow * 0.6f));
    }

    /// <summary>A half circle from <paramref name="center"/> + <paramref name="from"/> through <paramref name="center"/> + <paramref name="outward"/> to the opposite side.</summary>
    private static void AddTurn(List<Vector2> points, Vector2 center, Vector2 from, Vector2 outward)
    {
        for (var i = 0; i <= TurnSegments; i++)
        {
            var angle = System.Math.PI * i / TurnSegments;
            points.Add(center + from * (float)System.Math.Cos(angle) + outward * (float)System.Math.Sin(angle));
        }
    }
}
