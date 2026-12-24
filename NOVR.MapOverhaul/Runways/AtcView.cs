using System.Collections.Generic;
using NoMapOverhaul.MapTools;
using NoMapOverhaul.MapTools.Track;
using FlatVector = System.Numerics.Vector2;

namespace NoMapOverhaul.Runways;

/// <summary>
/// What ATC mode decides without the game: each airbase's colour, which aircraft are close enough to track, whose
/// runway picks show, and which picks are off the norm.
/// </summary>
internal static class AtcView
{
    /// <summary>
    /// A pick off the runway in use, usually a pilot in a mayday or pan pan, draws its pattern and the pilot's track in
    /// white. No airbase colour is white, since all of them are mostly saturated. A pilot can draw in white too, so the
    /// track also gets a second ring (<see cref="MapCanvasMetrics.OffNormRingRadius"/>), which no colour can hide.
    /// </summary>
    public static readonly ShapeColor OffNormColor = new(255, 255, 255);

    /// <summary>10 nautical miles in meters: an aircraft this close to a friendly airbase is tracked on its own.</summary>
    public const float TrackRadius = 18520f;

    /// <summary>
    /// The colour of the airbase at this place in the side's airbase list. Hues step round the wheel by the golden
    /// ratio, so airbases next to each other in the list never come out alike however many there are; full brightness
    /// and most of the saturation keep each one readable over terrain and sea.
    /// </summary>
    public static ShapeColor AirbaseColor(int index) => ColorWheel.ToRgb(index * 0.618034f % 1f, 0.8f, 1f);

    /// <summary>The index of the nearest airbase within <see cref="TrackRadius"/>, or null when none is that close.</summary>
    public static int? NearestAirbase(FlatVector position, IReadOnlyList<FlatVector> airbases)
    {
        int? nearest = null;
        var best = TrackRadius * TrackRadius;
        for (var i = 0; i < airbases.Count; i++)
        {
            var distance = FlatVector.DistanceSquared(position, airbases[i]);
            if (distance <= best)
            {
                nearest = i;
                best = distance;
            }
        }

        return nearest;
    }

    /// <summary>The aircraft is on final (<see cref="GlidePath.OnFinal"/>) to an end the game lands on, of any runway among <paramref name="runways"/>.</summary>
    public static bool OnApproach(FlatVector aircraft, float heading, float height, IReadOnlyList<RunwayLine> runways)
    {
        for (var i = 0; i < runways.Count; i++)
        {
            var runway = runways[i];
            var landing = runway.End - runway.Start;
            if (GlidePath.OnFinal(aircraft, heading, height, runway.Start, landing) ||
                (runway.Reversable && GlidePath.OnFinal(aircraft, heading, height, runway.End, -landing)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Adds the aircraft each track among <paramref name="shapes"/> is on: ATC shows only these pilots' picks.</summary>
    public static void AddTrackedUnits(HashSet<uint> tracked, IReadOnlyList<MapShape> shapes)
    {
        for (var i = 0; i < shapes.Count; i++)
        {
            if (shapes[i] is TrackMark track)
            {
                tracked.Add(track.At.UnitId);
            }
        }
    }

    /// <summary>
    /// A pilot's pick is off the norm when ATC set a runway end in use at that airbase and the pick is another end. With
    /// none in use there's no norm to be off.
    /// </summary>
    public static bool IsOffNorm((int Runway, bool Reverse)? inUse, int runway, bool reverse) =>
        inUse is { } end && (end.Runway != runway || end.Reverse != reverse);

    /// <summary>
    /// The colour a pilot's map turns ATC's runway in use when the pilot targets another end at that airbase: the
    /// palette's red or green, whichever is further from the pilot's drawing colour, so the warning never reads as the
    /// pilot's own colour. Red means the wrong end for most colours; for red and the colours near it green does.
    /// </summary>
    public static ShapeColor ContrastColor(ShapeColor drawing)
    {
        var red = ShapeColor.Palette[3];
        var green = ShapeColor.Palette[0];
        return DistanceSquared(drawing, red) >= DistanceSquared(drawing, green) ? red : green;
    }

    private static int DistanceSquared(ShapeColor a, ShapeColor b)
    {
        int r = a.R - b.R, g = a.G - b.G, bl = a.B - b.B;
        return r * r + g * g + bl * bl;
    }
}
