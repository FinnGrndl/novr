using System;
using System.Globalization;
using System.Numerics;
using NoMapOverhaul.MapTools;

namespace NoMapOverhaul.Hud;

/// <summary>The unit family of the game's own readouts, <c>PlayerSettings.unitSystem</c>.</summary>
public enum FormationUnits
{
    Imperial,
    Metric,
}

/// <summary>
/// A friendly aircraft relative to the player's. Range is the straight line through the air. Closure is how fast that
/// range shrinks, positive while closing, with the same sign as the cockpit MFD's REL speed. Relative altitude is the
/// friendly's height above the player, negative while it's lower.
/// </summary>
public readonly struct FormationState
{
    public FormationState(float rangeMeters, float closureMetersPerSecond, float relativeAltitudeMeters)
    {
        RangeMeters = rangeMeters;
        ClosureMetersPerSecond = closureMetersPerSecond;
        RelativeAltitudeMeters = relativeAltitudeMeters;
    }

    public float RangeMeters { get; }
    public float ClosureMetersPerSecond { get; }
    public float RelativeAltitudeMeters { get; }
}

/// <summary>
/// The readout either side of a hovered friendly's triangle: "RNG 1.2nm" over "ALT +300ft" left of it, and "Vc +45kt"
/// over "ETA 1:36" right of it, in the game's unit family. Imperial gives feet under a nautical mile, metric metres under a kilometre, both to the nearest
/// 10; then tenths under 10 and whole numbers from there up. Closure is whole knots or km/h. Relative altitude is feet
/// to the nearest 10, or whole metres. Signed values show + or -, and 0 unsigned. Text is culture-invariant.
/// </summary>
public static class FormationReadout
{
    public const float MetersPerSecondPerKnot = NavFormat.MetersPerNauticalMile / 3600f;

    /// <summary>
    /// The ETA policy. ETA is range over closure, as if both aircraft held their velocities: it ignores turns,
    /// acceleration and where the paths actually meet, so it is a rough countdown to joining up, not an intercept
    /// solution. Below 5 kt of closure, opening included, it shows a dash, because the time there swings by minutes for a
    /// knot of change and would read as precise when it isn't. From an hour up it shows a dash too, since nothing about
    /// the geometry holds that long.
    /// </summary>
    public const float EtaMinClosureKnots = 5f;

    /// <summary>The first whole second of ETA shown as a dash; see <see cref="EtaMinClosureKnots"/>.</summary>
    public const int EtaMaxSeconds = 3600;

    public const string NoEta = "-";

    /// <summary>The friendly's state from its offset from the player (its position minus the player's) and both velocities, in metres and metres per second with Y up.</summary>
    public static FormationState Measure(Vector3 offset, Vector3 ownVelocity, Vector3 otherVelocity)
    {
        var range = offset.Length();
        var closure = range > 0f ? Vector3.Dot(ownVelocity - otherVelocity, offset) / range : 0f;
        return new FormationState(range, closure, offset.Y);
    }

    /// <summary>Whole seconds of range over closure, rounded down, or null where <see cref="EtaMinClosureKnots"/> says to show a dash.</summary>
    public static int? EtaSeconds(float rangeMeters, float closureMetersPerSecond)
    {
        if (!(closureMetersPerSecond >= EtaMinClosureKnots * MetersPerSecondPerKnot))
        {
            return null;
        }

        var seconds = Math.Floor((double)Math.Max(rangeMeters, 0f) / closureMetersPerSecond);
        return seconds < EtaMaxSeconds ? (int)seconds : null;
    }

    /// <summary>Where the friendly is: range over relative altitude, the left side.</summary>
    public static string PositionLines(FormationState state, FormationUnits units) =>
        "RNG " + Range(state.RangeMeters, units) + "\n" + "ALT " + RelativeAltitude(state.RelativeAltitudeMeters, units);

    /// <summary>How fast the gap closes: closure over ETA, the right side.</summary>
    public static string RateLines(FormationState state, FormationUnits units) =>
        "Vc " + Closure(state.ClosureMetersPerSecond, units) + "\n" + EtaLine(state);

    /// <summary>The ETA line, also shown alone beside a target.</summary>
    public static string EtaLine(FormationState state) => "ETA " + Eta(EtaSeconds(state.RangeMeters, state.ClosureMetersPerSecond));

    public static string Range(float meters, FormationUnits units)
    {
        meters = float.IsNaN(meters) || meters < 0f ? 0f : meters;
        if (units == FormationUnits.Metric)
        {
            var metres = Round(meters / 10.0) * 10;
            return metres < 1000 ? Text(metres, "m") : Tenths(meters / 1000.0, "km");
        }

        return meters < NavFormat.MetersPerNauticalMile
            ? Text(Round(meters / NavFormat.MetersPerFoot / 10.0) * 10, "ft")
            : Tenths(meters / (double)NavFormat.MetersPerNauticalMile, "nm");
    }

    public static string Closure(float metersPerSecond, FormationUnits units) => units == FormationUnits.Metric
        ? Signed(Round(metersPerSecond * 3.6), "km/h")
        : Signed(Round(metersPerSecond / (double)MetersPerSecondPerKnot), "kt");

    public static string RelativeAltitude(float meters, FormationUnits units) => units == FormationUnits.Metric
        ? Signed(Round(meters), "m")
        : Signed(Round(meters / NavFormat.MetersPerFoot / 10.0) * 10, "ft");

    public static string Eta(int? seconds) =>
        seconds is { } s ? (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture) : NoEta;

    private static long Round(double value) => double.IsNaN(value) ? 0 : (long)Math.Round(value, MidpointRounding.AwayFromZero);

    private static string Tenths(double value, string suffix)
    {
        var tenths = Round(value * 10);
        return tenths < 100
            ? (tenths / 10).ToString(CultureInfo.InvariantCulture) + "." + (tenths % 10).ToString(CultureInfo.InvariantCulture) + suffix
            : Text(Round(value), suffix);
    }

    private static string Signed(long value, string suffix) => (value > 0 ? "+" : "") + Text(value, suffix);

    private static string Text(long value, string suffix) => value.ToString(CultureInfo.InvariantCulture) + suffix;
}
