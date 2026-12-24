using System.Collections.Generic;

namespace NoMapOverhaul.MapTools.Waypoint;

/// <summary>
/// Which teammate's shared route the Waypoint tool flies while the player has none of their own: the one sent or
/// changed last, so a lead who replans takes the flight with them. A route that only repeats in a heartbeat keeps its
/// object (<see cref="NoMapOverhaul.Sharing.ReceivedDrawings"/>), so it doesn't count as changed. Blocked teammates'
/// drawings never reach the received list, so their routes are never picked.
/// </summary>
public sealed class TeammateRoutes
{
    private HashSet<WaypointRoute> _seen = new();
    private HashSet<WaypointRoute> _next = new();

    public WaypointRoute? Current { get; private set; }

    /// <summary>Call when the received drawings on the map change; they hold every teammate's route in arrival order.</summary>
    public void Update(IReadOnlyList<MapShape> received)
    {
        WaypointRoute? changed = null, same = null, last = null;
        _next.Clear();
        for (var i = 0; i < received.Count; i++)
        {
            if (received[i] is not WaypointRoute route)
            {
                continue;
            }

            _next.Add(route);
            last = route;
            if (!_seen.Contains(route))
            {
                changed = route;
            }

            if (Current != null && route.Id == Current.Id)
            {
                same = route;
            }
        }

        Current = changed ?? same ?? last;
        (_seen, _next) = (_next, _seen);
    }
}
