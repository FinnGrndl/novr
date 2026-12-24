using System;
using System.Numerics;

namespace NoMapOverhaul.Runways;

/// <summary>
/// The turns an aircraft flies through the corners of a route, so the pattern and the way in read as flown paths
/// rather than a box. The radius policy is one jet turn: <see cref="PatternKnots"/>, the pattern speed, at
/// <see cref="BankDegrees"/> of bank, which is <c>v² / (g tan bank)</c>, about 874 m or 0.47 nm. An aircraft that can
/// hover flies a carrier's circuit slower, at <see cref="ApproachPattern.VtolKnots"/>, so its turns are tighter. A turn is that
/// radius unless its legs are too short for it: a leg shared by two turns gives each half its length, and the first
/// and last legs give their one turn all of theirs. A shorter turn is tighter, down to a sharp corner on a leg of no
/// length. Points are in meters, X east and Y north, so a positive turn is to the left.
/// </summary>
public static class TurnPath
{
    /// <summary>The speed flown round the pattern.</summary>
    public const float PatternKnots = 180f;

    /// <summary>The bank held through the pattern's turns.</summary>
    public const float BankDegrees = 45f;

    /// <summary>The turn radius at <see cref="PatternKnots"/> and <see cref="BankDegrees"/>.</summary>
    public static readonly float RadiusMeters = Radius(PatternKnots);

    /// <summary>The turn radius at <paramref name="knots"/> and <see cref="BankDegrees"/>.</summary>
    public static float Radius(float knots) => Square(knots * 1852f / 3600f) / (9.80665f * MathF.Tan(BankDegrees * MathF.PI / 180f));

    /// <summary>The most a chord of a drawn turn turns through, so a quarter turn is 12 chords.</summary>
    public const float ChordDegrees = 7.5f;

    /// <summary>
    /// How far before and after each corner its turn starts and ends, for the turns at <paramref name="radius"/> through
    /// <paramref name="points"/>: <paramref name="cuts"/>[i] for <paramref name="points"/>[i], and 0 at both ends.
    /// </summary>
    public static void Cuts(Vector2[] points, int count, float radius, float[] cuts)
    {
        for (var i = 0; i < count; i++)
        {
            cuts[i] = 0f;
            if (i == 0 || i == count - 1)
            {
                continue;
            }

            var before = Vector2.Distance(points[i - 1], points[i]);
            var after = Vector2.Distance(points[i], points[i + 1]);
            if (before < 1e-3f || after < 1e-3f)
            {
                continue;
            }

            var turn = TurnAngle(points[i] - points[i - 1], points[i + 1] - points[i]);
            var wanted = radius * MathF.Tan(MathF.Abs(turn) * 0.5f);
            cuts[i] = MathF.Min(wanted, MathF.Min(i == 1 ? before : before * 0.5f, i == count - 2 ? after : after * 0.5f));
        }
    }

    /// <summary>
    /// The turn through <paramref name="corner"/> that starts <paramref name="cut"/> before it and ends as far after,
    /// as chord ends from the start to the end, both included. Returns how many it wrote; with no turn, the corner alone.
    /// </summary>
    public static int Arc(Vector2 before, Vector2 corner, Vector2 after, float cut, Vector2[] arc, int at = 0)
    {
        var inward = Normalize(corner - before);
        var outward = Normalize(after - corner);
        var turn = TurnAngle(inward, outward);
        if (cut <= 0f || MathF.Abs(turn) < 1e-4f)
        {
            arc[at] = corner;
            return 1;
        }

        var start = corner - inward * cut;
        var radius = cut / MathF.Tan(MathF.Abs(turn) * 0.5f);
        var left = turn > 0f ? new Vector2(-inward.Y, inward.X) : new Vector2(inward.Y, -inward.X);
        return Around(start + left * radius, start, turn, arc, at);
    }

    /// <summary>
    /// Chord ends round <paramref name="center"/> from <paramref name="start"/>, turning through
    /// <paramref name="sweep"/> radians, positive to the left, both ends included. Returns how many it wrote.
    /// </summary>
    public static int Around(Vector2 center, Vector2 start, float sweep, Vector2[] points, int at = 0)
    {
        var chords = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(sweep) * 180f / MathF.PI / ChordDegrees - 1e-3f));
        var from = start - center;
        for (var i = 0; i <= chords; i++)
        {
            var angle = sweep * i / chords;
            var (sin, cos) = (MathF.Sin(angle), MathF.Cos(angle));
            points[at + i] = center + new Vector2(from.X * cos - from.Y * sin, from.X * sin + from.Y * cos);
        }

        return chords + 1;
    }

    /// <summary>The most chord ends <see cref="Around"/> writes for a sweep of up to <paramref name="degrees"/>.</summary>
    public static int MaxPoints(float degrees) => (int)MathF.Ceiling(degrees / ChordDegrees) + 1;

    /// <summary>
    /// The route through <paramref name="points"/> with its corners turned: chord ends from the first point to the
    /// last, written into <paramref name="path"/>. Returns how many it wrote.
    /// </summary>
    public static int Round(Vector2[] points, int count, float radius, float[] cuts, Vector2[] path)
    {
        Cuts(points, count, radius, cuts);
        var written = 0;
        path[written++] = points[0];
        for (var i = 1; i < count - 1; i++)
        {
            written += Arc(points[i - 1], points[i], points[i + 1], cuts[i], path, written);
        }

        path[written++] = points[count - 1];
        return written;
    }

    /// <summary>The signed angle from <paramref name="from"/> to <paramref name="to"/>, in radians, positive to the left.</summary>
    public static float TurnAngle(Vector2 from, Vector2 to) =>
        MathF.Atan2(from.X * to.Y - from.Y * to.X, Vector2.Dot(from, to));

    private static Vector2 Normalize(Vector2 v) => v.LengthSquared() > 1e-12f ? Vector2.Normalize(v) : Vector2.Zero;

    private static float Square(float v) => v * v;
}
