using System.Collections.Generic;
using System.Numerics;

namespace NoMapOverhaul.Runways;

/// <summary>
/// One runway flattened onto the ground plane: X is east, Y is north, in meters.
/// Landing at <see cref="Start"/> means flying toward <see cref="End"/>, which is the game's "not reversed" usage.
/// A runway that isn't <see cref="Reversable"/> is landed on from its Start only, as every stock carrier deck is.
/// </summary>
public readonly struct RunwayLine
{
    public RunwayLine(Vector2 start, Vector2 end, bool reversable = true)
    {
        Start = start;
        End = end;
        Reversable = reversable;
    }

    public Vector2 Start { get; }
    public Vector2 End { get; }
    public bool Reversable { get; }

    /// <summary>Distance from a point to the runway strip itself, not its extended centerline.</summary>
    public float DistanceTo(Vector2 point)
    {
        var length = Vector2.Distance(Start, End);
        var axis = (End - Start) / length;
        var along = System.Math.Clamp(Vector2.Dot(point - Start, axis), 0f, length);
        return Vector2.Distance(point, Start + axis * along);
    }
}

/// <summary>The approach to show: which runway in the list, and whether it's off its End (reversed) rather than its Start.</summary>
public readonly struct ApproachChoice : System.IEquatable<ApproachChoice>
{
    public ApproachChoice(int runwayIndex, bool reverse)
    {
        RunwayIndex = runwayIndex;
        Reverse = reverse;
    }

    public int RunwayIndex { get; }
    public bool Reverse { get; }

    public bool Equals(ApproachChoice other) => RunwayIndex == other.RunwayIndex && Reverse == other.Reverse;

    public override bool Equals(object? obj) => obj is ApproachChoice other && Equals(other);

    public override int GetHashCode() => RunwayIndex * 2 + (Reverse ? 1 : 0);
}

/// <summary>
/// Picks the approach line's runway end. A runway end the player targeted with the Runway tool wins, at any range and
/// whether or not the pilot is flying. Otherwise it's the nearest runway within range and the end of it closer to the pilot.
/// Heading plays no part: the line is there to judge the turn onto final, so it has to show while the pilot is still
/// side-on to the runway. Earlier versions guessed the landing end from heading and the traffic-pattern leg, and got
/// it wrong while manoeuvring near the field. Between two equally near runways or ends this can switch as the pilot
/// moves. A one-way runway always gives its Start, the only end the game lands you from.
/// </summary>
public static class ApproachSelector
{
    /// <param name="position">The pilot, or null when no aircraft is flying, which leaves only a targeted end.</param>
    /// <param name="targeted">The end the player targeted, as an index into <paramref name="runways"/>, or null.</param>
    public static ApproachChoice? Select(IReadOnlyList<RunwayLine> runways, Vector2? position, float rangeMeters, ApproachChoice? targeted = null)
    {
        if (targeted is not null || position is not { } pilot)
        {
            return targeted;
        }

        var best = -1;
        var nearest = float.MaxValue;
        for (var i = 0; i < runways.Count; i++)
        {
            var distance = runways[i].DistanceTo(pilot);
            if (distance <= rangeMeters && distance < nearest)
            {
                best = i;
                nearest = distance;
            }
        }

        if (best < 0)
        {
            return null;
        }

        var runway = runways[best];
        return new ApproachChoice(best, runway.Reversable && Vector2.Distance(pilot, runway.End) < Vector2.Distance(pilot, runway.Start));
    }
}
