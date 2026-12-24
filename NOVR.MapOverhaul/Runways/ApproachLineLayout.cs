using System;
using System.Globalization;
using NoMapOverhaul.MapTools;

namespace NoMapOverhaul.Runways;

/// <summary>
/// Where the approach line's dashes and distance marks fall, in meters out from the threshold. A mark crosses the line
/// at every whole unit of the player's distance unit: kilometres, nautical miles, or statute miles. The dashes repeat
/// every half unit, each starting on a half-unit point, so every mark sits where a dash starts. In kilometres that's
/// a 300 m dash every 500 m. Zoomed out, marks closer together on screen than <see cref="MinMarkSpacing"/> would run
/// into one line, so they hide, and their numbers hide sooner, below <see cref="MinNumberSpacing"/>.
/// </summary>
public static class ApproachLineLayout
{
    /// <summary>A dash's share of its half-unit cycle, the rest being the gap.</summary>
    public const float DashShare = 0.6f;

    /// <summary>The closest two marks may be on screen and still show, in map icon units.</summary>
    public const float MinMarkSpacing = 8f;

    /// <summary>The closest two marks may be on screen and still be numbered, in map icon units: room for "10" and a gap.</summary>
    public const float MinNumberSpacing = 20f;

    /// <summary>The most marks numbered: the 30 km line the Line length setting allows, in kilometres.</summary>
    public const int MaxMarks = 30;

    private static readonly string[] Numbers = BuildNumbers();

    public static float UnitMeters(DistanceUnit unit) => unit switch
    {
        DistanceUnit.Kilometres => 1000f,
        DistanceUnit.StatuteMiles => NavFormat.MetersPerStatuteMile,
        _ => NavFormat.MetersPerNauticalMile,
    };

    public static int DashCount(float lengthMeters, DistanceUnit unit) =>
        lengthMeters <= 0f ? 0 : (int)MathF.Ceiling(lengthMeters / (UnitMeters(unit) * 0.5f));

    /// <summary>Dash <paramref name="index"/> from the threshold, the last one cut short at the line's end.</summary>
    public static (float From, float To) Dash(int index, float lengthMeters, DistanceUnit unit)
    {
        var cycle = UnitMeters(unit) * 0.5f;
        var from = index * cycle;
        return (from, MathF.Min(from + cycle * DashShare, lengthMeters));
    }

    /// <summary>
    /// How many marks the line carries: one per whole unit out to its end, one at the end itself when the length is a
    /// whole number of units, and none while they'd be closer than <see cref="MinMarkSpacing"/> on screen.
    /// </summary>
    public static int MarkCount(float lengthMeters, DistanceUnit unit, float metersPerIconUnit)
    {
        var spacing = UnitMeters(unit);
        if (spacing < MinMarkSpacing * metersPerIconUnit)
        {
            return 0;
        }

        return Math.Min(MaxMarks, (int)MathF.Floor(lengthMeters / spacing + 1e-4f));
    }

    /// <summary>Mark <paramref name="mark"/>, counted from 1, in meters from the threshold.</summary>
    public static float MarkMeters(int mark, DistanceUnit unit) => mark * UnitMeters(unit);

    public static bool NumbersShown(DistanceUnit unit, float metersPerIconUnit) =>
        UnitMeters(unit) >= MinNumberSpacing * metersPerIconUnit;

    /// <summary>"1km", "2", "3": the first mark, nearest the runway, names the unit, as the map tools write it, and the rest are bare.</summary>
    public static string MarkNumber(int mark, DistanceUnit unit)
    {
        if (mark != 1)
        {
            return Numbers[Math.Clamp(mark, 0, MaxMarks)];
        }

        return unit switch
        {
            DistanceUnit.Kilometres => "1km",
            DistanceUnit.StatuteMiles => "1mi",
            _ => "1nm",
        };
    }

    private static string[] BuildNumbers()
    {
        var numbers = new string[MaxMarks + 1];
        for (var i = 0; i < numbers.Length; i++)
        {
            numbers[i] = i.ToString(CultureInfo.InvariantCulture);
        }

        return numbers;
    }
}
