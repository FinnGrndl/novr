using System.Collections.Generic;
using NoMapOverhaul.MapTools.Runway;
using FlatVector = System.Numerics.Vector2;

namespace NoMapOverhaul.Runways;

/// <summary>
/// The runways the approach line can come off, re-read on every map refresh: every friendly landing runway, carrier
/// decks included, and the end the player targeted with the Runway tool. The target holds the game's runway rather
/// than a place in the list, so it outlives the list being rebuilt. It goes for good once its runway is missing from a
/// refresh, which is when its airbase is lost or the mission ends, so recapturing the airbase doesn't bring it back.
/// Its pattern side is <see cref="ApproachPattern.DefaultLeft"/> for the end and the player's aircraft, unless the tool
/// flipped it. On a carrier's deck, <see cref="Orbit"/> swaps the circuit for the ship's orbit. The pilot's slot in the landing queue turns base later. Targeting an end clears the flip, the orbit and the slot.
/// <para>
/// With Show map tools off, the target and the hover mark are held back rather than dropped: the nearest runway shows
/// as if nothing were targeted, since the tool that clears the target is hidden, and the target comes back with it.
/// </para>
/// </summary>
internal sealed class ApproachRunways : IRunwayTarget
{
    private readonly List<Airbase.Runway> _runways = new();
    private readonly List<RunwayLine> _lines = new();
    private Airbase.Runway? _targeted;
    private bool _targetedReverse;
    private ApproachChoice? _hovered;
    private bool _targetedOnShip;
    private string _targetedParallelSide = string.Empty;
    private bool _flipped;
    private readonly Dictionary<Airbase, Airbase.Runway.RunwayUsage> _inUse = new();
    private readonly List<Airbase> _missingAirbases = new();

    public IReadOnlyList<Airbase.Runway> Runways => _runways;

    public IReadOnlyList<RunwayLine> Lines => _lines;

    /// <summary>False while Show map tools is off, which holds the target and the hover mark back.</summary>
    public bool ToolsShown { get; set; } = true;

    public ApproachChoice? Targeted
    {
        get
        {
            var index = _targeted == null || !ToolsShown || Atc ? -1 : _runways.IndexOf(_targeted);
            return index < 0 ? null : new ApproachChoice(index, _targetedReverse);
        }
    }

    /// <summary>True while the player's aircraft can hover, set on each map refresh.</summary>
    public bool Vtol { get; set; }

    public bool PatternLeft
    {
        get => ApproachPattern.DefaultLeft(_targetedOnShip, Vtol, _targetedParallelSide) != _flipped;
        set => _flipped = value != ApproachPattern.DefaultLeft(_targetedOnShip, Vtol, _targetedParallelSide);
    }

    public bool TargetedOnShip => _targetedOnShip && Targeted is not null;

    public bool Orbit { get; set; }

    public int Slot { get; set; } = 1;

    /// <summary>True in ATC mode, set on each map refresh. The player's own target is held back meanwhile, as with Show map tools off.</summary>
    public bool Atc { get; set; }

    /// <summary>The end ATC set in use at each airbase that has one. It outlives ATC mode going off, and goes with its runway.</summary>
    public Dictionary<Airbase, Airbase.Runway.RunwayUsage> InUse => _inUse;

    /// <summary>
    /// In ATC mode, the runway end each tracked pilot shares, by the pilot's aircraft unit ID, whether it's off the
    /// end in use at its airbase, and the pick itself for its pattern.
    /// </summary>
    public Dictionary<uint, (Airbase.Runway.RunwayUsage Usage, bool OffNorm, RunwayPick Pick)> PilotPicks { get; } = new();

    /// <summary>
    /// Meters from the selected threshold up to the aircraft, less its spawn offset as the game's own glide slope does.
    /// Read each time, since a carrier's deck moves.
    /// </summary>
    public static float HeightAboveRunway(Aircraft aircraft, Airbase.Runway.RunwayUsage usage) =>
        aircraft.transform.position.y - aircraft.definition.spawnOffset.y - usage.GetStart().position.y;

    public static float? GlideDeviation(Aircraft aircraft, Airbase.Runway.RunwayUsage usage, FlatVector[]? circuit)
    {
        var at = aircraft.GlobalPosition();
        var touchdown = usage.GetTouchdownPoint();
        var landing = usage.GetDirection();
        return GlidePath.Deviation(new FlatVector(at.x, at.z), aircraft.transform.eulerAngles.y, aircraft.radarAlt,
            HeightAboveRunway(aircraft, usage), new FlatVector(touchdown.x, touchdown.z), new FlatVector(landing.x, landing.z), circuit);
    }

    public bool IsInUse(ApproachChoice end)
    {
        var runway = _runways[end.RunwayIndex];
        return runway.airbase != null && _inUse.TryGetValue(runway.airbase, out var usage) && usage.Runway == runway && usage.Reverse == end.Reverse;
    }

    public void SetInUse(ApproachChoice end, bool inUse)
    {
        var runway = _runways[end.RunwayIndex];
        if (runway.airbase == null)
        {
            return;
        }

        if (inUse)
        {
            _inUse[runway.airbase] = new Airbase.Runway.RunwayUsage(runway, end.Reverse);
        }
        else
        {
            _inUse.Remove(runway.airbase);
        }
    }

    /// <summary>The end under the Runway tool's cursor, as of this frame's list.</summary>
    public Airbase.Runway.RunwayUsage? Hovered =>
        ToolsShown && _hovered is { } end && end.RunwayIndex < _runways.Count ? new Airbase.Runway.RunwayUsage(_runways[end.RunwayIndex], end.Reverse) : null;

    public event System.Action? TargetChanged;

    public Airbase.Runway.RunwayUsage? SelectedRunway =>
        _targeted == null ? null : new Airbase.Runway.RunwayUsage(_targeted, _targetedReverse);

    public void Target(ApproachChoice? end)
    {
        _targeted = end is { } targeted ? _runways[targeted.RunwayIndex] : null;
        _targetedReverse = end is { Reverse: true };
        if (_targeted != null)
        {
            var ship = _targeted.airbase != null && _targeted.airbase.TryGetAttachedUnit(out var unit) && unit != null ? unit.definition?.jsonKey : null;
            _targetedOnShip = ship != null;
            var side = ship == null ? RunwayMapOverlay.ParallelSide(_targeted) : string.Empty;
            _targetedParallelSide = _targetedReverse ? RunwayNames.Mirrored(side) : side;
            _flipped = false;
        }

        Orbit = false;
        Slot = 1;
        TargetChanged?.Invoke();
    }

    public void Hover(ApproachChoice? end) => _hovered = end;

    public void Clear()
    {
        _runways.Clear();
        _lines.Clear();
    }

    public void Add(Airbase.Runway runway)
    {
        _runways.Add(runway);
        _lines.Add(new RunwayLine(Flat(runway.Start), Flat(runway.End), runway.Reversable));
    }

    /// <summary>Once every runway of this refresh is added: drops a target, or a runway in use, whose runway isn't among them.</summary>
    public void DropMissingTarget()
    {
        if (_targeted != null && !_runways.Contains(_targeted))
        {
            _targeted = null;
            TargetChanged?.Invoke();
        }

        foreach (var pair in _inUse)
        {
            if (!_runways.Contains(pair.Value.Runway))
            {
                _missingAirbases.Add(pair.Key);
            }
        }

        foreach (var airbase in _missingAirbases)
        {
            _inUse.Remove(airbase);
        }

        _missingAirbases.Clear();
    }

    private static FlatVector Flat(UnityEngine.Transform transform)
    {
        var global = transform.GlobalPosition();
        return new FlatVector(global.x, global.z);
    }
}
