namespace NoMapOverhaul.MapTools.Runway;

/// <summary>
/// The runway end ATC set in use at one airbase, sent from a controller in ATC mode to every teammate whatever channels
/// they list, so pilots see it without joining the ATC channel. Like <see cref="RunwayPick"/> it carries the airbase's
/// unique name and the runway's index in it, never geometry, and draws nothing itself: each pilot's map draws the
/// pattern from its own airbase data, in the pilot's drawing colour.
/// </summary>
public sealed class RunwayInUse : MapShape
{
    /// <summary>The ids count down from just under <see cref="Track.EmergencyStatus.ShapeId"/>, one per airbase, clear of the store's.</summary>
    public const int FirstShapeId = Track.EmergencyStatus.ShapeId - 1;

    public RunwayInUse(string airbase, int runway, bool reverse, ShapeColor color)
        : base(color)
    {
        Airbase = airbase;
        Runway = runway;
        Reverse = reverse;
    }

    /// <summary>The airbase's unique name, the key the game keeps its airbases under on every client.</summary>
    public string Airbase { get; }

    /// <summary>The runway's index in the airbase's runway list.</summary>
    public int Runway { get; }

    /// <summary>True for the runway's far end.</summary>
    public bool Reverse { get; }

    public bool Matches(string airbase, int runway, bool reverse) => Airbase == airbase && Runway == runway && Reverse == reverse;

    internal static RunwayInUse ForSharing(RunwayInUse? sent, int slot, string channel, string airbase, int runway, bool reverse, ShapeColor color) =>
        sent != null && sent.Channel == channel && sent.Matches(airbase, runway, reverse)
            ? sent
            : new RunwayInUse(airbase, runway, reverse, color) { Id = FirstShapeId - slot, Channel = channel };

    public override void Draw(IMapCanvas canvas)
    {
    }

    public override MapShape WithColor(ShapeColor color) => new RunwayInUse(Airbase, Runway, Reverse, color);
}
