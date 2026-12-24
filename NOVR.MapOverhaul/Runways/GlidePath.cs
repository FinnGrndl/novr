using System;
using System.Globalization;
using NoMapOverhaul.MapTools;
using FlatVector = System.Numerics.Vector2;

namespace NoMapOverhaul.Runways;

/// <summary>
/// The scale beside a tracked pilot's data block in ATC mode, read like an ILS glide slope needle: the caret is
/// <see cref="Caret"/> of the way from the centre to the top (high) or bottom (low), and <see cref="Text"/> is the
/// signed deviation beside it, such as "+120ft".
/// </summary>
public readonly struct GlideScale : IEquatable<GlideScale>
{
    public GlideScale(float caret, string text)
    {
        Caret = caret;
        Text = text;
    }

    /// <summary>From -1, the bottom of the scale, to 1, the top. 0 is on the glide path.</summary>
    public float Caret { get; }

    public string Text { get; }

    public bool Equals(GlideScale other) => Caret == other.Caret && Text == other.Text;

    public override bool Equals(object? obj) => obj is GlideScale other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Caret, Text);
}

/// <summary>
/// The scale compares the aircraft's height above the runway with the target height above it, so the ground under the
/// aircraft doesn't move the reading. Final follows the game's 6 percent slope back from touchdown. Positive is high.
/// <para>
/// On the circuit (<see cref="PatternDeviation"/>) the same path is unfolded back along the
/// legs, so the height to fly is <see cref="Slope"/> times the distance still to fly to the touchdown point, capped at
/// <see cref="PatternMeters"/>. Downwind is flown level at that height, the descent starts where the unfolded path
/// drops below it, and at the final turn the target is the glide path's own height there, so the reading carries on
/// unbroken onto final. A long final whose path is above the cap at the final turn raises the cap to that height,
/// so the pilot never has to climb to join it.
/// </para>
/// </summary>
public static class GlidePath
{
    /// <summary>
    /// Final reaches 10 nm out from the touchdown point, as far as ATC tracks aircraft round an airbase
    /// (<see cref="AtcView.TrackRadius"/>). The path is about 3,600 ft up there.
    /// </summary>
    public const float FinalMeters = AtcView.TrackRadius;

    /// <summary>How far off the extended centre line, seen from the touchdown point, still counts as final: about a localizer's width.</summary>
    public const float FinalDegrees = 10f;

    /// <summary>Close in, final is at least this wide either side of the centre line, so a pilot a little off it over the threshold stays on.</summary>
    public const float MinHalfWidthMeters = 150f;

    /// <summary>The pilot's heading is within this of the landing direction, so crossing the final or flying away from the runway doesn't count.</summary>
    public const float HeadingDegrees = 30f;

    /// <summary>
    /// Minimum radar altitude for guidance. On the path 300 m out the pilot is 18 m up. Height above the runway can't tell:
    /// a taxiway can sit above the runway, and an airborne pilot can be below it over a valley.
    /// </summary>
    public const float MinHeightMeters = 10f;

    /// <summary>The game's glide path rises this many meters per meter back from the touchdown point.</summary>
    public const float Slope = 0.06f;

    /// <summary>The circuit's height above the runway, 1,500 ft, flown level on downwind.</summary>
    public const float PatternMeters = 1500f * NavFormat.MetersPerFoot;

    /// <summary>
    /// Downwind gives way to base halfway through the base turn, and base gives way to final at <see cref="HeadingDegrees"/>
    /// off the landing direction, so the reading carries on through both turns.
    /// </summary>
    public const float DownwindDegrees = 45f;

    /// <summary>A pilot is on a leg within half a downwind offset of it, the margin the way into the pattern allows (<see cref="ApproachGuidance"/>).</summary>
    private const float LegMarginShare = 0.5f;

    /// <summary>A deviation this large puts the caret at the end of the scale, about 330 ft: the label still reads the full number.</summary>
    public const float FullScaleMeters = 100f;

    /// <summary>
    /// The pilot is on final: airborne, ahead of the touchdown point and within <see cref="FinalMeters"/> of it, inside
    /// the final's wedge round the extended centre line, and heading the landing way.
    /// </summary>
    /// <param name="aircraft">Global meters: X east, Y north.</param>
    /// <param name="heading">Degrees true.</param>
    /// <param name="radarAltitude">Meters above the ground below.</param>
    /// <param name="touchdown">The game's touchdown point, global meters.</param>
    /// <param name="landing">The landing direction, any length.</param>
    public static bool OnFinal(FlatVector aircraft, float heading, float radarAltitude, FlatVector touchdown, FlatVector landing)
    {
        if (radarAltitude < MinHeightMeters || landing.LengthSquared() <= 0f)
        {
            return false;
        }

        landing = FlatVector.Normalize(landing);
        var relative = aircraft - touchdown;
        var outward = -FlatVector.Dot(relative, landing);
        if (outward <= 0f || outward > FinalMeters)
        {
            return false;
        }

        var lateral = MathF.Abs(relative.X * landing.Y - relative.Y * landing.X);
        if (lateral > MathF.Max(MinHalfWidthMeters, outward * MathF.Tan(FinalDegrees * MathF.PI / 180f)))
        {
            return false;
        }

        var radians = heading * MathF.PI / 180f;
        var facing = new FlatVector(MathF.Sin(radians), MathF.Cos(radians));
        return FlatVector.Dot(facing, landing) >= MathF.Cos(HeadingDegrees * MathF.PI / 180f);
    }

    public static float? Deviation(FlatVector aircraft, float heading, float radarAltitude, float height, FlatVector touchdown,
        FlatVector landing, FlatVector[]? circuit)
    {
        if (OnFinal(aircraft, heading, radarAltitude, touchdown, landing))
        {
            return height - Slope * FlatVector.Distance(aircraft, touchdown);
        }

        return circuit == null ? null : PatternDeviation(aircraft, heading, radarAltitude, height, touchdown, circuit);
    }

    /// <summary>
    /// The height above the runway with <paramref name="pathMeters"/> of the pattern still to fly to touchdown,
    /// final included, on a circuit whose final turn is <paramref name="finalMeters"/> from it.
    /// </summary>
    public static float PatternHeight(float pathMeters, float finalMeters) =>
        MathF.Min(MathF.Max(PatternMeters, Slope * finalMeters), Slope * pathMeters);

    /// <summary>
    /// The pilot's height off the circuit (<see cref="PatternHeight"/>), positive high;
    /// null off the circuit. A pilot is on a leg within half its downwind offset of it, its
    /// ends included, heading within <see cref="DownwindDegrees"/> of downwind's direction, or on base within 90 degrees
    /// less <see cref="HeadingDegrees"/> of base's. The distance still to fly runs along the legs from the pilot's place
    /// on the leg, through the corners, to the touchdown point. Ask after <see cref="OnFinal"/>, which comes first.
    /// </summary>
    /// <param name="radarAltitude">Meters above the ground below.</param>
    /// <param name="height">Meters above the runway.</param>
    /// <param name="corners">The circuit's corners from <see cref="ApproachPattern.Corners"/>.</param>
    public static float? PatternDeviation(FlatVector aircraft, float heading, float radarAltitude, float height, FlatVector touchdown,
        FlatVector[] corners)
    {
        if (radarAltitude < MinHeightMeters)
        {
            return null;
        }

        var radians = heading * MathF.PI / 180f;
        var facing = new FlatVector(MathF.Sin(radians), MathF.Cos(radians));
        var finalTurn = corners[4];
        var baseTurn = corners[3];
        var final = FlatVector.Distance(finalTurn, touchdown);
        var baseLength = FlatVector.Distance(baseTurn, finalTurn);
        var margin = baseLength * LegMarginShare;
        var turnRadius = MathF.Min(TurnPath.RadiusMeters, margin);
        var turningBase = FlatVector.DistanceSquared(aircraft, baseTurn) <= turnRadius * turnRadius;
        var downwind = Remaining(aircraft, facing, corners[2], baseTurn, margin, turningBase ? 90f - HeadingDegrees : DownwindDegrees);
        if (downwind is { } along && !turningBase)
        {
            return height - PatternHeight(along + baseLength + final, final);
        }

        if (Remaining(aircraft, facing, baseTurn, finalTurn, margin, 90f - HeadingDegrees) is { } across)
        {
            var path = across + final;
            var outbound = FlatVector.Dot(facing, FlatVector.Normalize(baseTurn - corners[2]));
            if (downwind is { } before)
            {
                var weight = TurnWeight(outbound);
                path += weight * (before + baseLength - across);
            }
            else if (outbound < 0f && across <= turnRadius)
            {
                path += TurnWeight(-outbound) * (FlatVector.Distance(aircraft, touchdown) - path);
            }

            return height - PatternHeight(path, final);
        }

        if (downwind is { } remaining)
        {
            return height - PatternHeight(remaining + baseLength + final, final);
        }

        var fromDownwind = FlatVector.Distance(corners[2], baseTurn) + baseLength + final;
        if (Remaining(aircraft, facing, corners[1], corners[2], margin, DownwindDegrees) is { } crosswind)
        {
            return height - PatternHeight(crosswind + fromDownwind, final);
        }

        var upwindMargin = MathF.Min(margin, FlatVector.Distance(corners[0], corners[5]) * 0.75f);
        return Remaining(aircraft, facing, corners[0], corners[1], upwindMargin, DownwindDegrees) is { } upwind
            ? height - PatternHeight(upwind + FlatVector.Distance(corners[1], corners[2]) + fromDownwind, final)
            : null;
    }

    private static float TurnWeight(float alignment)
    {
        var angle = HeadingDegrees * MathF.PI / 180f;
        return Math.Clamp((alignment - MathF.Sin(angle)) / (MathF.Cos(angle) - MathF.Sin(angle)), 0f, 1f);
    }

    /// <summary>How much of the leg from <paramref name="from"/> to <paramref name="to"/> is still to fly, or null when the pilot isn't on it.</summary>
    private static float? Remaining(FlatVector aircraft, FlatVector facing, FlatVector from, FlatVector to, float margin, float degrees)
    {
        var length = FlatVector.Distance(from, to);
        if (length <= 0f)
        {
            return null;
        }

        var along = (to - from) / length;
        var relative = aircraft - from;
        var distance = FlatVector.Dot(relative, along);
        if (distance < -margin || distance > length + margin || MathF.Abs(relative.X * along.Y - relative.Y * along.X) > margin ||
            FlatVector.Dot(facing, along) < MathF.Cos(degrees * MathF.PI / 180f))
        {
            return null;
        }

        return length - Math.Clamp(distance, 0f, length);
    }

    public static string PilotLabel(float height, float deviation, DistanceUnit unit) =>
        "PATH " + Label(height - deviation, unit).TrimStart('+') + " above RWY\n" + Label(deviation, unit);

    /// <summary>The scale for a deviation in meters, positive high: the label to 10 ft, or to 5 m in metric units.</summary>
    public static GlideScale Scale(float deviation, DistanceUnit unit) =>
        new(Math.Clamp(deviation / FullScaleMeters, -1f, 1f), Label(deviation, unit));

    /// <summary>"+120ft", "-80ft", "+35m", or "0ft" on the path.</summary>
    public static string Label(float deviation, DistanceUnit unit)
    {
        var metric = unit == DistanceUnit.Kilometres;
        var step = metric ? 5.0 : 10.0;
        var value = (long)(Math.Round((metric ? deviation : deviation / NavFormat.MetersPerFoot) / step, MidpointRounding.AwayFromZero) * step);
        return (value > 0 ? "+" : string.Empty) + value.ToString(CultureInfo.InvariantCulture) + (metric ? "m" : "ft");
    }
}
