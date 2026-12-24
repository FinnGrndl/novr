using System.Numerics;

namespace NoMapOverhaul.Runways;

/// <summary>
/// A carrier's orbit and its turn in from astern, in meters, X east and Y north. The orbit is a circle round the middle
/// of the landing deck, flown the way the circuit turns: counter-clockwise with a left-hand circuit, clockwise with a
/// right-hand one. For an aeroplane it's <see cref="PlaneRadiusMeters"/> with a jet's turn, and for an aircraft that
/// can hover <see cref="VtolRadiusMeters"/> with the turn at <see cref="ApproachPattern.VtolKnots"/>, each as wide as
/// its circuit. The turn in leaves the orbit astern of the ship, on the circuit's side of the deck, and turns at the
/// same radius onto the extended centre line of the deck, which it meets <c>sqrt((r - R)² - R²)</c> astern of the
/// middle of the deck: about 2 nm for an aeroplane and 0.76 nm for an aircraft that can hover.
/// </summary>
public readonly struct CarrierOrbit
{
    /// <summary>An aeroplane's orbit radius: 2.5 nm, the middle of the 2 to 3 nm a carrier orbit is flown at.</summary>
    public const float PlaneRadiusMeters = 2.5f * 1852f;

    /// <summary>An aircraft that can hover orbits at 1 nm, as wide as its circuit.</summary>
    public const float VtolRadiusMeters = 1f * 1852f;

    private CarrierOrbit(Vector2 ship, Vector2 landing, bool left, float radius, float turn)
    {
        Ship = ship;
        Radius = radius;
        TurnRadius = turn;
        Left = left;
        var side = left ? new Vector2(-landing.Y, landing.X) : new Vector2(landing.Y, -landing.X);
        RollOut = ship - landing * RollOutDistance(radius, turn);
        TurnCenter = RollOut + side * turn;
        Leave = ship + (TurnCenter - ship) * (radius / (radius - turn));
        Sweep = TurnPath.TurnAngle(Heading(Leave), landing);
    }

    /// <summary>The middle of the landing deck, which the orbit is centred on.</summary>
    public Vector2 Ship { get; }

    public float Radius { get; }

    public float TurnRadius { get; }

    /// <summary>True for a counter-clockwise orbit, with a left-hand circuit.</summary>
    public bool Left { get; }

    /// <summary>Where the turn in leaves the orbit.</summary>
    public Vector2 Leave { get; }

    /// <summary>The centre of the turn in.</summary>
    public Vector2 TurnCenter { get; }

    /// <summary>How far the turn in turns, in radians, positive to the left.</summary>
    public float Sweep { get; }

    /// <summary>Where the turn in rolls out on the extended centre line of the deck.</summary>
    public Vector2 RollOut { get; }

    /// <summary>How far astern of the middle of the deck a turn of <paramref name="turn"/> off an orbit of <paramref name="radius"/> rolls out.</summary>
    public static float RollOutDistance(float radius, float turn) => System.MathF.Sqrt((radius - turn) * (radius - turn) - turn * turn);

    /// <param name="threshold">The deck's landing end, at the stern.</param>
    /// <param name="farEnd">The deck's other end, toward the bow.</param>
    /// <param name="left">The circuit's side: true for left-hand, which flies the orbit counter-clockwise.</param>
    /// <param name="vtol">True for an aircraft that can hover, which flies the smaller orbit.</param>
    public static CarrierOrbit Of(Vector2 threshold, Vector2 farEnd, bool left, bool vtol) =>
        new((threshold + farEnd) * 0.5f, Vector2.Normalize(farEnd - threshold), left, vtol ? VtolRadiusMeters : PlaneRadiusMeters,
            vtol ? TurnPath.Radius(ApproachPattern.VtolKnots) : TurnPath.RadiusMeters);

    /// <summary>The heading flown at <paramref name="point"/> on the orbit.</summary>
    public Vector2 Heading(Vector2 point)
    {
        var radial = Vector2.Normalize(point - Ship);
        return Left ? new Vector2(-radial.Y, radial.X) : new Vector2(radial.Y, -radial.X);
    }

    /// <summary>
    /// Where a straight line from <paramref name="aircraft"/> meets the orbit going its way, or null within a turn's
    /// radius of the orbit or inside it.
    /// </summary>
    public Vector2? Entry(Vector2 aircraft)
    {
        var distance = Vector2.Distance(aircraft, Ship);
        if (distance <= Radius + TurnRadius)
        {
            return null;
        }

        var radial = (aircraft - Ship) / distance;
        var angle = System.MathF.Acos(Radius / distance) * (Left ? 1f : -1f);
        var (sin, cos) = (System.MathF.Sin(angle), System.MathF.Cos(angle));
        return Ship + new Vector2(radial.X * cos - radial.Y * sin, radial.X * sin + radial.Y * cos) * Radius;
    }
}
