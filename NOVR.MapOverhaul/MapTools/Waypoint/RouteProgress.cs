using System;
using System.Collections.Generic;
using System.Numerics;
using Flight = (object? ReceivedIdentity, int Next, bool SeenAhead);

namespace NoMapOverhaul.MapTools.Waypoint;

/// <summary>
/// Which waypoint of the store's route is next. Flying the route isn't a drawing change, so it stays out of the
/// store's history: undo takes back waypoints, never progress. Progress belongs to a route by id, which a
/// <see cref="ShapeStore.Replace"/> keeps, so it survives adding waypoints and undoing an erase, and a new route
/// starts from its first waypoint. An older route keeps its progress while undo or redo can still bring it back.
/// </summary>
public sealed class RouteProgress
{
    /// <summary>Local routes last through undo. Each reusable negative drawing ID holds progress for just its last received route.</summary>
    private readonly Dictionary<int, Flight> _others = new();
    private readonly List<int> _gone = new();
    private int _storeVersion = -1;
    private WaypointRoute? _teammate;
    private int _routeId;
    private object? _receivedIdentity;

    /// <summary>
    /// Whether the next waypoint has been ahead of the aircraft since it became next. Only then can it count as passed:
    /// after a restart or skip, a waypoint already behind would otherwise be passed at once, and the route would run
    /// through every waypoint behind the aircraft in as many frames.
    /// </summary>
    private bool _seenAhead;

    /// <summary>
    /// The route in the store, or else the teammate's route passed to <see cref="Refresh"/>; null when there is neither
    /// (never drawn, erased, undone, or cleared).
    /// </summary>
    public WaypointRoute? Route { get; private set; }

    /// <summary>Index of the waypoint to fly to next; the route's count once every waypoint is flown.</summary>
    public int Next { get; private set; }

    public bool HasNext => Route != null && Next < Route.Count;

    /// <summary>
    /// A waypoint counts as reached within <paramref name="reach"/> meters, or once it's behind the aircraft and within
    /// <paramref name="passed"/> meters, so a wide miss still moves the route on. Horizontal distances only.
    /// Adapted from NOAutopilot's waypoint sequencing (MIT, (c) 2026 qwerty1423 and NOAutopilot contributors; see
    /// THIRD_PARTY_NOTICES.md), which tests "behind" against the aircraft's nose the same way.
    /// </summary>
    public static bool IsReached(Vector2 aircraft, Vector2 forward, Vector2 waypoint, float reach, float passed)
    {
        var offset = waypoint - aircraft;
        var distanceSquared = offset.LengthSquared();
        var behind = Vector2.Dot(forward, offset) < 0f;
        return distanceSquared < reach * reach || (behind && distanceSquared < passed * passed);
    }

    /// <summary>
    /// Finds the route again after any store change. Cheap when nothing changed, so call it before each use. The
    /// player's own route comes first, then <paramref name="teammate"/>'s, whose progress is kept by its id the same way.
    /// </summary>
    public void Refresh(ShapeStore store, WaypointRoute? teammate = null)
    {
        if (store.Version == _storeVersion && ReferenceEquals(teammate, _teammate))
        {
            return;
        }

        _storeVersion = store.Version;
        _teammate = teammate;
        Route = Find(store) ?? teammate;
        if (Route == null)
        {
            return; // keep the progress for an undo that brings the route back
        }

        if (Route.Id != _routeId || Route.ReceivedIdentity != _receivedIdentity)
        {
            if (_routeId != 0)
            {
                _others[_routeId] = (_receivedIdentity, Next, _seenAhead);
            }

            _routeId = Route.Id;
            _receivedIdentity = Route.ReceivedIdentity;
            (Next, _seenAhead) = _others.Remove(_routeId, out var kept) && kept.ReceivedIdentity == _receivedIdentity
                ? (kept.Next, kept.SeenAhead) : (0, false);
            ForgetGone(store);
        }

        if (Next >= Route.Count)
        {
            // Undo took the next waypoint away, so whatever is next once a waypoint is added or redone hasn't been seen ahead.
            Next = Route.Count;
            _seenAhead = false;
        }
    }

    /// <summary>Moves on past the next waypoint if the aircraft has reached it. At most one waypoint per call.</summary>
    public bool Advance(IMapView view, Vector2 aircraft, Vector2 forward, float reach, float passed)
    {
        if (!HasNext)
        {
            return false;
        }

        view.TryResolve(Route![Next].Point, out var waypoint);
        _seenAhead |= Vector2.Dot(forward, waypoint - aircraft) >= 0f;
        if (!IsReached(aircraft, forward, waypoint, reach, _seenAhead ? passed : 0f))
        {
            return false;
        }

        Next++;
        _seenAhead = false;
        return true;
    }

    /// <summary>
    /// The route <paramref name="before"/>, or a later route under its id, lost the waypoints <paramref name="dropped"/>
    /// picks (<see cref="UnitDeath"/>), so its progress keeps the same remaining waypoint next, whether it's the route
    /// on the map or one an undo can bring back: each dropped waypoint before it moves it up a place, and a dropped
    /// next waypoint passes to the one after it, which hasn't been seen ahead yet. A flown route stays flown. Pass the
    /// longest copy the history held, since adding a waypoint only appends.
    /// </summary>
    public void DropWaypoints(WaypointRoute before, Func<MapPoint, bool> dropped)
    {
        if (before.Id == _routeId)
        {
            (Next, _seenAhead) = Remap(before, Next, _seenAhead, dropped);
        }
        else if (_others.TryGetValue(before.Id, out var kept))
        {
            var (next, seenAhead) = Remap(before, kept.Next, kept.SeenAhead, dropped);
            _others[before.Id] = (kept.ReceivedIdentity, next, seenAhead);
        }
    }

    private static (int Next, bool SeenAhead) Remap(WaypointRoute before, int next, bool seenAhead, Func<MapPoint, bool> dropped)
    {
        var kept = 0;
        for (var i = 0; i < next && i < before.Count; i++)
        {
            if (!dropped(before[i].Point))
            {
                kept++;
            }
        }

        return (kept, seenAhead && !(next < before.Count && dropped(before[next].Point)));
    }

    public void Skip()
    {
        if (HasNext)
        {
            Next++;
            _seenAhead = false;
        }
    }

    public void Restart()
    {
        Next = 0;
        _seenAhead = false;
    }

    /// <summary>Everything flown so far, for <see cref="Restore"/> after the perf test has swapped its own route in.</summary>
    public Saved Save() => new(_routeId, (_receivedIdentity, Next, _seenAhead), new Dictionary<int, Flight>(_others));

    /// <summary>Puts back a <see cref="Save"/>. The route is found again on the next <see cref="Refresh"/>.</summary>
    public void Restore(Saved saved)
    {
        _routeId = saved.RouteId;
        (_receivedIdentity, Next, _seenAhead) = saved.Current;
        _others.Clear();
        foreach (var pair in saved.Others)
        {
            _others.Add(pair.Key, pair.Value);
        }

        _storeVersion = -1;
        Route = null;
    }

    public sealed class Saved
    {
        internal Saved(int routeId, Flight current, Dictionary<int, Flight> others)
        {
            RouteId = routeId;
            Current = current;
            Others = others;
        }

        internal int RouteId { get; }
        internal Flight Current { get; }
        internal Dictionary<int, Flight> Others { get; }
    }

    /// <summary>A new mission: the old route's id means nothing now.</summary>
    public void Forget()
    {
        _storeVersion = -1;
        _routeId = 0;
        _receivedIdentity = null;
        _others.Clear();
        Route = null;
        Next = 0;
        _seenAhead = false;
    }

    private void ForgetGone(ShapeStore store)
    {
        _gone.Clear();
        foreach (var id in _others.Keys)
        {
            if (id > 0 && !store.InHistory(id))
            {
                _gone.Add(id);
            }
        }

        foreach (var id in _gone)
        {
            _others.Remove(id);
        }
    }

    /// <summary>The topmost route. The tool only starts a route when there is none, so there is at most one.</summary>
    private static WaypointRoute? Find(ShapeStore store)
    {
        var shapes = store.Shapes;
        for (var i = shapes.Count - 1; i >= 0; i--)
        {
            if (shapes[i] is WaypointRoute route)
            {
                return route;
            }
        }

        return null;
    }
}
