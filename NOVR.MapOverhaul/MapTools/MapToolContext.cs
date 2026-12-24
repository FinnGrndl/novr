using System.Collections.Generic;
using NoMapOverhaul.MapTools.Circle;
using NoMapOverhaul.Tracking;
using UnityEngine;
using FlatVector = System.Numerics.Vector2;
using WorldVector = System.Numerics.Vector3;

namespace NoMapOverhaul.MapTools;

/// <summary>The game side of <see cref="IMapToolContext"/>: reads the map, the local aircraft, units, and the settings.</summary>
internal sealed class MapToolContext : IMapToolContext, ICircleNames
{
    /// <summary>The same drop as <c>DynamicMap.JumpCameraTo</c>: straight down from 10 km above sea level.</summary>
    private const float RayHeight = 10000f;

    /// <summary>Matches <c>FactionHQ.IsTargetBeingTracked</c>: a tracked enemy stays live for 4 s after its last spot.</summary>
    private const float TrackFreshSeconds = 4f;

    private readonly ModSettings _settings;
    private readonly KnownPositions _known = new();
    private readonly RaycastHit[] _groundHits = new RaycastHit[16];
    private readonly Dictionary<uint, CachedUnit> _frameCache = new();
    private readonly Dictionary<uint, string> _circleUnitNames = new();
    private readonly CircleNames _circleNames = new();
    private bool _frameActive;
    private int _frameToken;
    private DynamicMap? _frameMap;
    private FactionHQ? _frameHq;
    private float _frameTime;

    public MapToolContext(ModSettings settings, ShapeStore shapes)
    {
        _settings = settings;
        Shapes = shapes;
    }

    public ShapeStore Shapes { get; }

    public void UpdateCircleNames(IReadOnlyList<MapShape> received) =>
        _circleNames.Update(Shapes, received, Mathf.Clamp01(_settings.OtherChannelsOpacity.Value));

    public string? CircleName(CircleShape circle, bool cockpit = false)
    {
        var unitId = circle.Center.UnitId;
        if (!_circleUnitNames.TryGetValue(unitId, out var name))
        {
            ResolveUnit(unitId, out _, out var hasKnown);
            if (!hasKnown || !TryGetUnit(unitId, out var unit) || unit.definition == null)
            {
                return null;
            }

            name = CircleRanges.ShortUnitName(unit.definition.unitName ?? "Unit");
            _circleUnitNames.Add(unitId, name);
        }

        return _circleNames.IsLargest(circle, cockpit) ? name : null;
    }

    /// <summary>
    /// Caches map, HQ, time, and per-unit tracking resolutions for one <see cref="MapToolHost.Update"/> pass so a unit
    /// referenced by received visibility, 3D HUD labels, anchor movement checks, and map drawing is looked up once.
    /// </summary>
    public void BeginFrame(DynamicMap map)
    {
        if (_frameCache.Count > 1024)
        {
            _frameCache.Clear();
        }

        _frameToken++;
        _frameMap = map;
        _frameHq = map.HQ;
        _frameTime = Time.timeSinceLevelLoad;
        _frameActive = true;
    }

    public void EndFrame()
    {
        _frameActive = false;
        _frameMap = null;
        _frameHq = null;
    }

    /// <summary>
    /// The colour setting with any alpha but zero. An invisible drawing would still draw its label plates, the eraser
    /// skips it, and the wire format refuses it, so a zero alpha draws opaque instead.
    /// </summary>
    public ShapeColor Color
    {
        get
        {
            var color = _settings.MapToolColor.Value.ToShapeColor();
            return color.A == 0 ? new ShapeColor(color.R, color.G, color.B) : color;
        }
    }

    public DistanceUnit Units =>
        NavFormat.Resolve(_settings.MapToolUnits.Value, PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric);

    public float TextSize => _settings.MapToolTextSize.Value;

    public float LineWidth => _settings.MapToolLineWidth.Value;

    /// <summary>Map units are meters times <c>mapDisplayFactor</c>; the game sizes its icons by the inverse map scale in map units.</summary>
    public float MetersPerIconUnit
    {
        get
        {
            var map = _frameActive ? _frameMap : SceneSingleton<DynamicMap>.i;
            return map == null || map.mapDisplayFactor <= 0f ? 1f : 1f / (map.mapDisplayFactor * map.mapImage.transform.localScale.x);
        }
    }

    public MapPoint? OwnAircraft
    {
        get
        {
            var hud = SceneSingleton<CombatHUD>.i;
            var aircraft = hud != null ? hud.aircraft : null;
            if (aircraft == null || aircraft.disabled)
            {
                return null;
            }

            var global = aircraft.GlobalPosition();
            return new MapPoint(new FlatVector(global.x, global.z), aircraft.persistentID.Id);
        }
    }

    public bool TryResolve(MapPoint point, out FlatVector position)
    {
        var found = TryResolveWorld(point, out var world);
        position = new FlatVector(world.X, world.Z);
        return found;
    }

    public bool TryResolveWorld(MapPoint point, out WorldVector position)
    {
        if (!point.IsAnchored)
        {
            position = new WorldVector(point.Position.X, 0f, point.Position.Y);
            return true;
        }

        var live = ResolveUnit(point.UnitId, out position, out var hasKnown);
        if (!hasKnown)
        {
            position = new WorldVector(point.Position.X, 0f, point.Position.Y);
        }

        return live;
    }

    public float GroundElevation(FlatVector position)
    {
        var sea = new GlobalPosition(position.X, 0f, position.Y).ToLocalPosition();
        var count = Physics.RaycastNonAlloc(sea + Vector3.up * RayHeight, Vector3.down, _groundHits, RayHeight, PhysicsLayers.Everything,
            QueryTriggerInteraction.Ignore);
        var top = float.NegativeInfinity;
        for (var i = 0; i < count; i++)
        {
            var hit = _groundHits[i];
            if (hit.point.y > top && hit.collider.GetComponentInParent<Unit>() == null)
            {
                top = hit.point.y;
            }
        }

        return float.IsNegativeInfinity(top) ? 0f : top - Datum.LocalSeaY;
    }

    /// <summary>
    /// A remote anchor needs a position from the recipient's own faction, live or last known, and then draws like a
    /// local one, reading <c>lost</c> once the track goes stale. A unit the faction never knew has no position to draw
    /// at, since the sender's isn't sent, and a spectator has no faction to know it.
    /// </summary>
    public bool KnowsSharedUnit(uint unitId)
    {
        var hq = _frameActive ? _frameHq : SceneSingleton<DynamicMap>.i is { } map ? map.HQ : null;
        if (hq == null) return false;
        ResolveUnit(unitId, out _, out var hasKnown);
        return hasKnown;
    }

    /// <summary>Units from a mission that ended are gone; the next mission reuses ids.</summary>
    public void ForgetUnits()
    {
        _known.Forget();
        _frameCache.Clear();
        _circleUnitNames.Clear();
    }

    private bool ResolveUnit(uint unitId, out WorldVector position, out bool hasKnown)
    {
        if (_frameActive && _frameCache.TryGetValue(unitId, out var cached) && cached.Token == _frameToken)
        {
            position = cached.Position;
            hasKnown = cached.HasKnown;
            return cached.Live;
        }

        var hq = _frameActive ? _frameHq : SceneSingleton<DynamicMap>.i is { } map ? map.HQ : null;
        var now = _frameActive ? _frameTime : Time.timeSinceLevelLoad;
        var state = Locate(unitId, hq, now, out var global);
        hasKnown = _known.TryResolve(unitId, state, new WorldVector(global.x, global.y, global.z), out position);
        var live = state == TrackState.Live;
        if (_frameActive)
        {
            _frameCache[unitId] = new CachedUnit(_frameToken, live, hasKnown, position);
        }

        return live;
    }

    /// <summary>
    /// What the player's side knows, read the way the game shows it. With no faction the map shows every unit where it
    /// is (<c>UnitMapIcon.UpdateIcon</c>). Otherwise the position is the faction's (<c>FactionHQ.TryGetKnownPosition</c>):
    /// a friendly's own, a tracked enemy's live while spotted in the last 4 s (<c>IsTargetBeingTracked</c>) and frozen
    /// after. Reading <c>trackingDatabase</c> directly avoids doing two dictionary lookups per enemy.
    /// </summary>
    private static TrackState Locate(uint unitId, FactionHQ? hq, float timeSinceLevelLoad, out GlobalPosition position)
    {
        position = default;
        if (!TryGetUnit(unitId, out var unit))
        {
            return TrackState.Unknown;
        }

        if (hq == null || unit.NetworkHQ == hq)
        {
            position = unit.GlobalPosition();
            return TrackState.Live;
        }

        if (!hq.trackingDatabase.TryGetValue(unit.persistentID, out var tracking) || tracking == null)
        {
            return TrackState.Unknown;
        }

        position = tracking.GetPosition();
        return timeSinceLevelLoad - tracking.lastSpottedTime > TrackFreshSeconds ? TrackState.Stale : TrackState.Live;
    }

    /// <summary>
    /// The unit while it's in the game: registered, not destroyed, and not disabled. A unit leaves as the game sets
    /// <c>Unit.disabled</c> (on the host and, through its sync, on every client) or destroys it, and either way raises
    /// <c>Unit.onDisableUnit</c>, which takes its map icon away (<c>UnitMapIcon_OnUnitDisabled</c>) and its track
    /// (<c>FactionHQ.DeregisterTrackedUnit</c>).
    /// </summary>
    private static bool TryGetUnit(uint unitId, out Unit unit) =>
        UnitRegistry.TryGetUnit(new PersistentID { Id = unitId }, out unit) && unit != null && !unit.disabled;

    private readonly struct CachedUnit
    {
        public readonly int Token;
        public readonly bool Live;
        public readonly bool HasKnown;
        public readonly WorldVector Position;

        public CachedUnit(int token, bool live, bool hasKnown, WorldVector position)
        {
            Token = token;
            Live = live;
            HasKnown = hasKnown;
            Position = position;
        }
    }
}
