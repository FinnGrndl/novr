using System;
using NoMapOverhaul.MapTools;

namespace NoMapOverhaul.Wind;

/// <summary>
/// The full map's wind readout from the game's mean wind: the bearing the wind blows from and its speed, as pilots read
/// it ("270° 12kt"), and the bearing it blows toward, where the compass arrow points, like a windsock. Bearings are degrees
/// true, clockwise from map north. Under 1 kt it reads "CALM" and has no bearing, since a near-zero wind's heading is noise.
/// </summary>
public readonly struct WindReadout
{
    /// <summary>1 kt: slower than this reads CALM.</summary>
    public const float CalmMetersPerSecond = NavFormat.MetersPerNauticalMile / 3600f;

    public const string CalmText = "CALM";

    private WindReadout(float speedMetersPerSecond, float downwindDegrees)
    {
        SpeedMetersPerSecond = speedMetersPerSecond;
        DownwindDegrees = downwindDegrees;
    }

    public float SpeedMetersPerSecond { get; }

    /// <summary>The bearing the wind blows toward, in [0, 360).</summary>
    public float DownwindDegrees { get; }

    /// <summary>The bearing the wind blows from, in [0, 360).</summary>
    public float FromDegrees => (DownwindDegrees + 180f) % 360f;

    public bool Calm => SpeedMetersPerSecond < CalmMetersPerSecond;

    /// <summary>The wind from its velocity over the ground, east and north components in m/s.</summary>
    public static WindReadout From(float eastMetersPerSecond, float northMetersPerSecond)
    {
        var speed = MathF.Sqrt(eastMetersPerSecond * eastMetersPerSecond + northMetersPerSecond * northMetersPerSecond);
        var degrees = MathF.Atan2(eastMetersPerSecond, northMetersPerSecond) * (180f / MathF.PI);
        return new WindReadout(float.IsNaN(speed) ? 0f : speed, degrees < 0f ? degrees + 360f : degrees);
    }

    /// <summary>"270° 12kt", "045° 30km/h", or "CALM".</summary>
    public string Text(DistanceUnit unit) => Calm ? CalmText : NavFormat.Bearing(FromDegrees) + " " + NavFormat.Speed(SpeedMetersPerSecond, unit);
}
