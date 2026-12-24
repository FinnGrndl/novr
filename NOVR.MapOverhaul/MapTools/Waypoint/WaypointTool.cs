using System.Collections.Generic;
using System.Globalization;
using NoMapOverhaul.Hud;
using FlatVector = System.Numerics.Vector2;
using WorldVector = System.Numerics.Vector3;

namespace NoMapOverhaul.MapTools.Waypoint;

/// <summary>
/// Plans a route: each click on the map adds a numbered waypoint to the end, on the unit under the cursor if there is
/// one. The route shares to the channel it was drawn on, like any drawing, where each teammate without a route of
/// their own flies it (<see cref="TeammateRoutes"/>). While flying, the map joins the
/// aircraft to the next waypoint, and the 3D view labels the next two with distance, bearing and time to go. A waypoint
/// counts as reached by <see cref="RouteProgress.IsReached"/>, and the route moves on.
/// The route never reads NOAutopilot's: that mod plans with right clicks and this tool with left clicks, so each
/// keeps its own route and labels.
/// </summary>
public sealed class WaypointTool : MapTool
{
    /// <summary>Below this radar altitude the aircraft is on the ground, where taxiing past a waypoint shouldn't fly it.</summary>
    private const float AirborneRadarAlt = 1f;

    /// <summary>Waypoints ahead that get a label in the 3D view.</summary>
    private const int LabelledAhead = 2;

    private const string StartStatus = "Click the map to start a route.";
    private const string FlownStatus = "Route flown. Click to add a waypoint, or Restart.";
    private const string FullFlownStatus = "Route flown, and full. Restart, or erase it to plan another.";
    private const string TeammateFlownStatus = "Teammate's route flown. Restart, or click to plan your own.";

    private static readonly IReadOnlyList<string> RouteOptions = new[] { "Skip", "Restart" };

    private readonly ModSettings _settings;
    private readonly RouteProgress _progress = new();
    private readonly TeammateRoutes _teammates = new();
    private readonly WaypointCallout[] _callouts = { new(), new() };
    private WaypointRoute? _overlayRoute;
    private (int Count, int Next, bool Own, bool Local) _statusKey = (-1, -1, false, false);
    private string _status = string.Empty;

    internal WaypointTool(IMapToolContext context, ModSettings settings)
        : base(context)
    {
        _settings = settings;
    }

    public override string Name => "Waypoint";

    public override bool SnapsToUnits => true;

    public override string Status
    {
        get
        {
            Refresh();
            if (_progress.Route is not { } route)
            {
                return Context.Shapes.IsFull ? string.Empty : StartStatus; // the menu explains a full store
            }

            var own = IsOwn(route);
            var key = (route.Count, _progress.Next, own, route.Channel.Length == 0);
            if (key != _statusKey)
            {
                _statusKey = key;
                var next = "WP" + (_progress.Next + 1).ToString(CultureInfo.InvariantCulture) + " of " +
                    route.Count.ToString(CultureInfo.InvariantCulture);
                _status = !own
                    ? _progress.HasNext ? "Flying a teammate's route, next " + next + ". Click to plan your own." : TeammateFlownStatus
                    : _progress.HasNext
                    ? "Next: " + next + (route.IsFull ? ". The route is full."
                        : route.Channel.Length == 0 ? ". Click to add a waypoint."
                        : ". Shared with your channel. Click to add a waypoint.")
                    : route.IsFull ? FullFlownStatus : FlownStatus;
            }

            return _status;
        }
    }

    /// <summary>A full route takes no more clicks.</summary>
    public override bool Warning
    {
        get
        {
            Refresh();
            return _progress.Route is { IsFull: true } route && IsOwn(route);
        }
    }

    public override IReadOnlyList<string> Options => RouteOptions;

    public override void OnMissionStart() => _progress.Forget();

    /// <summary>The route flown so far, which the perf test sets aside with the drawings and puts back after.</summary>
    public RouteProgress Progress => _progress;

    /// <summary>The teammates' drawings shown on the map changed.</summary>
    public void OnReceivedChanged(IReadOnlyList<MapShape> received) => _teammates.Update(received);

    public override void OnOption(int index)
    {
        if (index == 0)
        {
            _progress.Skip();
        }
        else
        {
            _progress.Restart();
        }
    }

    /// <summary>Adds to the player's own route, or starts one, which then flies in place of a teammate's.</summary>
    public override void OnClick(MapPointer pointer)
    {
        Refresh();
        var own = _progress.Route is { } flown && IsOwn(flown) ? flown : null;
        if (own is { IsFull: true })
        {
            return;
        }

        var point = pointer.Point;
        if (point.IsAnchored && point.UnitId == Context.OwnAircraft?.UnitId)
        {
            point = new MapPoint(pointer.Position); // a waypoint riding on the aircraft would be reached at once
        }

        var waypoint = new RouteWaypoint(point, point.IsAnchored ? 0f : Context.GroundElevation(point.Position));
        if (own != null)
        {
            Context.Shapes.Replace(own, own.With(waypoint));
        }
        else
        {
            Context.Shapes.Add(new WaypointRoute(Context.Color, waypoint));
        }
    }

    /// <summary>The leg being flown, from the aircraft to the next waypoint.</summary>
    public override string? OverlayChannel
    {
        get
        {
            Refresh();
            return _progress.Route?.Channel;
        }
    }

    public override void DrawOverlay(IMapCanvas canvas)
    {
        Refresh();
        if (_progress.Route is not { } route || !_progress.HasNext || canvas.OwnAircraft is not { } aircraft)
        {
            return;
        }

        canvas.TryResolve(route[_progress.Next].Point, out var next);
        canvas.Line(aircraft.Position, next, route.Color);
    }

    public override void OnFrame(IWorldLabels? labels)
    {
        Refresh();
        if (_progress.Route is not { } route || !TryGetFlight(out var aircraft, out var forward, out var velocity, out var airborne))
        {
            return;
        }

        if (airborne)
        {
            _progress.Advance(Context, aircraft, forward, _settings.MapToolWaypointReachKm.Value * 1000f,
                _settings.MapToolWaypointPassedKm.Value * 1000f);
        }

        if (labels == null)
        {
            return;
        }

        var closing = false;
        var along = 0f;
        var from = aircraft;
        for (var i = 0; i < LabelledAhead && _progress.Next + i < route.Count; i++)
        {
            var waypoint = route[_progress.Next + i];
            var found = WorldPosition(waypoint, out var position);
            var at = new FlatVector(position.X, position.Z);
            closing |= i == 0 && FlatVector.Dot(velocity, at - aircraft) > 0f;
            along += FlatVector.Distance(from, at);
            from = at;
            var seconds = closing ? FormationReadout.EtaSeconds(along, velocity.Length()) : null;
            var text = _callouts[i].Text(_progress.Next + i + 1, aircraft, at, Context.Units, !found, seconds);
            labels.Add(position, text, route.Color);
        }
    }

    /// <summary>
    /// A teammate's route flies only while the player has none and the setting allows it. A route that arrives or goes
    /// without a change to the player's own drawings still redraws the guide line.
    /// </summary>
    private void Refresh()
    {
        _progress.Refresh(Context.Shapes, _settings.MapToolTeammateRoutes.Value ? _teammates.Current : null);
        if (!ReferenceEquals(_progress.Route, _overlayRoute))
        {
            _overlayRoute = _progress.Route;
            InvalidateOverlay();
        }
    }

    /// <summary>The store's IDs count up from 1; a teammate's drawing gets one below zero (ReceivedDrawings).</summary>
    private static bool IsOwn(WaypointRoute route) => route.Id > 0;

    /// <summary>
    /// A fixed waypoint's ground height was found when it was placed; a unit's known altitude comes with its position.
    /// False for a waypoint on a lost unit.
    /// </summary>
    private bool WorldPosition(RouteWaypoint waypoint, out WorldVector position)
    {
        var point = waypoint.Point;
        if (point.IsAnchored)
        {
            return Context.TryResolveWorld(point, out position);
        }

        position = new WorldVector(point.Position.X, waypoint.Elevation, point.Position.Y);
        return true;
    }

    private static bool TryGetFlight(out FlatVector position, out FlatVector forward, out FlatVector velocity, out bool airborne)
    {
        var hud = SceneSingleton<CombatHUD>.i;
        var aircraft = hud != null ? hud.aircraft : null;
        if (aircraft == null || aircraft.disabled)
        {
            position = forward = velocity = default;
            airborne = false;
            return false;
        }

        var global = aircraft.GlobalPosition();
        var nose = aircraft.transform.forward;
        var moving = aircraft.rb.linearVelocity;
        position = new FlatVector(global.x, global.z);
        forward = new FlatVector(nose.x, nose.z);
        velocity = new FlatVector(moving.x, moving.z);
        airborne = aircraft.radarAlt >= AirborneRadarAlt;
        return true;
    }
}
