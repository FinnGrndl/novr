using System.Numerics;

namespace NoMapOverhaul.Runways;

/// <summary>Which way into the pattern <see cref="ApproachGuidance"/> points the pilot.</summary>
public enum JoinKind
{
    /// <summary>Already in the circuit or on final, where the pattern itself is the guide.</summary>
    None,

    /// <summary>Out in front of the runway: line up on the extended centre line at <see cref="ApproachGuidance.LineUpMeters"/>.</summary>
    StraightIn,

    /// <summary>On the pattern side: a 45 degree entry onto downwind abeam the runway's middle.</summary>
    Downwind45,

    /// <summary>On the other side: cross over the runway's middle and turn onto downwind there.</summary>
    MidfieldCrosswind,

    /// <summary>Away from a carrier: join its orbit (<see cref="CarrierOrbit"/>), flying it the way the circuit turns.</summary>
    Orbit,
}

/// <summary>
/// A way into the pattern: fly to <see cref="Waypoint"/>, then on to <see cref="Join"/>, and turn there onto
/// <see cref="Onward"/>, the heading of the leg joined. A straight-in, an orbit join, and a route whose waypoint is
/// already behind the aircraft have the two the same.
/// </summary>
public readonly struct JoinRoute
{
    public JoinRoute(JoinKind kind, Vector2 waypoint, Vector2 join, Vector2 onward)
    {
        Kind = kind;
        Waypoint = waypoint;
        Join = join;
        Onward = onward;
    }

    public JoinKind Kind { get; }
    public Vector2 Waypoint { get; }
    public Vector2 Join { get; }
    public Vector2 Onward { get; }
}

/// <summary>
/// The way from the aircraft into the targeted end's pattern, chosen from where the aircraft is relative to the runway
/// and never from its heading, since a pilot manoeuvring to join points every which way. Out in front, within
/// <see cref="StraightInDegrees"/> of the extended centre line and past the line-up point, it's a straight-in. Inside
/// the circuit on the pattern side of the centre line, or on final, there's none: the pattern shows the way, except
/// abeam the runway short of downwind, where a pilot crossing from the far side is led straight across onto downwind. Anywhere else on land it's a
/// join onto midfield downwind, by a 45 degree entry from the pattern side or across the runway's middle from the other
/// side; to a carrier it's a join onto the ship's orbit. A waypoint the aircraft is already past, flying the entry within
/// half a downwind offset of its line, is skipped. There's no
/// hysteresis, so on a boundary it can switch as the aircraft moves.
/// </summary>
public static class ApproachGuidance
{
    /// <summary>A straight-in lines up on the centre line at least this far out: 3 nm.</summary>
    public const float LineUpMeters = 3f * 1852f;

    /// <summary>How far off the extended centre line, seen from the threshold, a straight-in is still offered.</summary>
    public const float StraightInDegrees = 30f;

    /// <param name="offset">How far downwind runs off the centre line, which also sizes the entries.</param>
    /// <param name="upwind">How far upwind runs past the far end.</param>
    /// <param name="orbit">A carrier deck's orbit, the way in away from final; null on land.</param>
    /// <param name="stagger">How much further out base is turned for the pilot's slot (<see cref="ApproachPattern.Stagger"/>), which lengthens final.</param>
    public static JoinRoute Choose(Vector2 aircraft, Vector2 threshold, Vector2 farEnd, bool left, float offset, float upwind, CarrierOrbit? orbit = null,
        float stagger = 0f)
    {
        var landing = Vector2.Normalize(farEnd - threshold);
        var side = ApproachPattern.Side(threshold, farEnd, left);
        var relative = aircraft - threshold;
        var outward = -Vector2.Dot(relative, landing);
        var lateral = Vector2.Dot(relative, side);

        // The circuit with half a downwind offset of room on every side but the far one, where it ends at the centre
        // line, and final out to the line-up point. A pilot crossing midfield from the far side keeps the way in all
        // the way to downwind, the upwind leg beside and over the runway included, since position alone can't tell
        // crossing upwind from flying it. Past the centre line it runs straight across to downwind from wherever the
        // aircraft is, so a pilot already turning onto downwind isn't sent back to midfield. A later slot's final is
        // longer, so a straight-in lines up no closer than the slot's base turn, behind the pilots ahead.
        var margin = offset * 0.5f;
        var length = Vector2.Distance(threshold, farEnd);
        if (orbit is null && lateral >= 0f && lateral < offset && outward <= 0f && outward >= -length)
        {
            var abeam = aircraft + side * (offset - lateral);
            return new JoinRoute(JoinKind.MidfieldCrosswind, abeam, abeam, -landing);
        }

        var final = offset + stagger;
        var lineUpOut = System.Math.Max(LineUpMeters, final);
        if ((outward <= final + margin && outward >= -(length + upwind + margin) && lateral >= 0f && lateral <= offset + margin) ||
            (outward > 0f && outward < lineUpOut && System.Math.Abs(lateral) <= margin))
        {
            return default;
        }

        if (outward >= lineUpOut && System.Math.Abs(lateral) <= outward * System.MathF.Tan(StraightInDegrees * System.MathF.PI / 180f))
        {
            var lineUp = threshold - landing * lineUpOut;
            return new JoinRoute(JoinKind.StraightIn, lineUp, lineUp, landing);
        }

        if (orbit is { } ship)
        {
            return ship.Entry(aircraft) is { } entry ? new JoinRoute(JoinKind.Orbit, entry, entry, ship.Heading(entry)) : default;
        }

        var midfield = (threshold + farEnd) * 0.5f;
        var downwind = midfield + side * offset;
        var route = lateral >= 0f
            ? new JoinRoute(JoinKind.Downwind45, downwind + Vector2.Normalize(landing + side) * offset, downwind, -landing)
            : new JoinRoute(JoinKind.MidfieldCrosswind, midfield - side * offset, downwind, -landing);
        var entryLine = Vector2.Normalize(route.Join - route.Waypoint);
        var fromWaypoint = aircraft - route.Waypoint;
        var passed = Vector2.Dot(fromWaypoint, entryLine) > 0f && System.Math.Abs(fromWaypoint.X * entryLine.Y - fromWaypoint.Y * entryLine.X) <= margin;
        return passed ? new JoinRoute(route.Kind, route.Join, route.Join, route.Onward) : route;
    }
}
