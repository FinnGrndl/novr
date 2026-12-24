namespace NoMapOverhaul.MapTools.Runway;

/// <summary>
/// A pilot's runway pick, sent to teammates independently of drawing channels: the runway end
/// they target, their pattern slot and side, and their aircraft. It draws nothing: the controller's map highlights the
/// runway from its own airbase data, so the wire carries the airbase's unique name and the runway's index in it, never
/// geometry. It rides beside the pilot's drawings rather than in their store, so undo and the eraser never see it.
/// </summary>
public sealed class RunwayPick : MapShape
{
    /// <summary>Above any id the store hands out, so the pick never clashes with the pilot's own drawings.</summary>
    public const int ShapeId = int.MaxValue;

    /// <summary>Room for a carrier's airbase name, which is the game's prefix and the ship's unique name.</summary>
    public const int MaxAirbaseLength = 128;

    public RunwayPick(MapPoint aircraft, string airbase, int runway, bool reverse, int slot, bool patternLeft, bool orbit, bool vtol,
        ShapeColor color)
        : base(color)
    {
        Aircraft = aircraft;
        Airbase = airbase;
        Runway = runway;
        Reverse = reverse;
        Slot = slot;
        PatternLeft = patternLeft;
        Orbit = orbit;
        Vtol = vtol;
    }

    /// <summary>The pilot's aircraft, always anchored.</summary>
    public MapPoint Aircraft { get; }

    /// <summary>The airbase's unique name, the key the game keeps its airbases under on every client.</summary>
    public string Airbase { get; }

    /// <summary>The runway's index in the airbase's runway list.</summary>
    public int Runway { get; }

    /// <summary>True for the runway's far end.</summary>
    public bool Reverse { get; }

    /// <summary>The pattern slot, from 1.</summary>
    public int Slot { get; }

    public bool PatternLeft { get; }

    /// <summary>On a carrier deck with Orbit on: the pilot flies the ship's orbit, not the circuit.</summary>
    public bool Orbit { get; }

    /// <summary>The pilot's aircraft can hover, which sizes a carrier circuit differently.</summary>
    public bool Vtol { get; }

    public bool Matches(uint aircraft, string airbase, int runway, bool reverse, int slot, bool patternLeft, bool orbit, bool vtol) =>
        Aircraft.UnitId == aircraft && Airbase == airbase && Runway == runway && Reverse == reverse && Slot == slot &&
        PatternLeft == patternLeft && Orbit == orbit && Vtol == vtol;

    public override void Draw(IMapCanvas canvas)
    {
    }

    public override MapShape WithColor(ShapeColor color) =>
        new RunwayPick(Aircraft, Airbase, Runway, Reverse, Slot, PatternLeft, Orbit, Vtol, color);
}
