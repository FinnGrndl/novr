using System;
using System.Globalization;
using System.Numerics;

namespace NoMapOverhaul.MapTools.Track;

public enum TrackTrend
{
    Level,
    Climbing,
    Descending,
}

/// <summary>What the game knows about a tracked aircraft, read the way its own map tooltip reads it.</summary>
public readonly struct AircraftReading
{
    public AircraftReading(string typeName, string? callsign, string? name, Vector3 position, float speed, float heading)
    {
        TypeName = typeName;
        Callsign = callsign;
        Name = name;
        Position = position;
        Speed = speed;
        Heading = heading;
    }

    /// <summary>The aircraft type's name.</summary>
    public string TypeName { get; }

    /// <summary>The pilot's callsign, such as "Viper 1-1", or null when none is known or the pilot is the AI.</summary>
    public string? Callsign { get; }

    /// <summary>The player's name without the callsign, or null for the AI.</summary>
    public string? Name { get; }

    /// <summary>Global meters: X east, Y up from sea level, Z north.</summary>
    public Vector3 Position { get; }

    /// <summary>Meters per second.</summary>
    public float Speed { get; }

    /// <summary>Degrees true, clockwise from north.</summary>
    public float Heading { get; }
}

/// <summary>A runway end or carrier deck the local player targeted with the Runway tool, for a block's runway line.</summary>
public readonly struct RunwayEnd
{
    public RunwayEnd(string name, Vector2 threshold, bool offNorm = false, float? glideDeviation = null)
    {
        Name = name;
        Threshold = threshold;
        OffNorm = offNorm;
        GlideDeviation = glideDeviation;
    }

    /// <summary>The mod's short name for the end, such as "AGRPL 32", or a carrier's short name alone.</summary>
    public string Name { get; }

    /// <summary>Global meters: X east, Y north.</summary>
    public Vector2 Threshold { get; }

    /// <summary>In ATC mode, the pilot picked an end other than the one in use at its airbase.</summary>
    public bool OffNorm { get; }

    /// <summary>
    /// In ATC mode, meters above the glide path on the circuit or final; null otherwise.
    /// </summary>
    public float? GlideDeviation { get; }
}

/// <summary>
/// A track's data block, laid out like a radar controller's:
/// <code>
/// FA-26 Viper 1-1 Baanish
/// 12.4k ft ^ 420kt 270°
/// MAYDAY
/// Jh122
/// AGRPL 32 12nm
/// </code>
/// The type, callsign and player's name (an AI aircraft shows its type alone), then altitude above sea level with the
/// climb or descent trend, speed and heading, then the pilot's emergency (<see cref="EmergencyRules.BlockLine"/>) if their game sent one, then the map grid square the aircraft is in, named as the game's own map
/// names it, then the <see cref="RunwayLine"/> to the end <see cref="ITrackSource.BlockRunway"/> gives, if any. Units follow the map tools' distance setting. Headings and bearings read 360 for north, never 000. Culture-invariant.
/// </summary>
public static class TrackBlock
{
    /// <summary>Climbing or descending faster than this reads as a trend: about 300 ft a minute.</summary>
    public const float TrendMetersPerSecond = 1.5f;

    /// <summary>The shortest gap between two altitudes the trend is judged over, so one jittery frame can't flip it.</summary>
    public const float MinTrendSeconds = 0.5f;

    /// <summary>Longest callsign or name shown; a longer one is cut short.</summary>
    public const int MaxNameLength = 16;

    /// <summary>The map's HUD font holds ASCII alone, so an arrow glyph such as U+2191 would show as "?".</summary>
    public const string ClimbMark = " ^";

    public const string DescentMark = " v";

    /// <summary>Room in the text's buffer past the names and the reference, for the two lines' numbers, marks and spaces.</summary>
    private const int NumberRoom = 64;

    public static TrackTrend TrendOf(float metersPerSecond) =>
        metersPerSecond > TrendMetersPerSecond ? TrackTrend.Climbing
        : metersPerSecond < -TrendMetersPerSecond ? TrackTrend.Descending
        : TrackTrend.Level;

    /// <summary>
    /// A player's name split into the name and the callsign after its last "|", the form "name | Viper 1-1", each
    /// trimmed. No "|", or nothing on one side of it, leaves the whole name and no callsign.
    /// </summary>
    public static void SplitPlayerName(string playerName, out string name, out string? callsign)
    {
        var bar = playerName.LastIndexOf('|');
        name = playerName.Trim();
        callsign = null;
        if (bar < 0)
        {
            return;
        }

        var before = playerName.Substring(0, bar).Trim();
        var after = playerName.Substring(bar + 1).Trim();
        if (before.Length > 0 && after.Length > 0)
        {
            name = before;
            callsign = after;
        }
    }

    /// <summary>"270°", with north as "360°" the way controllers say it.</summary>
    public static string Heading(float degrees)
    {
        var text = NavFormat.Bearing(degrees);
        return text == "000°" ? "360°" : text;
    }

    /// <summary>"12.4k ft" to the nearest 100 ft at any height, or "3780 m" to the nearest 10 m. Below sea level shows as 0.</summary>
    public static string Altitude(float meters, DistanceUnit unit)
    {
        Span<char> chars = stackalloc char[32];
        return new string(chars.Slice(0, WriteAltitude(chars, meters, unit)));
    }

    /// <summary>
    /// "AGRPL 32 12nm": the targeted end's name, then the range from its threshold to the aircraft. A reader knows the
    /// airbase's runways, so the name and range place the aircraft without a bearing.
    /// </summary>
    public static string RunwayLine(in RunwayEnd end, Vector3 position, DistanceUnit unit)
    {
        var flat = new Vector2(position.X, position.Z);
        return end.Name + " " + NavFormat.Distance(Vector2.Distance(end.Threshold, flat), unit);
    }

    /// <param name="reference">The lines after the second, or null for none.</param>
    /// <param name="besideFormation">
    /// For the 3D view while formation info shows on the aircraft: the type and the altitude with its trend are left out,
    /// since the game's label and formation info show them there, and a first line left empty is dropped.
    /// </param>
    public static string Format(in AircraftReading reading, TrackTrend trend, string? reference, DistanceUnit unit, bool besideFormation = false)
    {
        var chars = Array.Empty<char>();
        var length = Write(ref chars, reading, trend, reference, unit, besideFormation);
        return new string(chars, 0, length);
    }

    /// <summary>
    /// Writes <see cref="Format"/>'s text into <paramref name="chars"/>, growing it to fit, and returns the text's length.
    /// A caller that keeps its buffer, as <see cref="TrackMark"/> does, keeps the text it already has while the block
    /// comes out the same again, and allocates nothing for it.
    /// </summary>
    internal static int Write(ref char[] chars, in AircraftReading reading, TrackTrend trend, string? reference, DistanceUnit unit, bool besideFormation = false)
    {
        var needed = (besideFormation ? 0 : reading.TypeName.Length) + (reading.Callsign?.Length ?? 0) + (reading.Name?.Length ?? 0) +
            (reference?.Length ?? 0) + NumberRoom;
        if (chars.Length < needed)
        {
            chars = new char[needed];
        }

        var full = chars.AsSpan();
        var rest = full;
        if (!besideFormation)
        {
            Add(ref rest, reading.TypeName);
        }

        if (reading.Callsign != null)
        {
            if (rest.Length != full.Length)
            {
                Add(ref rest, ' ');
            }

            AddName(ref rest, reading.Callsign);
        }

        if (reading.Name != null)
        {
            if (rest.Length != full.Length)
            {
                Add(ref rest, ' ');
            }

            AddName(ref rest, reading.Name);
        }

        if (rest.Length != full.Length)
        {
            Add(ref rest, '\n');
        }

        if (!besideFormation)
        {
            rest = rest.Slice(WriteAltitude(rest, reading.Position.Y, unit));
            Add(ref rest, trend == TrackTrend.Climbing ? ClimbMark : trend == TrackTrend.Descending ? DescentMark : string.Empty);
            Add(ref rest, ' ');
        }

        rest = rest.Slice(NavFormat.WriteSpeed(rest, reading.Speed, unit));
        Add(ref rest, ' ');
        Add(ref rest, Heading(reading.Heading));
        if (reference != null)
        {
            Add(ref rest, '\n');
            Add(ref rest, reference);
        }

        return full.Length - rest.Length;
    }

    /// <summary>"12.4k ft", or "3780 m", into <paramref name="into"/>, which must hold 32 characters.</summary>
    internal static int WriteAltitude(Span<char> into, float meters, DistanceUnit unit)
    {
        if (float.IsNaN(meters) || meters < 0f)
        {
            meters = 0f;
        }

        var rest = into;
        if (unit == DistanceUnit.Kilometres)
        {
            Add(ref rest, (long)Math.Round(meters / 10.0, MidpointRounding.AwayFromZero) * 10);
            Add(ref rest, " m");
        }
        else
        {
            var hundreds = (long)Math.Round(meters / NavFormat.MetersPerFoot / 100.0, MidpointRounding.AwayFromZero);
            Add(ref rest, hundreds / 10);
            Add(ref rest, '.');
            Add(ref rest, hundreds % 10);
            Add(ref rest, "k ft");
        }

        return into.Length - rest.Length;
    }

    private static void Add(ref Span<char> rest, string text)
    {
        text.AsSpan().CopyTo(rest);
        rest = rest.Slice(text.Length);
    }

    private static void Add(ref Span<char> rest, long value)
    {
        value.TryFormat(rest, out var length, default, CultureInfo.InvariantCulture);
        rest = rest.Slice(length);
    }

    private static void Add(ref Span<char> rest, char value)
    {
        rest[0] = value;
        rest = rest.Slice(1);
    }

    private static void AddName(ref Span<char> rest, string name)
    {
        var shown = name.Length > MaxNameLength ? name.AsSpan(0, MaxNameLength) : name.AsSpan();
        shown.CopyTo(rest);
        rest = rest.Slice(shown.Length);
    }
}
