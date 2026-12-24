using System;
using System.Collections.Generic;
using NoMapOverhaul.MapTools.BearingRange;
using NoMapOverhaul.MapTools.Circle;
using NoMapOverhaul.MapTools.Text;
using NoMapOverhaul.MapTools.Waypoint;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// What a destroyed unit takes with it: every bearing and range arrow with either end on it, every circle centred on
/// it, every note on it, and every route waypoint on it, the route joining up around the gap and going once no
/// waypoint is left. A unit that only leaves (a returned sortie, a player who disconnects) or drops out of sight
/// takes nothing, and its drawings read <c>lost</c> as before.
/// </summary>
public static class UnitDeath
{
    /// <summary>
    /// Takes the unit's drawings out of the store and every undo and redo step (<see cref="ShapeStore.RewriteAll"/>),
    /// then moves <paramref name="progress"/> on every route that lost a waypoint, on the map or in the history, so the
    /// same remaining waypoint stays next. A route rewritten to the
    /// waypoints an older step already held reuses that step's copy, so the two steps merge and no undo is left doing
    /// nothing. Returns how many drawings changed.
    /// </summary>
    public static int ForgetDrawings(ShapeStore store, RouteProgress? progress, uint unitId)
    {
        bool Killed(uint id) => id == unitId;
        bool OnKilled(MapPoint point) => point.IsAnchored && point.UnitId == unitId;
        progress?.Refresh(store);
        var routes = new Dictionary<int, WaypointRoute>();
        var longest = new Dictionary<int, WaypointRoute>();
        var changed = store.RewriteAll(shape =>
        {
            if (shape is not WaypointRoute route)
            {
                return TakesShape(shape, Killed) ? null : shape;
            }

            if (!longest.TryGetValue(route.Id, out var held) || route.Count > held.Count)
            {
                longest[route.Id] = route;
            }

            var kept = route.Without(OnKilled);
            if (kept == null)
            {
                return null;
            }

            if (routes.TryGetValue(route.Id, out var older) && older.SameWaypoints(kept))
            {
                kept = older;
            }

            routes[route.Id] = kept;
            return kept;
        });
        foreach (var route in longest.Values)
        {
            progress?.DropWaypoints(route, OnKilled);
        }

        return changed;
    }

    /// <summary>True for an arrow, circle or note on a killed unit, which goes whole. A route only loses waypoints.</summary>
    public static bool TakesShape(MapShape shape, Func<uint, bool> killed)
    {
        bool On(MapPoint point) => point.IsAnchored && killed(point.UnitId);
        return shape switch
        {
            BearingRangeShape bearing => On(bearing.From) || On(bearing.To),
            CircleShape circle => On(circle.Center),
            TextNote note => On(note.At),
            _ => false,
        };
    }
}
