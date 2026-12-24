using System;
using System.Collections.Generic;
using System.Numerics;
using NoMapOverhaul.Runways;

namespace NoMapOverhaul.MapTools.Runway;

/// <summary>The runway ends the Runway tool can target, and the target, kept by the plugin beside the game's runways.</summary>
public interface IRunwayTarget
{
    /// <summary>Every friendly landing runway, carrier decks included, as of the last map refresh.</summary>
    IReadOnlyList<RunwayLine> Lines { get; }

    /// <summary>The targeted end, as an index into <see cref="Lines"/>, or null.</summary>
    ApproachChoice? Targeted { get; }

    /// <summary>The side of the targeted end's traffic pattern: true for left. Targeting an end sets its usual side.</summary>
    bool PatternLeft { get; set; }

    /// <summary>True when the targeted end is a carrier's deck.</summary>
    bool TargetedOnShip { get; }

    /// <summary>On a targeted carrier deck, whether its orbit and turn in show instead of the circuit, and the way in leads onto the orbit. Targeting an end turns it off.</summary>
    bool Orbit { get; set; }

    /// <summary>The pilot's place in the landing queue, 1 to <see cref="ApproachPattern.SlotCount"/>; later places turn base further out. Targeting an end goes back to 1.</summary>
    int Slot { get; set; }

    /// <summary>Targets one end of <see cref="Lines"/>, or with null clears the target, so the nearest runway shows again.</summary>
    void Target(ApproachChoice? end);

    /// <summary>Marks the end a click would target, under the cursor, on the map; null takes the mark away.</summary>
    void Hover(ApproachChoice? end);

    /// <summary>True in ATC mode, where a click sets its airbase's runway in use instead of the target.</summary>
    bool Atc { get; }

    /// <summary>Whether the end is the runway in use ATC set at its airbase.</summary>
    bool IsInUse(ApproachChoice end);

    /// <summary>Makes the end its airbase's runway in use, replacing the one before, or with false clears that airbase's.</summary>
    void SetInUse(ApproachChoice end, bool inUse);
}

/// <summary>
/// Click near a runway end to target its threshold: the approach line and the traffic pattern then show for that end
/// alone, at any range, on both maps, and the HUD callout names it. Clicking the targeted end again, or Clear, goes
/// back to the nearest runway's line, and so does a right click that would pick the targeted end. A click picks the
/// runway nearest the cursor and the end of it nearer the cursor, the rule the line uses for the aircraft, so a
/// one-way runway or a carrier deck always targets the end it's landed on from. The end a click would target is marked on the map while the cursor is over it. While an end is targeted,
/// Flip moves its pattern to the other side, and on a carrier's deck Orbit swaps the circuit for the ship's orbit and
/// leads the way in onto it, with Circuit swapping back. Slot steps through the landing queue's places, each turning
/// base 10 s further out, so a flight lands in line. Only the circuit has a base turn to move, so Slot is hidden while
/// the orbit shows, and the place it held comes back with the circuit. The target isn't a drawing: undo, Clear in the
/// rail's actions, and sharing leave it alone, and a new mission drops it.
/// </summary>
public sealed class RunwayTool : MapTool
{
    /// <summary>How far from a runway strip a click still picks it, in map icon units. Strips are at least 6 wide.</summary>
    public const float Reach = 12f;

    private const string IdleStatus = "Click a runway end to target it and show its approaches.";
    private const string TargetedStatus = "Flip: other side. Slot: place in line, base 10 s later each. Clear: nearest runway.";
    private const string DeckStatus = "Flip: other side. Orbit: ship's orbit instead. Slot: place in line. Clear: nearest runway.";
    private const string AtcStatus = "ATC: click a runway end to put it in use at its airbase. Click it again or right click to clear.";
    private const string DeckOrbitStatus = "Flip: other side. Circuit: circuit instead. Clear: nearest runway.";
    private static readonly string[][] TargetedOptions = EachSlot(slot => new[] { "Flip", slot, "Clear" });
    private static readonly string[][] DeckOptions = EachSlot(slot => new[] { "Flip", "Orbit", slot, "Clear" });
    private static readonly string[] DeckOrbitOptions = { "Flip", "Circuit", "Clear" };

    private readonly IRunwayTarget _target;
    private Vector2? _cursor;
    private ApproachChoice? _hovered;

    public RunwayTool(IMapToolContext context, IRunwayTarget target)
        : base(context) =>
        _target = target;

    public override string Name => "Runway";

    public override string Status =>
        _target.Atc ? AtcStatus : _target.Targeted is null ? IdleStatus : !_target.TargetedOnShip ? TargetedStatus : _target.Orbit ? DeckOrbitStatus : DeckStatus;

    /// <summary>
    /// Orbit and Circuit are one button whose label says what it does next, and Slot one that names the current place
    /// and steps to the next, so neither needs a picked state. Each combination is built once, since the strip compares
    /// its labels by reference every frame.
    /// </summary>
    public override IReadOnlyList<string> Options =>
        _target.Atc || _target.Targeted is null ? Array.Empty<string>()
        : !_target.TargetedOnShip ? TargetedOptions[_target.Slot - 1]
        : _target.Orbit ? DeckOrbitOptions
        : DeckOptions[_target.Slot - 1];

    private static string[][] EachSlot(Func<string, string[]> options)
    {
        var all = new string[ApproachPattern.SlotCount][];
        for (var slot = 1; slot <= all.Length; slot++)
        {
            all[slot - 1] = options($"Slot {slot}");
        }

        return all;
    }

    public override void OnOption(int index)
    {
        switch (Options[index])
        {
            case "Clear":
                _target.Target(null);
                break;
            case "Flip":
                _target.PatternLeft = !_target.PatternLeft;
                break;
            case "Orbit":
            case "Circuit":
                _target.Orbit = !_target.Orbit;
                break;
            default:
                _target.Slot = _target.Slot % ApproachPattern.SlotCount + 1;
                break;
        }
    }

    public override void OnClick(MapPointer pointer)
    {
        if (EndAt(pointer.Position) is not { } end)
        {
            return;
        }

        if (_target.Atc)
        {
            _target.SetInUse(end, !_target.IsInUse(end));
            return;
        }

        _target.Target(Nullable.Equals(end, _target.Targeted) ? null : end);
    }

    public override bool HasMarkAt(Vector2 position) => _target.Atc
        ? EndAt(position) is { } end && _target.IsInUse(end)
        : _target.Targeted is { } targeted && Nullable.Equals(EndAt(position), targeted);

    public override void OnRightClick(MapPointer pointer)
    {
        if (!_target.Atc)
        {
            _target.Target(null);
        }
        else if (EndAt(pointer.Position) is { } end)
        {
            _target.SetInUse(end, false);
        }
    }

    public override void OnPointerMove(MapPointer pointer) => _cursor = pointer.Position;

    public override void OnPointerLeave() => _cursor = null;

    public override void OnDeactivate() => _cursor = null;

    public override void OnMissionStart() => _target.Target(null);

    /// <summary>Finds the end under the cursor every frame, since a carrier moves under a still cursor.</summary>
    public override void OnFrame(IWorldLabels? labels)
    {
        var hovered = _cursor is { } cursor ? EndAt(cursor) : null;
        if (!Nullable.Equals(hovered, _hovered))
        {
            _hovered = hovered;
            _target.Hover(hovered);
        }
    }

    private ApproachChoice? EndAt(Vector2 position) => ApproachSelector.Select(_target.Lines, position, Reach * Context.MetersPerIconUnit);
}
