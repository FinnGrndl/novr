using System.Numerics;

namespace NoMapOverhaul.Runways;

/// <summary>What a targeted end's pattern draws (<see cref="ApproachPattern.Drawn"/>).</summary>
public enum PatternPicture
{
    /// <summary>No target, or Show traffic pattern off.</summary>
    None,

    /// <summary>The circuit: upwind, crosswind, downwind, base and final.</summary>
    Circuit,

    /// <summary>On a carrier deck with Orbit on: the ship's orbit and the turn in onto final.</summary>
    Orbit,
}

/// <summary>
/// The traffic pattern to a targeted runway end, as six corners in meters (X east, Y north): abeam the threshold
/// beside the runway, the end of the upwind leg, the end of the crosswind leg, the base turn at the end of downwind,
/// the final turn, and the threshold. Its legs join each corner to the next: upwind beside the runway and on past the
/// far end, crosswind across the extended centre line out to the pattern side, downwind back past the threshold, base
/// in to the extended centre line, and final to the threshold. Upwind runs <c>beside</c> off the centre line on the
/// side away from the pattern, so no leg but final is drawn over the runway, and <c>upwind</c> past the far end.
/// Downwind runs <c>offset</c> off the centre line on the pattern side. Base is
/// turned once the threshold is 45 degrees behind, which is <c>offset</c> past it, so final is as long as downwind is
/// wide. A later place in the landing queue (<see cref="Stagger"/>) turns base <c>stagger</c> further out, and
/// final is that much longer. The corners are where the legs would meet; the map turns through them as they're flown, with
/// <see cref="TurnPath"/>.
/// </summary>
public static class ApproachPattern
{
    public const int CornerCount = 6;

    /// <summary>How wide a carrier's circuit is for an aircraft that can hover: 1 nm.</summary>
    public const float VtolOffsetMeters = 1f * 1852f;

    /// <summary>The speed an aircraft that can hover flies a carrier's circuit at, which sets its turn radius.</summary>
    public const float VtolKnots = 120f;

    /// <summary>How far beside the runway the upwind leg runs, on the side away from the pattern: 0.25 nm.</summary>
    public const float UpwindBesideMeters = 0.25f * 1852f;

    /// <summary>How far beside a carrier's deck the upwind leg runs for an aircraft that can hover, scaled to its 1 nm circuit: 0.1 nm.</summary>
    public const float VtolUpwindBesideMeters = 0.1f * 1852f;

    /// <summary>The landing queue's places: slot 1 flies the pattern as it is, and each later slot turns base one step further out.</summary>
    public const int SlotCount = 4;

    /// <summary>
    /// How much further out each later slot turns base: 1800 m, about 10 s at 350 kt, the spacing a flight lands with.
    /// It's a fixed policy, never the aircraft's live speed, so the pattern stays put while the pilot slows down.
    /// Every circuit uses it but a carrier's for an aircraft that can hover (<see cref="VtolSlotStepMeters"/>).
    /// </summary>
    public const float SlotStepMeters = 1800f;

    /// <summary>
    /// The slot step on a carrier's circuit for an aircraft that can hover: 10 s at <see cref="VtolKnots"/>, about
    /// 617 m (0.33 nm), the same 10 s spacing as <see cref="SlotStepMeters"/> at the speed this circuit is flown. A
    /// step of 1800 m would put slot 4 three times the 1 nm circuit's width further out.
    /// </summary>
    public const float VtolSlotStepMeters = 10f * VtolKnots * 1852f / 3600f;

    /// <summary>How much further out than slot 1 the base turn of <paramref name="slot"/> is, a step per place.</summary>
    public static float Stagger(int slot, float step) => (slot - 1) * step;

    /// <summary>
    /// What a targeted end draws, and how far its slot moves base. A carrier deck with Orbit on draws the ship's orbit
    /// and the turn in onto final instead of the circuit, never both, since the Runway tool's one button switches
    /// between the two. Only the circuit has a base turn to move, so with the orbit on the slot moves nothing, its way in
    /// included, and the place held comes back with the circuit. With the pattern off nothing is drawn.
    /// </summary>
    /// <param name="shown">True for a targeted end with Show traffic pattern on.</param>
    /// <param name="orbit">True on a targeted carrier deck with Orbit on.</param>
    /// <param name="step">The circuit's slot step, from <see cref="Size"/>.</param>
    public static (PatternPicture Picture, float Stagger) Drawn(bool shown, bool orbit, int slot, float step) =>
        (!shown ? PatternPicture.None : orbit ? PatternPicture.Orbit : PatternPicture.Circuit, orbit ? 0f : Stagger(slot, step));

    /// <param name="threshold">The end the pilot lands at.</param>
    /// <param name="farEnd">The runway's other end, which the landing rolls toward.</param>
    /// <param name="left">True for a left-hand pattern, turning left from upwind onto crosswind.</param>
    /// <param name="stagger">How much further out than <paramref name="offset"/> base is turned, from <see cref="Stagger"/>.</param>
    /// <param name="corners">Filled with <see cref="CornerCount"/> points.</param>
    public static void Corners(Vector2 threshold, Vector2 farEnd, bool left, float offset, float upwind, float beside, float stagger, Vector2[] corners)
    {
        var landing = Vector2.Normalize(farEnd - threshold);
        var side = Side(threshold, farEnd, left);
        var upwindEnd = farEnd + landing * upwind;
        corners[0] = threshold - side * beside;
        corners[1] = upwindEnd - side * beside;
        corners[2] = upwindEnd + side * offset;
        corners[3] = threshold - landing * (offset + stagger) + side * offset;
        corners[4] = threshold - landing * (offset + stagger);
        corners[5] = threshold;
    }

    /// <summary>
    /// The side a targeted end's pattern starts on, before the player flips it. On a carrier's deck it goes by the
    /// player's own aircraft: an aeroplane flies left-hand, and an aircraft that can hover (<paramref name="vtol"/>, the
    /// game's own auto hover flag) flies right-hand. A carrier's launch lanes can lie beside its landing lane, so they
    /// play no part. On land it's left for every aircraft, except on parallel runways, where it's the side away from the
    /// other runway so the two circuits don't cross: <paramref name="parallelSide"/> is the end's letter from
    /// <see cref="RunwayNames.ParallelSide"/>, so an L end turns left, an R end right, and a centre one keeps left.
    /// </summary>
    public static bool DefaultLeft(bool onShip, bool vtol, string parallelSide) =>
        onShip ? !vtol : parallelSide != "R";

    /// <summary>
    /// How wide the circuit is, the radius of its turns, how far beside the runway upwind runs, and its slot step. An
    /// aircraft that can hover flies a carrier's circuit <see cref="VtolOffsetMeters"/> wide at <see cref="VtolKnots"/>,
    /// its upwind <see cref="VtolUpwindBesideMeters"/> off the deck, a slot <see cref="VtolSlotStepMeters"/> apart;
    /// everything else is <paramref name="offset"/>, the Downwind offset setting, with a jet's turns at
    /// <see cref="TurnPath.RadiusMeters"/>, upwind <see cref="UpwindBesideMeters"/> off, and slots
    /// <see cref="SlotStepMeters"/> apart.
    /// </summary>
    public static (float Offset, float TurnRadius, float Beside, float SlotStep) Size(bool onShip, bool vtol, float offset) =>
        onShip && vtol
            ? (VtolOffsetMeters, TurnPath.Radius(VtolKnots), VtolUpwindBesideMeters, VtolSlotStepMeters)
            : (offset, TurnPath.RadiusMeters, UpwindBesideMeters, SlotStepMeters);

    /// <summary>A unit vector from the centre line out to the pattern side.</summary>
    internal static Vector2 Side(Vector2 threshold, Vector2 farEnd, bool left)
    {
        var landing = Vector2.Normalize(farEnd - threshold);
        return left ? new Vector2(-landing.Y, landing.X) : new Vector2(landing.Y, -landing.X);
    }
}
