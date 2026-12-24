using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace NoMapOverhaul.MapTools.Track;

/// <summary>The game side of the Track tool: which aircraft may be tracked, what is known about them, and the settings.</summary>
public interface ITrackSource
{
    /// <summary>Seconds of game time, for the data blocks' refresh and the climb trend.</summary>
    float Time { get; }

    /// <summary>The most tracks at once: the MaxTracks setting.</summary>
    int MaxTracks { get; }

    /// <summary>Whether data blocks also show in the 3D view: the ShowInHud setting.</summary>
    bool ShowInHud { get; }

    /// <summary>The aircraft formation info is showing on, or 0. Its block in the 3D view leaves out what formation info already shows.</summary>
    uint FormationUnitId { get; }

    /// <summary>
    /// Whether the aircraft may be tracked now, the check <see cref="TryRead"/> makes before it reads anything. Read
    /// for every track every frame, so it reads no telemetry.
    /// </summary>
    bool CanTrack(uint unitId);

    /// <summary>
    /// The aircraft while it may be tracked: an aircraft whose speed, altitude and heading the game's own map tooltip
    /// shows, so one on the player's side, an enemy while the side's fix on it is accurate, or any aircraft while the
    /// player has no side. False for anything else, an enemy whose fix is lost included. It reads the telemetry the
    /// block shows, so the tool calls it only on the frames that rebuild one.
    /// </summary>
    bool TryRead(uint unitId, out AircraftReading reading);

    /// <summary>
    /// The block's third line: the map grid square at this global position, named the way the game's own map names
    /// it, such as "Jh122", or null off the grid.
    /// </summary>
    string? GridSquare(Vector3 position);

    /// <summary>
    /// The runway end or carrier deck the aircraft's runway line ranges to, or null for no line: the end the local
    /// player has targeted with the Runway tool for a player's aircraft, and none for an AI aircraft.
    /// </summary>
    RunwayEnd? BlockRunway(uint unitId);

    /// <summary>The emergency the aircraft's pilot sent, or <see cref="Emergency.None"/>. Read from no aircraft directly.</summary>
    Emergency BlockEmergency(uint unitId);

    /// <summary>Writes a line to the mod's log: each track placed, dropped, lost, or received, for checking sharing.</summary>
    void Log(string message);
}

/// <summary>
/// Air traffic control tracks: click an aircraft to put a <see cref="TrackMark"/> on it, a ring round its icon and a
/// data block beside it on a leader, and click it again to drop the track. The block follows the aircraft and
/// refreshes once a second, like a radar sweep (see <see cref="TrackBlock"/>). A track is a drawing, so it shares,
/// erases, and undoes like one; a teammate's track gets its block from this player's own game through
/// <see cref="FollowReceived"/>. Each aircraft shows one block: the player's own track first, then the first
/// teammate's. A track goes when its aircraft dies, lands and despawns, leaves the player's side, or, for an enemy,
/// when the side's accurate fix on it is lost.
/// </summary>
public sealed class TrackTool : MapTool
{
    /// <summary>Every data block is rebuilt together at each whole <c>RefreshSeconds</c> of the source's clock, so all blocks change in the same map refresh.</summary>
    public const float RefreshSeconds = 1f;

    private const string IdleStatus = "Click an aircraft to track it. Click it again to drop it.";
    private const string NotTrackableStatus = "Only friendly aircraft, or enemies with an accurate fix, can be tracked.";
    private const string FullStatus = "Track limit reached. Click a tracked aircraft to drop it.";

    private readonly ITrackSource _source;

    /// <summary>The aircraft given a block this frame, so a second track on one aircraft stays hidden.</summary>
    private readonly HashSet<uint> _shown = new();

    private string _status = IdleStatus;
    private bool _warning;
    private string _counter = string.Empty;
    private (int Count, int Max) _counterKey = (-1, -1);

    public TrackTool(IMapToolContext context, ITrackSource source)
        : base(context)
    {
        _source = source;
    }

    public override string Name => "Track";

    public override bool SnapsToUnits => true;

    public override string Status => _status;

    public override bool Warning => _warning;

    /// <summary>"3/32": this player's tracks out of the most allowed. Teammates' tracks don't count.</summary>
    public override string Counter
    {
        get
        {
            var key = (Count: Count(), Max: _source.MaxTracks);
            if (key != _counterKey)
            {
                _counterKey = key;
                _counter = key.Count.ToString(CultureInfo.InvariantCulture) + "/" + key.Max.ToString(CultureInfo.InvariantCulture);
            }

            return _counter;
        }
    }

    public override void OnActivate() => SetStatus(IdleStatus, warning: false);

    public override void OnClick(MapPointer pointer)
    {
        if ((pointer.Aircraft ?? pointer.Unit) is not { } unit)
        {
            SetStatus(IdleStatus, warning: false);
            return;
        }

        if (Find(unit.UnitId) is { } tracked)
        {
            Context.Shapes.Remove(tracked);
            _source.Log($"Track dropped on unit {unit.UnitId}.");
            SetStatus(IdleStatus, warning: false);
            return;
        }

        if (!_source.TryRead(unit.UnitId, out var reading))
        {
            SetStatus(NotTrackableStatus, warning: true);
            return;
        }

        var mark = new TrackMark(unit, Context.Color);
        Refresh(mark, reading, _source.Time);
        if (Count() >= _source.MaxTracks || !Context.Shapes.Add(mark))
        {
            SetStatus(FullStatus, warning: true);
            return;
        }

        _source.Log($"Track placed on unit {unit.UnitId} ({reading.TypeName}) on channel '{mark.Channel}'.");
        SetStatus(IdleStatus, warning: false);
    }

    /// <summary>
    /// Every frame, map open or not, before teammates' tracks: forgets this player's tracks whose aircraft can no
    /// longer be tracked, and rebuilds every data block together at each whole <see cref="RefreshSeconds"/> of the
    /// source's clock or when the units changed, so all blocks change in the same map refresh. Each frame reads only
    /// what decides that and where the aircraft is drawn; the block's telemetry is read on the frames that rebuild it.
    /// No allocations unless a block is rebuilt.
    /// </summary>
    public override void OnFrame(IWorldLabels? labels)
    {
        _shown.Clear();
        var now = _source.Time;
        var shapes = Context.Shapes.Shapes; // Forget replaces the store's lists and leaves this one as it was
        for (var i = 0; i < shapes.Count; i++)
        {
            if (shapes[i] is not TrackMark mark)
            {
                continue;
            }

            if (!Follow(mark, labels, now))
            {
                Context.Shapes.Forget(mark);
                _source.Log($"Track on unit {mark.At.UnitId} lost: the aircraft is gone, off your side, or its fix is lost.");
            }
        }
    }

    /// <summary>
    /// A teammate's track, after <see cref="OnFrame"/>: its block is rebuilt from this player's own game. It hides
    /// while the aircraft can't be read here, or while another track already shows a block on the aircraft; the
    /// owner's game forgets it once the aircraft is gone.
    /// </summary>
    public void FollowReceived(TrackMark mark, IWorldLabels? labels)
    {
        var shown = mark.Text.Length > 0;
        if (_shown.Contains(mark.At.UnitId) || !Follow(mark, labels, _source.Time))
        {
            mark.Lose();
            if (shown)
            {
                _source.Log(mark.IsAutomatic
                    ? $"ATC track on unit {mark.At.UnitId} hidden."
                    : $"Teammate's track on unit {mark.At.UnitId} hidden.");
            }

            return;
        }

        if (!shown)
        {
            _source.Log(mark.IsAutomatic
                ? $"ATC track on unit {mark.At.UnitId} shown."
                : $"Teammate's track on unit {mark.At.UnitId} shown on channel '{mark.Channel}'.");
        }
    }

    /// <summary>
    /// Adds the block to the aircraft for this frame, rebuilt when its refresh is due. False while the aircraft can't
    /// be tracked here, which leaves the caller to forget this player's track or hide a teammate's.
    /// </summary>
    private bool Follow(TrackMark mark, IWorldLabels? labels, float now)
    {
        var unitId = mark.At.UnitId;
        var due = MathF.Floor(now / RefreshSeconds) != MathF.Floor(mark.RefreshedAt / RefreshSeconds) || now < mark.RefreshedAt ||
            Context.Units != mark.Units;
        AircraftReading reading = default;
        if (due ? !_source.TryRead(unitId, out reading) : !_source.CanTrack(unitId))
        {
            return false;
        }

        if (!_shown.Add(unitId))
        {
            mark.Lose();
            return true;
        }

        if (due)
        {
            Refresh(mark, reading, now);
        }

        if (labels != null && _source.ShowInHud)
        {
            mark.AddWorldLabel(Context, labels, _source.FormationUnitId == unitId);
        }

        return true;
    }

    /// <summary>
    /// Rebuilds the block. Its grid square and runway line are where the map shows the aircraft, so an enemy whose fix
    /// holds after the side lost sight of it doesn't give away where it is now.
    /// </summary>
    private void Refresh(TrackMark mark, in AircraftReading reading, float now)
    {
        Context.TryResolveWorld(mark.At, out var shown);
        var square = _source.GridSquare(shown);
        var end = _source.BlockRunway(mark.At.UnitId);
        var runway = end is { } picked ? TrackBlock.RunwayLine(picked, shown, Context.Units) : null;
        var emergency = _source.BlockEmergency(mark.At.UnitId);
        var line = EmergencyRules.BlockLine(emergency);
        mark.Refresh(reading, now, Context.Units, Lines(line, Lines(square, runway)), end is { OffNorm: true },
            end?.GlideDeviation, emergency);
    }

    private static string? Lines(string? first, string? second) => first == null ? second : second == null ? first : first + "\n" + second;

    private TrackMark? Find(uint unitId)
    {
        var shapes = Context.Shapes.Shapes;
        for (var i = 0; i < shapes.Count; i++)
        {
            if (shapes[i] is TrackMark mark && mark.At.UnitId == unitId)
            {
                return mark;
            }
        }

        return null;
    }

    private int Count()
    {
        var shapes = Context.Shapes.Shapes;
        var count = 0;
        for (var i = 0; i < shapes.Count; i++)
        {
            count += shapes[i] is TrackMark ? 1 : 0;
        }

        return count;
    }

    private void SetStatus(string status, bool warning)
    {
        _status = status;
        _warning = warning;
    }
}
