using System;
using System.Globalization;
using System.Numerics;
using NoMapOverhaul.MapTools;

namespace NoMapOverhaul.Runways;

internal sealed class PatternSlope
{
    private const float Grade = 0.06f;
    private readonly (Vector2 End, Vector2 Direction, float Length, float Remaining)[] _legs = new (Vector2, Vector2, float, float)[3];
    private readonly float _level;
    private readonly float _halfWidth;

    public readonly (Vector3 Point, string? Label)[] Path = new (Vector3, string?)[2 + 3 * TurnPath.MaxPoints(90)];
    public int Count { get; }

    private readonly int[] _turnExits = new int[3];

    public int FinalTurnExit => _turnExits[2];

    /// <summary>How much of <see cref="Path"/> is still ahead: it ends where the leg being flown starts, or abeam the aircraft in the turn onto it.</summary>
    public int Remaining { get; private set; }

    public readonly struct GearUpRange
    {
        private readonly float _squared;

        public GearUpRange(float rangeNm)
        {
            var meters = rangeNm * NavFormat.MetersPerNauticalMile;
            _squared = meters * meters;
        }

        public bool Contains(Vector2 aircraft, Vector2 start, Vector2 end)
        {
            var axis = end - start;
            var along = Math.Clamp(Vector2.Dot(aircraft - start, axis) / axis.LengthSquared(), 0f, 1f);
            return Vector2.DistanceSquared(aircraft, start + axis * along) <= _squared;
        }
    }

    public PatternSlope(Vector2[] corners, Vector2 touchdown, float offset, bool metric, float turnRadius = 0f)
    {
        _halfWidth = offset * 0.5f;
        var levelDistance = Math.Max(1500 * NavFormat.MetersPerFoot / Grade, Vector2.Distance(corners[4], touchdown));
        _level = levelDistance * Grade;
        var cuts = new float[ApproachPattern.CornerCount];
        TurnPath.Cuts(corners, cuts.Length, turnRadius, cuts);
        var arc = new Vector2[TurnPath.MaxPoints(90)];
        var remaining = 0f;
        var previous = 0f;
        Path[Count++] = (Point(touchdown, 0f), null);
        for (var leg = 2; leg >= 0; leg--)
        {
            var start = corners[leg + 2];
            var end = leg == 2 ? touchdown : corners[leg + 3];
            var length = Vector2.Distance(start, end);
            var direction = (end - start) / length;
            var cut = cuts[leg + 2];
            var lead = cuts[leg + 3];
            _legs[leg] = (end - direction * lead, direction, length - lead - cut, remaining + lead);
            remaining += length;
            var name = leg == 2 ? "FINAL" : leg == 1 ? "BASE" : "DOWNWIND";
            var height = Height(remaining);
            var value = metric ? Math.Round(height / 5) * 5 : Math.Round(height / NavFormat.MetersPerFoot / 10) * 10;
            var label = name + " " + value.ToString("0", CultureInfo.InvariantCulture) + (metric ? " m" : " ft");
            var last = TurnPath.Arc(corners[leg + 1], start, corners[leg + 3], cut, arc) - 1;
            for (var i = last; i >= 0; i--)
            {
                var distance = last == 0 ? remaining : remaining + cut * (1f - 2f * i / last);
                var point = Point(arc[i], Height(distance));
                if (previous < levelDistance && levelDistance < distance)
                {
                    var bend = Vector3.Lerp(Path[Count - 1].Point, point, (levelDistance - previous) / (distance - previous));
                    bend.Y = _level;
                    Path[Count++] = (bend, null);
                }
                if (i == last) _turnExits[leg] = Count;
                Path[Count++] = (point, i == last / 2 ? label : null);
                previous = distance;
            }
        }
        Remaining = Count;
    }

    /// <summary>
    /// Drops the legs before the one being flown and, partway round the turn onto it, the part behind. Between legs the last answer stands, and a pilot past touchdown gets
    /// the whole pattern back for another circuit.
    /// </summary>
    public void DropFlownLegs(Vector2 at, Vector2 forward)
    {
        var leg = LegAt(at, forward);
        if (leg >= 0)
        {
            Remaining = _turnExits[leg] + 1;
            var turnEnd = leg > 0 ? _turnExits[leg - 1] : Count;
            var turning = Vector2.Dot(forward, _legs[leg].Direction) < 0.98f;
            while (turning && Remaining < turnEnd && Vector2.Dot(new Vector2(Path[Remaining].Point.X, Path[Remaining].Point.Z) - at, forward) > 0f) Remaining++;
        }
        else if (Vector2.Dot(_legs[2].End - at, _legs[2].Direction) <= 0f) Remaining = Count;
    }

    private static Vector3 Point(Vector2 ground, float height) => new(ground.X, height, ground.Y);

    private float Height(float remaining) => Math.Min(_level, remaining * Grade);

    /// <summary>Where to aim along the leg being flown and where it ends, with heights above the runway.</summary>
    public (Vector2 End, float EndHeight, Vector2 Aim, float AimHeight)? Guide(Vector2 at, Vector2 forward)
    {
        var leg = LegAt(at, forward);
        if (leg < 0) return null;
        var (end, direction, length, remaining) = _legs[leg];
        var aimBack = Math.Min(Vector2.Dot(end - at, direction) * 0.75f, length);
        return (end, Height(remaining), end - direction * aimBack, Height(remaining + aimBack));
    }

    private int LegAt(Vector2 at, Vector2 forward)
    {
        for (var i = _legs.Length - 1; i >= 0; i--)
        {
            var (end, direction, length, _) = _legs[i];
            var toEnd = Vector2.Dot(end - at, direction);
            var across = end - at - direction * toEnd;
            if (toEnd > 0f && toEnd <= length + _halfWidth &&
                across.LengthSquared() <= _halfWidth * _halfWidth && Vector2.Dot(forward, direction) > 0.7f)
            {
                return i;
            }
        }
        return -1;
    }
}
