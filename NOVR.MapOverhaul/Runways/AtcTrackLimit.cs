using System;
using System.Collections.Generic;
using NoMapOverhaul.MapTools;
using FlatVector = System.Numerics.Vector2;

namespace NoMapOverhaul.Runways;

/// <summary>What puts one aircraft's automatic track ahead of another's, first to last. The nearest comes first within each.</summary>
internal enum AtcPriority
{
    OnFinal,
    Airborne,
    OnGround,
}

/// <summary>
/// Which aircraft keep an automatic ATC track when more could have one than Most tracks allows: those on final first,
/// then others in the air, then those on the ground, each by distance to the nearest friendly airbase. Any change to the tracks redraws every drawing on the map, so the
/// choice is made once a second, a tracked aircraft gives its place up only to one clearly nearer, and the tracks stay
/// in the game's order whatever their rank. Up to the limit it does nothing.
/// </summary>
internal sealed class AtcTrackLimit
{
    /// <summary>How often the choice is made again while over the limit. An aircraft just in range waits at most this long.</summary>
    public const float ChoiceSeconds = 1f;

    /// <summary>One nautical mile: how much nearer an untracked aircraft has to be than a tracked one to take its place.</summary>
    public const float SlackMeters = 1852f;

    /// <summary>A tracked aircraft that strays off final or touches down keeps its earlier priority for this long.</summary>
    public const float PriorityHoldSeconds = 10f;

    private static readonly Comparison<Candidate> ByRank = (a, b) =>
        a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) :
        a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Index.CompareTo(b.Index);

    /// <summary>The aircraft chosen while over the limit, by unit ID, with the priority each holds and when it last had it. Empty up to the limit.</summary>
    private readonly Dictionary<uint, (AtcPriority Priority, float At)> _chosen = new();
    private readonly List<Candidate> _ranked = new();
    private int _limit;
    private float _nextChoice;

    /// <summary>True when every aircraft in range is wanted for <see cref="Choose"/>. In between, only those that <see cref="IsChosen"/> are.</summary>
    public bool ChoiceDue(int limit, float now) => _chosen.Count == 0 || limit != _limit || now >= _nextChoice;

    public bool IsChosen(uint unitId) => _chosen.ContainsKey(unitId);

    public void Reset() => _chosen.Clear();

    /// <summary>Cuts <paramref name="tracks"/>, every aircraft in range, down to <paramref name="limit"/>, keeping their order.</summary>
    /// <param name="priorityOf">The priority of the aircraft at an index in <paramref name="tracks"/>, asked only over the limit.</param>
    public void Choose(List<(uint UnitId, FlatVector Position, ShapeColor Color)> tracks, IReadOnlyList<FlatVector> airbases, int limit, float now,
        Func<int, AtcPriority> priorityOf)
    {
        if (tracks.Count <= limit)
        {
            _chosen.Clear();
            return;
        }

        _ranked.Clear();
        for (var i = 0; i < tracks.Count; i++)
        {
            var distance = AtcView.NearestAirbase(tracks[i].Position, airbases) is { } nearest
                ? FlatVector.Distance(tracks[i].Position, airbases[nearest])
                : float.MaxValue;
            var priority = priorityOf(i);
            var at = now;
            if (_chosen.TryGetValue(tracks[i].UnitId, out var held))
            {
                distance -= SlackMeters;
                if (held.Priority < priority && now - held.At < PriorityHoldSeconds)
                {
                    (priority, at) = held;
                }
            }

            _ranked.Add(new Candidate(i, distance, priority, at));
        }

        _ranked.Sort(ByRank);
        _chosen.Clear();
        for (var i = 0; i < limit; i++)
        {
            _chosen[tracks[_ranked[i].Index].UnitId] = (_ranked[i].Priority, _ranked[i].At);
        }

        var kept = 0;
        for (var i = 0; i < tracks.Count; i++)
        {
            if (_chosen.ContainsKey(tracks[i].UnitId))
            {
                tracks[kept++] = tracks[i];
            }
        }

        tracks.RemoveRange(kept, tracks.Count - kept);
        _limit = limit;
        _nextChoice = now + ChoiceSeconds;
    }

    private readonly struct Candidate
    {
        public Candidate(int index, float distance, AtcPriority priority, float at)
        {
            Index = index;
            Distance = distance;
            Priority = priority;
            At = at;
        }

        public int Index { get; }
        public float Distance { get; }
        public AtcPriority Priority { get; }
        public float At { get; }
    }
}
