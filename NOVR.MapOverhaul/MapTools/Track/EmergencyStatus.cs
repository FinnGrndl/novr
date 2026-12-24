namespace NoMapOverhaul.MapTools.Track;

/// <summary>A pilot's emergency, in rising order of urgency.</summary>
public enum Emergency : byte
{
    None = 0,
    MinFuel = 1,
    PanPan = 2,
    Mayday = 3,
}

/// <summary>What a pilot's own game shows about their own aircraft, read for <see cref="EmergencyRules.Infer"/>.</summary>
public readonly struct AircraftCondition
{
    public AircraftCondition(float fuelRatio, int engines, int failedEngines, int damagedEngines, float detachedRatio, bool landed)
    {
        FuelRatio = fuelRatio;
        Engines = engines;
        FailedEngines = failedEngines;
        DamagedEngines = damagedEngines;
        DetachedRatio = detachedRatio;
        Landed = landed;
    }

    /// <summary>Fuel left out of the aircraft's capacity, 0 to 1.</summary>
    public float FuelRatio { get; }

    public int Engines { get; }

    /// <summary>Engines the game has reported failed, as the cockpit's engine light shows them.</summary>
    public int FailedEngines { get; }

    /// <summary>Engines the game has reported damaged, failed ones included.</summary>
    public int DamagedEngines { get; }

    /// <summary>The share of the aircraft's parts that have come off, 0 to 1.</summary>
    public float DetachedRatio { get; }

    /// <summary>On the ground, where no status is sent.</summary>
    public bool Landed { get; }
}

/// <summary>
/// The status a pilot's game infers from their own aircraft and sends to teammates. Fair play: it reads only the
/// pilot's own aircraft, as their cockpit shows it; a teammate's game never reads another player's fuel or damage, it
/// only shows what that player's game sent. The thresholds are deliberate calls, not game values.
/// </summary>
public static class EmergencyRules
{
    /// <summary>MIN FUEL at 15% of capacity or less.</summary>
    public const float MinFuelRatio = 0.15f;

    /// <summary>
    /// Severe structural damage: more than this share of the aircraft's parts gone is MAYDAY. It is the share at which
    /// the game's own AI pilots bail out.
    /// </summary>
    public const float MaydayDetachedRatio = 0.12f;

    /// <summary>
    /// MAYDAY when every engine has failed or more than <see cref="MaydayDetachedRatio"/> of the parts are gone; PAN PAN
    /// when an engine is damaged or failed with another still running, or any part has come off; MIN FUEL at
    /// <see cref="MinFuelRatio"/> or less. The most urgent applies. None on the ground, so landing clears it.
    /// </summary>
    public static Emergency Infer(in AircraftCondition condition)
    {
        if (condition.Landed)
        {
            return Emergency.None;
        }

        if ((condition.Engines > 0 && condition.FailedEngines >= condition.Engines) || condition.DetachedRatio > MaydayDetachedRatio)
        {
            return Emergency.Mayday;
        }

        if (condition.FailedEngines > 0 || condition.DamagedEngines > 0 || condition.DetachedRatio > 0f)
        {
            return Emergency.PanPan;
        }

        return condition.FuelRatio <= MinFuelRatio ? Emergency.MinFuel : Emergency.None;
    }

    /// <summary>The data block's line, or null for none.</summary>
    public static string? BlockLine(Emergency emergency) => emergency switch
    {
        Emergency.Mayday => "MAYDAY",
        Emergency.PanPan => "PAN PAN",
        Emergency.MinFuel => "MIN FUEL",
        _ => null,
    };

    /// <summary>The colour MAYDAY and PAN PAN draw in.</summary>
    public static readonly ShapeColor DistressColor = new(255, 64, 64);

    /// <summary>The amber MIN FUEL draws in.</summary>
    public static readonly ShapeColor MinFuelColor = new(255, 191, 0);

    /// <summary>The colour the block's emergency line draws in, or null for no emergency.</summary>
    public static ShapeColor? LineColor(Emergency emergency) => emergency switch
    {
        Emergency.Mayday or Emergency.PanPan => DistressColor,
        Emergency.MinFuel => MinFuelColor,
        _ => null,
    };
}

/// <summary>
/// A pilot's emergency, sent to every teammate whatever channels either side uses, so anyone tracking the aircraft
/// sees it in the data block. It draws nothing and rides beside the pilot's drawings rather than in their store, like
/// a runway pick, so undo and the eraser never see it.
/// </summary>
public sealed class EmergencyStatus : MapShape
{
    /// <summary>Above any id the store hands out, between the runway pick's and the runways in use below it.</summary>
    public const int ShapeId = int.MaxValue - 1;

    /// <summary>The channel it is filed under. Routing ignores it: the status reaches every teammate.</summary>
    public const string ChannelName = "emergency";

    public EmergencyStatus(MapPoint aircraft, Emergency emergency, ShapeColor color)
        : base(color)
    {
        Aircraft = aircraft;
        Emergency = emergency;
    }

    /// <summary>The pilot's aircraft, always anchored.</summary>
    public MapPoint Aircraft { get; }

    /// <summary>Never <see cref="Emergency.None"/>: with no emergency nothing is sent.</summary>
    public Emergency Emergency { get; }

    internal static EmergencyStatus? Update(EmergencyStatus? kept, bool toolsShown, uint id, Emergency emergency,
        ShapeColor color, out string? change)
    {
        change = null;
        if (!toolsShown)
        {
            return null;
        }

        if (emergency == Emergency.None)
        {
            if (kept != null)
            {
                change = $"Emergency {EmergencyRules.BlockLine(kept.Emergency)} cleared.";
            }

            return null;
        }

        if (kept != null && kept.Emergency == emergency && kept.Aircraft.UnitId == id)
        {
            return kept;
        }

        change = $"Emergency {EmergencyRules.BlockLine(emergency)} active for unit {id}.";
        return new EmergencyStatus(new MapPoint(default, id), emergency, color) { Id = ShapeId, Channel = ChannelName };
    }

    public override void Draw(IMapCanvas canvas)
    {
    }

    public override MapShape WithColor(ShapeColor color) => new EmergencyStatus(Aircraft, Emergency, color);
}
