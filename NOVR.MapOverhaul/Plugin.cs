using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NoMapOverhaul.Airbases;
using NoMapOverhaul.Diagnostics;
using NoMapOverhaul.Drawing;
using NoMapOverhaul.Hud;
using NoMapOverhaul.MapTools;
using NoMapOverhaul.MapTools.Runway;
using NoMapOverhaul.MapTools.Track;
using NoMapOverhaul.Runways;
using NoMapOverhaul.Sharing;
using NoMapOverhaul.Wind;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using FlatVector = System.Numerics.Vector2;

namespace NoMapOverhaul;

/// <summary>
/// Client-side HUD, map additions, and bounded team drawing sharing. The Steam transport ownership patch
/// keeps drawing connection callbacks out of the game's Mirage connections. The optional NOAutopilot
/// patch holds back right-clicks while drawing.
/// Map work runs on the game's own 10 Hz map refresh (<see cref="DynamicMap.onMapChanged"/>), the same
/// cadence as its airbase icons. Only what must track the camera or the turning minimap runs every frame.
/// </summary>
[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("deltawing.novr", BepInDependency.DependencyFlags.HardDependency)]
// The standalone NO Map Overhaul would register the same controls and draw everything twice.
[BepInIncompatibility(StandalonePluginGuid)]
[BepInDependency(AutopilotRightClickPatch.AutopilotGuid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(OldPluginGuid, BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin
{
    /// <summary>NOVR's built-in copy of NO Map Overhaul 0.7.8 (MIT, baanish), adapted for VR.</summary>
    public const string PluginGuid = "deltawing.novr.mapoverhaul";
    public const string PluginName = "NOVR Map Overhaul";
    public const string PluginVersion = "0.7.8";

    /// <summary>The standalone mod's GUID.</summary>
    public const string StandalonePluginGuid = "com.baanish.nuclearoption.mapoverhaul";

    /// <summary>This plugin's GUID up to 0.4.0, as Baanish UI Improvements: its settings carry over, and a leftover install is switched off.</summary>
    private const string OldPluginGuid = "com.baanish.nuclearoption.uiimprovements";

    private const string OldConfigFile = OldPluginGuid + ".cfg";

    /// <summary>Below this radar altitude the aircraft is on the ground: the game's own landing guide treats touchdown the same way.</summary>
    private const float AirborneRadarAlt = 1f;

    private readonly List<Airbase> _airbases = new();
    private readonly List<Airbase.Runway> _runways = new();
    private readonly ApproachRunways _approaches = new();
    private readonly OwnAircraftEmergency _ownEmergency = new();
    private bool _emergencyReadFailed;
    private ModSettings _settings = null!;
    private RunwayMapOverlay _mapOverlay = null!;
    private RunwayHudCallout _hudCallout = null!;
    private FormationHover _formationHover = null!;
    private TargetEta _targetEta = null!;
    private SupplyTags _supplyTags = null!;
    private MissileEta _missileEta = null!;
    private WindIndicator _wind = null!;
    private AirbaseBoundaryOverlay _boundaryOverlay = null!;
    private AirbaseLabelOverlay _labelOverlay = null!;
    private MapToolHost _mapTools = null!;
    private PerformanceLog _performance = null!;
    private PerfTest _perfTest = null!;
    private SteamDrawingSharing _sharing = null!;
    private readonly List<Airbase> _namedAirbases = new();
    private readonly HashSet<string> _airbaseNames = new();
    private readonly DrawingRecovery _recovery = new();

    /// <summary>The per-frame callbacks, made once: a lambda that reads the plugin's fields is a new delegate on every call.</summary>
    private System.Action? _frameStep, _drawStep, _refreshStep, _refreshMap;
    private DynamicMap? _listenedMap;
    private Airbase.Runway.RunwayUsage? _approach;
    private readonly List<AtcPattern> _atcPatterns = new();
    private readonly List<FlatVector> _atcAirbases = new();
    private readonly List<ShapeColor> _atcAirbaseColors = new();
    private readonly Dictionary<Airbase, int> _atcColorSlots = new();
    private readonly List<(uint UnitId, FlatVector Position, ShapeColor Color)> _autoTracks = new();
    private readonly AtcTrackLimit _autoTrackLimit = new();

    /// <summary>Beside each of <see cref="_autoTracks"/> while they're chosen: its aircraft, and whether it's on our side, since only ours land at our airbases.</summary>
    private readonly List<(Aircraft Aircraft, bool Own)> _autoTrackAircraft = new();
    private System.Func<int, AtcPriority>? _trackPriority;
    private readonly HashSet<uint> _atcTracked = new();
    private readonly List<RunwayInUse> _inUseShared = new();
    private readonly Dictionary<Airbase, Airbase.Runway.RunwayUsage> _inUseShown = new();
    private Aircraft? _checkedAircraft;
    private bool _checkedIsHelicopter;

    private void Awake()
    {
        StopOldPlugin();
        var saved = MoveSavedSettings();
        _settings = new ModSettings(Config);
        _mapOverlay = new RunwayMapOverlay(_settings);
        _hudCallout = new RunwayHudCallout(_settings);
        _formationHover = new FormationHover(_settings);
        _missileEta = new MissileEta(_settings, Logger);
        _targetEta = new TargetEta(_settings, _missileEta);
        _supplyTags = new SupplyTags(_settings);
        _wind = new WindIndicator(_settings);
        _boundaryOverlay = new AirbaseBoundaryOverlay(_settings);
        _labelOverlay = new AirbaseLabelOverlay(_settings);
        _mapTools = new MapToolHost(_settings, _approaches);
        _performance = new PerformanceLog(_settings, Logger);
        _perfTest = new PerfTest(_settings, _performance, _mapTools, Logger);
        SteamConnectionOwnershipPatch.Apply(Logger);
#if SHARING_LOOPBACK
        _sharing = new SteamDrawingSharing(_mapTools, _mapTools.Received, Logger, new LoopbackDrawingTransport(Logger));
#else
        _sharing = new SteamDrawingSharing(_mapTools, _mapTools.Received, Logger, new SteamDrawingTransport());
#endif
        _mapTools.RequestSharedErase = _sharing.RequestErase;
        _mapTools.CanRequestSharedErase = _sharing.CanRequestErase;
        _mapTools.OwnerName = _sharing.OwnerName;
        _mapTools.RosterOf = _sharing.Roster;
        _performance.Counts = PerformanceCounts;
        _performance.Context = PerformanceContext;
        _performance.Teammates = _sharing.TakeTeammates;
        _performance.DropTeammates = _sharing.DropTeammateTraffic;
        if (!RunwayHudCallout.LabelFieldFound)
        {
            Logger.LogWarning("AirbaseOverlay.airbaseLabel is missing in this game version: no HUD runway callout, and map numbers use the default font.");
        }

        if (!FormationHover.FieldsFound)
        {
            Logger.LogWarning("AllyInfo's hover label fields are missing in this game version: no formation info on friendly hover.");
        }

        if (!TargetEta.FieldFound)
        {
            Logger.LogWarning("CombatHUD.targetInfo is missing in this game version: no target ETA.");
        }

        if (!MapToolInput.MapPressFound)
        {
            Logger.LogWarning("DynamicMap.isPointerDown is missing in this game version: from Nuclear Option 0.35.4 on, drawing with Pen or Circle also drags the map. Older versions don't need it.");
        }

        AutopilotRightClickPatch.Apply(_mapTools, Logger);
        UnitKillPatch.Apply(_mapTools, Logger);
        RunwayServicePatch.Apply(_approaches, Logger);
        PatternSlopePatch.Apply(_settings, _approaches, _hudCallout);
        MapColourPatch.Apply(_settings, Logger);
        SupplyMapGlyphs.Apply(Logger);
        MapKeyBindings.Apply(Logger, SettingsMigration.ChangedKeys(saved, (section, key) => new ConfigDefinition(section, key)), () =>
        {
            if (SettingsMigration.DropKeys(saved, (section, key) => new ConfigDefinition(section, key)) > 0)
            {
                Config.Save();
            }
        });
        SupplyGlyphs.Build();
        RingShader.Load(Logger);

        Logger.LogInfo($"{PluginName} {PluginVersion} loaded.");
    }

    /// <summary>
    /// A Baanish UI Improvements install left beside this one would draw the runways, names, and any map tools a second
    /// time. The soft dependency has BepInEx load it first, so it's found here and destroyed rather than this plugin
    /// standing down: this is the one the player just installed. Every release of it takes its overlays down and
    /// unhooks from the map in OnDestroy, and its Harmony patch, in builds that have one, is under its own GUID.
    /// </summary>
    private void StopOldPlugin()
    {
        if (!Chainloader.PluginInfos.TryGetValue(OldPluginGuid, out var old))
        {
            return;
        }

        Logger.LogWarning($"Baanish UI Improvements {old.Metadata.Version} is still installed. NO Map Overhaul replaces it, so it's switched off " +
                          "for this session. Close the game and delete the BepInEx/plugins/BaanishUiImprovements folder. Its missile arrows are now a mod of their own, NO Missile Indicators.");
        if (old.Instance != null)
        {
            Destroy(old.Instance);
        }
    }

    /// <summary>
    /// Runs before anything is bound, while BepInEx still holds every saved value as an unclaimed ("orphaned") entry, so
    /// each moved setting then picks up its value from the new place as it binds. BepInEx keeps that dictionary private.
    /// </summary>
    private IDictionary<ConfigDefinition, string> MoveSavedSettings()
    {
        var orphans = typeof(ConfigFile).GetProperty("OrphanedEntries", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(Config);
        if (orphans is not IDictionary<ConfigDefinition, string> saved)
        {
            Logger.LogWarning("Can't read the saved settings in this BepInEx version, so settings saved by Baanish UI Improvements or 0.4.0 go back to their defaults.");
            return new Dictionary<ConfigDefinition, string>();
        }

        var carried = CarryOverOldSettings(saved);
        var moved = SettingsMigration.MoveSavedValues(saved, (section, key) => new ConfigDefinition(section, key));
        if (carried)
        {
            Logger.LogInfo($"Carried {saved.Count} saved settings over from {OldConfigFile}, which stays for NO Missile Indicators.");
        }
        else if (moved > 0)
        {
            Logger.LogInfo($"Moved {moved} saved settings to their new sections.");
        }

        return saved;
    }

    /// <summary>
    /// On the first start after the rename, while this plugin's settings file holds nothing, copies in the settings
    /// Baanish UI Improvements saved. Its file is left in place: NO Missile Indicators reads the missile arrow settings
    /// from it. Returns whether anything was copied.
    /// </summary>
    private bool CarryOverOldSettings(IDictionary<ConfigDefinition, string> saved)
    {
        var oldFile = Path.Combine(Paths.ConfigPath, OldConfigFile);
        if (saved.Count > 0 || !File.Exists(oldFile))
        {
            return false;
        }

        try
        {
            return SettingsMigration.CarryOver(saved, File.ReadAllLines(oldFile), (section, key) => new ConfigDefinition(section, key)) > 0;
        }
        catch (System.Exception exception) when (exception is IOException or System.UnauthorizedAccessException or System.ArgumentException)
        {
            saved.Clear(); // it was empty, and a half-copied file is worse than defaults
            Logger.LogWarning($"Couldn't carry the settings over from {oldFile}, so they start at their defaults. {exception.Message}");
            return false;
        }
    }

    /// <summary>
    /// Per frame: the HUD label follows the camera, the formation readout follows the hovered friendly, the numbers
    /// counter-rotate the heading-up minimap, and the map tools take input and redraw what changed.
    /// </summary>
    private void LateUpdate()
    {
        var start = _performance.Start();
        Guard(_frameStep ??= () =>
        {
            MapKeyBindings.Update();
            _mapTools.RefreshChannels();
            _mapTools.RefreshBlockedPlayers();
            ListenToMap(SceneSingleton<DynamicMap>.i);
            _mapTools.TrackMission(SceneSingleton<DynamicMap>.i);
            _perfTest.Update();
            // The real switch, not the perf test's: its mod-off slices leave sharing running, so teammates stay paired.
            var sharing = ModTimings.Start();
            _sharing.Update(_settings.Enabled.Value && (_settings.ShowMapTools.Value || _settings.PerfTestShowsDrawings), _settings.LogNetwork.Value);
            ModTimings.Stop(ModSection.Sharing, sharing);
            var supplyMap = ModTimings.Start();
            SupplyMapGlyphs.Sync(ModOn && _settings.SupplyMapGlyphs.Value);
            ModTimings.Stop(ModSection.SupplySources, supplyMap);
            if (!ModOn)
            {
                // A no-op once everything is gone, so the switch takes effect the frame it flips in F1.
                RemoveOverlays();
                return;
            }

            if (SceneSingleton<DynamicMap>.i == null)
            {
                _approach = null; // the runways it points at went with the scene
            }

            Draw(_drawStep ??= () =>
            {
                var runways = ModTimings.Start();
                _hudCallout.Render(_approach, _approaches.Targeted is not null);
                _mapOverlay.KeepLabelsUpright();
                _mapOverlay.UpdateHover(SceneSingleton<DynamicMap>.i, _approaches.Hovered);
                ModTimings.Stop(ModSection.RunwayOverlays, runways);
                _formationHover.Update();
                var missile = ModTimings.Start();
                _missileEta.Update();
                ModTimings.Stop(ModSection.MissileEstimate, missile);
                _targetEta.Update();
                var supply = ModTimings.Start();
                _supplyTags.Update(_hudCallout.HudStyle, PhysicalHud.Active ? _hudCallout.PhysicalHudStyle : null);
                ModTimings.Stop(ModSection.SupplySources, supply);
                _wind.Update();
                _mapTools.Update(_hudCallout.HudStyle);
            });
        });
        _performance.AddFrame(start, ModOn);
    }

    /// <summary>
    /// Builds and updates graphics, where a throw takes them all down and builds them again after a pause
    /// (<see cref="DrawingRecovery"/>), rather than disabling the mod: the drawings, received drawings and sharing stay
    /// as they were. Only a failure to take the graphics down reaches <see cref="Guard"/>.
    /// </summary>
    private void Draw(System.Action action)
    {
        var now = UnityEngine.Time.unscaledTimeAsDouble;
        if (!_recovery.CanDraw(now))
        {
            return;
        }

        try
        {
            action();
        }
        catch (System.Exception exception)
        {
            var pause = _recovery.Fail(now);
            var detail = _recovery.Failures == 1 ? exception.ToString() : exception.GetType().Name + ": " + exception.Message;
            Logger.LogError(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Drawing failed ({0} so far); the mod's graphics are rebuilt in {1:0} s, and drawings and sharing carry on. {2}",
                _recovery.Failures, pause, detail));
            RemoveOverlays();
        }
    }

    private string PerformanceCounts()
    {
        var (graphics, texts, held) = RenderCounters.CountModObjects();
        var traffic = SteamDrawingSharing.TakeTraffic(TrafficReader.PerformanceLog);
        return string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "Drawings {0} own, {1} received, {2} shown. Mod graphics {3} drawn, {4} TMP, {5} held. Sharing sent {6} ({7:0.0} KB), " +
            "received {8} ({9:0.0} KB), {10} snapshots applied, Steam calls {11:0.0} ms, worst {12:0.0} ms.",
            _mapTools.Context.Shapes.Shapes.Count, _mapTools.Received.Shapes.Count, _mapTools.VisibleReceived.Count, graphics, texts, held,
            traffic.SentMessages, traffic.SentBytes / 1024.0, traffic.ReceivedMessages, traffic.ReceivedBytes / 1024.0,
            traffic.SnapshotsApplied, traffic.SteamMs, traffic.SteamWorstMs);
    }

    /// <summary>The session around a logged window: the game's state, the local side's players, the map, and the mission clock.</summary>
    private static PerfContext PerformanceContext()
    {
        var team = -1;
        if (GameManager.GetLocalPlayer<NuclearOption.Networking.Player>(out var local) && local != null && local.HQ != null)
        {
            team = 0;
            foreach (var player in UnitRegistry.playerLookup.Values)
            {
                team += player != null && player.HQ == local.HQ ? 1 : 0;
            }
        }

        var map = SceneSingleton<DynamicMap>.i;
        return new PerfContext(GameManager.gameState.ToString(), team, map != null ? map.mapIcons.Count : -1, DynamicMap.mapMaximized,
            MissionSeconds());
    }

    /// <summary>The mission clock, or NaN outside a mission. In multiplayer it reads Mirage's network time, which throws while the mission manager isn't spawned, such as across a disconnect.</summary>
    private static float MissionSeconds()
    {
        var mission = NetworkSceneSingleton<MissionManager>.i;
        try
        {
            return mission != null && MissionManager.IsRunning ? mission.MissionTime : float.NaN;
        }
        catch (System.Exception)
        {
            return float.NaN;
        }
    }

    /// <summary>General.Enabled, unless the perf test is switching the mod on and off.</summary>
    private bool ModOn => _perfTest.ModOn ?? _settings.Enabled.Value;

    /// <summary>
    /// The game raises <c>onMapChanged</c> on each scene's own map, so the handler moves to the map in the current scene. A
    /// new map is there while the loading screen is still up, so the tools menu is built on it then.
    /// </summary>
    private void ListenToMap(DynamicMap? map)
    {
        if (ReferenceEquals(map, _listenedMap))
        {
            return;
        }

        if (_listenedMap != null) _listenedMap.onMapChanged -= OnMapChanged;
        _listenedMap = map;
        if (map != null)
        {
            map.onMapChanged += OnMapChanged;
            if (ModOn) Draw(_mapTools.PrepareMenu);
        }
    }

    /// <summary>Raised from inside the game's DynamicMap.Update, so it must never throw back into the game.</summary>
    private void OnMapChanged()
    {
        var start = _performance.Start();
        Guard(_refreshStep ??= () => Draw(_refreshMap ??= RefreshMap));
        _performance.AddRefresh(start);
    }

    /// <summary>A throw disables the plugin rather than repeating every frame or breaking the game's map.</summary>
    private void Guard(System.Action action)
    {
        if (!enabled)
        {
            return;
        }

        try
        {
            action();
        }
        catch (System.Exception exception)
        {
            Logger.LogError($"Disabled after an error; the game is unaffected. {exception}");
            enabled = false;
            try
            {
                Shutdown(gameQuitting: false);
            }
            catch (System.Exception cleanup)
            {
                Logger.LogError($"Couldn't undo everything after that error. {cleanup}");
            }
        }
    }

    /// <summary>
    /// The game shuts Steam down in <c>SteamManager.OnDestroy</c>, which can run before this plugin's, and quitting with
    /// drawing sessions still open crashes Steam. OnApplicationQuit runs before any OnDestroy, and the game closes its own
    /// Steam connection there too.
    /// </summary>
    private void OnApplicationQuit() => _sharing?.Dispose();

    private void OnDestroy() => Shutdown(gameQuitting: true);

    /// <summary>As the game quits, its scene may be half torn down, so the perf test leaves the map alone.</summary>
    private void Shutdown(bool gameQuitting)
    {
        ShutdownStep(() => _sharing?.Dispose());
        ShutdownStep(() => ListenToMap(null));
        ShutdownStep(AutopilotRightClickPatch.Remove);
        ShutdownStep(UnitKillPatch.Remove);
        ShutdownStep(RunwayServicePatch.Remove);
        ShutdownStep(PatternSlopePatch.Remove);
        ShutdownStep(MapColourPatch.Remove);
        ShutdownStep(SupplyMapGlyphs.Remove);
        ShutdownStep(MapKeyBindings.Remove);
        ShutdownStep(_mapOverlay.Reset);
        ShutdownStep(_hudCallout.Reset);
        ShutdownStep(_formationHover.Reset);
        ShutdownStep(_targetEta.Reset);
        ShutdownStep(_supplyTags.Reset);
        ShutdownStep(_missileEta.Reset);
        ShutdownStep(_wind.Reset);
        ShutdownStep(_boundaryOverlay.Reset);
        ShutdownStep(_labelOverlay.Reset);
        ShutdownStep(() => _mapTools.Reset(gameQuitting));
        ShutdownStep(_ownEmergency.Reset);
        _approach = null;
        ShutdownStep(() => _perfTest.Shutdown(moveMap: !gameQuitting));
    }

    /// <summary>Each step runs even when an earlier one throws, so one failure can't leave the map hook or a patch behind.</summary>
    private void ShutdownStep(System.Action step)
    {
        try
        {
            step();
        }
        catch (System.Exception exception)
        {
            Logger.LogError($"Couldn't undo part of the mod's changes. {exception}");
        }
    }

    /// <summary>Each overlay rebuilds itself on its next render, so turning the mod back on needs nothing more.</summary>
    private void RemoveOverlays()
    {
        _mapOverlay.Reset();
        _hudCallout.Reset();
        _formationHover.Reset();
        _targetEta.Reset();
        _supplyTags.Reset();
        _missileEta.Reset();
        _wind.Reset();
        _boundaryOverlay.Reset();
        _labelOverlay.Reset();
        _mapTools.Reset();
        _approach = null;
    }

    private void RefreshMap()
    {
        var map = SceneSingleton<DynamicMap>.i;
        if (map == null || !ModOn)
        {
            return;
        }

        var hud = SceneSingleton<CombatHUD>.i;
        var aircraft = hud != null ? hud.aircraft : null;
        var rotary = IsHelicopter(aircraft);

        CollectFriendlyAirbases(map.HQ, includeRunways: !rotary);
        var flying = FlyingPosition(aircraft);
        _approaches.ToolsShown = _settings.ShowMapTools.Value || _settings.PerfTestShowsDrawings;
        _approaches.Vtol = aircraft != null && aircraft.GetControlsFilter() is { } controls && controls.HasAutoHover();
        _approach = SelectApproach(rotary ? null : flying);
        ShareRunwayPick(aircraft, flying);
        ShareEmergency(aircraft);
        CollectAtcPatterns(map.HQ, aircraft);
        _mapOverlay.Render(map, _runways, _approach, _approaches.Targeted is null ? null : _approaches.PatternLeft, _approaches.TargetedOnShip,
            _approaches.TargetedOnShip && _approaches.Orbit, _approaches.Slot, _approaches.Vtol, flying, _hudCallout.HudStyle, _atcPatterns);

        // The boundary keeps the icon layer's first slot and the names the one after it, so both draw under the runways.
        CollectNamedAirbases();
        _labelOverlay.Render(map, _namedAirbases, _hudCallout.HudStyle);
        _boundaryOverlay.Render(map, _airbases);
    }

    /// <summary>
    /// Shares the targeted runway end while flying, independently of drawing channels. The last pick is kept until something in it changes,
    /// since sharing sends again whenever the pick is a new object.
    /// </summary>
    private void ShareRunwayPick(Aircraft? aircraft, FlatVector? flying)
    {
        if (aircraft == null || flying is not { } at || _approaches.Targeted is not { } targeted ||
            _approaches.Runways[targeted.RunwayIndex] is not { airbase: { } airbase } runway ||
            airbase.NetworknetworkUniqueName is not { Length: > 0 and <= RunwayPick.MaxAirbaseLength } name)
        {
            _mapTools.SetRunwayPick(null);
            return;
        }

        var id = aircraft.persistentID.Id;
        var orbit = _approaches.TargetedOnShip && _approaches.Orbit;
        if (_mapTools.RunwayPick is { } kept && kept.Color == _mapTools.Context.Color &&
            kept.Matches(id, name, runway.index, targeted.Reverse, _approaches.Slot, _approaches.PatternLeft, orbit, _approaches.Vtol))
        {
            return;
        }

        _mapTools.SetRunwayPick(new RunwayPick(new MapPoint(at, id), name, runway.index, targeted.Reverse, _approaches.Slot,
            _approaches.PatternLeft, orbit, _approaches.Vtol, _mapTools.Context.Color)
        {
            Id = RunwayPick.ShapeId, Channel = MapToolHost.AtcChannelName,
        });
    }

    /// <summary>
    /// Shares the emergency the player's game infers from their own aircraft with every teammate, so anyone tracking
    /// the aircraft sees it in its data block. The status is kept until the emergency or the aircraft changes, since
    /// sharing sends again whenever it is a new object.
    /// </summary>
    private void ShareEmergency(Aircraft? aircraft)
    {
        Emergency emergency;
        try
        {
            emergency = _ownEmergency.Read(aircraft);
        }
        catch (System.Exception exception)
        {
            if (!_emergencyReadFailed)
            {
                _emergencyReadFailed = true;
                Logger.LogError($"Couldn't read the aircraft's emergency; the map carries on drawing. {exception}");
            }

            return;
        }

        var id = aircraft == null || emergency == Emergency.None ? 0 : aircraft.persistentID.Id;
        _mapTools.SetEmergency(EmergencyStatus.Update(_mapTools.OwnEmergency, _approaches.ToolsShown, id,
            emergency, _mapTools.Context.Color, out var change));
        if (change != null)
        {
            Logger.LogInfo(change);
        }
    }

    /// <summary>
    /// ATC mode, re-read on every map refresh. It's on while its switch is, flying or not, so a pilot can control from the
    /// cockpit, where the minimap shows it too. Sharing only carries the runways in use and the pilots' picks. Each friendly airbase, carriers included, keeps the colour it
    /// first took while ATC mode stays on, so a base won or lost recolours no other. The runway in use ATC set there draws its pattern in that colour, and an airbase with none set
    /// shows its runways as usual. Each pick from a pilot with a track on this map draws over them in the pilot's colour,
    /// or in the off-norm colour when it isn't the end in use there. Every
    /// aircraft the side knows within 10 nm of a friendly airbase, at the position its map shows, is tracked, in that airbase's colour, under the Track
    /// tool's fair play rule and up to Most tracks (<see cref="AtcTrackLimit"/> picks which), except the player's own aircraft.
    /// </summary>
    private void CollectAtcPatterns(FactionHQ? hq, Aircraft? aircraft)
    {
        _atcPatterns.Clear();
        _atcAirbases.Clear();
        _atcAirbaseColors.Clear();
        _approaches.PilotPicks.Clear();
        _autoTracks.Clear();
        _autoTrackAircraft.Clear();
        var atc = hq != null && _settings.MapToolAtcMode.Value && _approaches.ToolsShown;
        _approaches.Atc = atc;
        _mapTools.AtcMode = atc;
        ShareRunwaysInUse(atc && _mapTools.SharingEligible ? MapToolHost.AtcChannelName : null);
        if (hq != null)
        {
            CollectRunwaysInUse(hq);
        }
        if (!atc)
        {
            _atcColorSlots.Clear();
            _autoTrackLimit.Reset();
            _mapTools.SetAutoTracks(_autoTracks);
            return;
        }

        foreach (var airbase in hq!.GetAirbases())
        {
            if (!_atcColorSlots.TryGetValue(airbase, out var slot))
            {
                slot = _atcColorSlots.Count;
                _atcColorSlots[airbase] = slot;
            }

            var color = AtcView.AirbaseColor(slot);
            if (airbase.center != null)
            {
                var center = airbase.center.GlobalPosition();
                _atcAirbases.Add(new FlatVector(center.x, center.z));
                _atcAirbaseColors.Add(color);
            }

            if (_approaches.InUse.TryGetValue(airbase, out var usage) || _inUseShown.TryGetValue(airbase, out usage))
            {
                _inUseShown[airbase] = usage;
                var side = airbase.AttachedAirbase ? string.Empty : RunwayMapOverlay.ParallelSide(usage.Runway);
                var left = ApproachPattern.DefaultLeft(airbase.AttachedAirbase, false, usage.Reverse ? RunwayNames.Mirrored(side) : side);
                _atcPatterns.Add(new AtcPattern(usage, left, airbase.AttachedAirbase, false, false, 1, color.ToColor32()));
            }
        }

        _atcTracked.Clear();
        AtcView.AddTrackedUnits(_atcTracked, _mapTools.Context.Shapes.Shapes);
        AtcView.AddTrackedUnits(_atcTracked, _mapTools.VisibleReceived);
        foreach (var pick in _mapTools.ReceivedPicks)
        {
            if (!string.Equals(pick.Channel, MapToolHost.AtcChannelName, System.StringComparison.OrdinalIgnoreCase) || !_atcTracked.Contains(pick.Aircraft.UnitId))
            {
                continue;
            }

            foreach (var airbase in hq.GetAirbases())
            {
                if (airbase.NetworknetworkUniqueName != pick.Airbase || airbase.runways == null)
                {
                    continue;
                }

                foreach (var runway in airbase.runways)
                {
                    if (runway?.Start != null && runway.End != null && runway.index == pick.Runway)
                    {
                        var usage = new Airbase.Runway.RunwayUsage(runway, pick.Reverse);
                        var offNorm = AtcView.IsOffNorm(_inUseShown.TryGetValue(airbase, out var inUse) ? (inUse.Runway.index, inUse.Reverse) : null,
                            runway.index, pick.Reverse);
                        _approaches.PilotPicks[pick.Aircraft.UnitId] = (usage, offNorm, pick);
                        if (!airbase.AttachedAirbase || _settings.ApproachCarriers.Value)
                        {
                            _atcPatterns.Add(new AtcPattern(usage, pick.PatternLeft, airbase.AttachedAirbase, pick.Orbit, pick.Vtol, pick.Slot,
                                (offNorm ? AtcView.OffNormColor : pick.Color).ToColor32()));
                        }
                    }
                }
            }
        }

        var limit = _settings.MapToolMaxTracks.Value;
        var now = UnityEngine.Time.unscaledTime;
        var choosing = _autoTrackLimit.ChoiceDue(limit, now);
        foreach (var other in UnitRegistry.allAircraft)
        {
            if (other == null || other == aircraft || other.disabled || (!choosing && !_autoTrackLimit.IsChosen(other.persistentID.Id)) ||
                (other.NetworkHQ != null && other.NetworkHQ != hq && !hq.IsTargetPositionAccurate(other, 20f)))
            {
                continue;
            }

            var global = other.GlobalPosition();
            _mapTools.Context.TryResolve(new MapPoint(new FlatVector(global.x, global.z), other.persistentID.Id), out var position);
            if (AtcView.NearestAirbase(position, _atcAirbases) is { } nearest)
            {
                _autoTracks.Add((other.persistentID.Id, position, _atcAirbaseColors[nearest]));
                _autoTrackAircraft.Add((other, other.NetworkHQ == hq));
            }
        }

        if (choosing)
        {
            _autoTrackLimit.Choose(_autoTracks, _atcAirbases, limit, now, _trackPriority ??= TrackPriority);
        }

        _mapTools.SetAutoTracks(_autoTracks);
    }

    private AtcPriority TrackPriority(int track)
    {
        var (aircraft, own) = _autoTrackAircraft[track];
        if (own && AtcView.OnApproach(_autoTracks[track].Position, aircraft.transform.eulerAngles.y, aircraft.radarAlt, _approaches.Lines))
        {
            return AtcPriority.OnFinal;
        }

        return aircraft.radarAlt < AirborneRadarAlt ? AtcPriority.OnGround : AtcPriority.Airborne;
    }

    /// <summary>
    /// In ATC mode, shares each runway end set in use with every teammate, on <paramref name="channel"/>; out of it,
    /// shares none. A new list goes out only when an end changes, since sharing sends again whenever the list is a new
    /// object.
    /// </summary>
    private void ShareRunwaysInUse(string? channel)
    {
        var sent = _mapTools.RunwaysInUse;
        var changed = false;
        _inUseShared.Clear();
        if (channel != null)
        {
            foreach (var pair in _approaches.InUse)
            {
                if (pair.Key.NetworknetworkUniqueName is { Length: > 0 and <= RunwayPick.MaxAirbaseLength } name)
                {
                    var slot = _inUseShared.Count;
                    var previous = slot < sent.Count ? sent[slot] : null;
                    var choice = RunwayInUse.ForSharing(previous, slot, channel, name, pair.Value.Runway.index, pair.Value.Reverse, _mapTools.Context.Color);
                    changed |= choice != previous;
                    _inUseShared.Add(choice);
                }
            }
        }

        if (changed || sent.Count != _inUseShared.Count)
        {
            _mapTools.SetRunwaysInUse(_inUseShared.ToArray());
        }
    }

    /// <summary>
    /// Keeps the first shared runway at each airbase. Pilots see it in their drawing colour or in
    /// <see cref="AtcView.ContrastColor"/> if they target another end. Controllers draw it with their own choices.
    /// </summary>
    private void CollectRunwaysInUse(FactionHQ hq)
    {
        _inUseShown.Clear();
        var targeted = _approaches.Targeted is { } end ? (Runway: _approaches.Runways[end.RunwayIndex], end.Reverse) : default;
        foreach (var inUse in _mapTools.ReceivedRunwaysInUse)
        {
            if (!string.Equals(inUse.Channel, MapToolHost.AtcChannelName, System.StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var airbase in hq.GetAirbases())
            {
                if (airbase.NetworknetworkUniqueName != inUse.Airbase || airbase.runways == null || (airbase.AttachedAirbase && !_settings.ApproachCarriers.Value) ||
                    _inUseShown.ContainsKey(airbase))
                {
                    continue;
                }

                foreach (var runway in airbase.runways)
                {
                    if (runway?.Start != null && runway.End != null && runway.index == inUse.Runway)
                    {
                        var usage = new Airbase.Runway.RunwayUsage(runway, inUse.Reverse);
                        _inUseShown.Add(airbase, usage);
                        if (_approaches.Atc) break;
                        var offNorm = targeted.Runway != null && targeted.Runway.airbase == airbase &&
                                      AtcView.IsOffNorm((inUse.Runway, inUse.Reverse), targeted.Runway.index, targeted.Reverse);
                        var side = airbase.AttachedAirbase ? string.Empty : RunwayMapOverlay.ParallelSide(runway);
                        var left = ApproachPattern.DefaultLeft(airbase.AttachedAirbase, _approaches.Vtol, inUse.Reverse ? RunwayNames.Mirrored(side) : side);
                        var color = offNorm ? AtcView.ContrastColor(_mapTools.Context.Color) : _mapTools.Context.Color;
                        _atcPatterns.Add(new AtcPattern(usage, left, airbase.AttachedAirbase, false,
                            _approaches.Vtol, 1, color.ToColor32()));
                        break;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Our airbases, carriers left out: every one the game marks with an icon on the full map, since
    /// <c>DynamicMap.RefreshAirbases</c> reads the same list. That's the map's own, ones the mission editor placed, and
    /// ones captured. The game marks one the mission switched off too, so it's named, but one in use claims a shared
    /// name first. One label per name: Ignus free flight stacks three airbases named "Feldspar International Airport"
    /// around one field. Skips any without a centre to place a label at or a name to show, so it never claims a name
    /// another could show. Other sides' airbases are never named: the game doesn't mark them.
    /// </summary>
    private void CollectNamedAirbases()
    {
        _namedAirbases.Clear();
        _airbaseNames.Clear();
        AddNamed(disabled: false);
        AddNamed(disabled: true);
    }

    private void AddNamed(bool disabled)
    {
        foreach (var airbase in _airbases)
        {
            if (airbase.disabled == disabled && airbase.center != null && AirbaseLabelOverlay.NameOf(airbase) is { } name &&
                _airbaseNames.Add(name))
            {
                _namedAirbases.Add(airbase);
            }
        }
    }

    /// <summary>
    /// Re-read on every map refresh so captured or lost airbases need no event wiring. Carriers get no airbase entry
    /// or runway strip: a ship has one deck, its unit icon already marks it, and its runways carry names rather than
    /// headings. Their landing runways can still carry the approach line. Helicopters still get airbases, for the
    /// landing-zone boundary, but no runway strips; pilots can still target an end in a helicopter.
    /// Takeoff-only runways are skipped: the one in the stock game (Harmony Sands' "Runway14L Short")
    /// lies on top of a landing runway, and carriers launch from theirs.
    /// </summary>
    private void CollectFriendlyAirbases(FactionHQ? hq, bool includeRunways)
    {
        _airbases.Clear();
        _runways.Clear();
        _approaches.Clear();
        if (hq != null)
        {
            foreach (var airbase in hq.GetAirbases())
            {
                var carrier = airbase.AttachedAirbase;
                if (!carrier)
                {
                    _airbases.Add(airbase);
                }

                if (airbase.runways == null || (carrier && !_settings.ApproachCarriers.Value))
                {
                    continue;
                }

                foreach (var runway in airbase.runways)
                {
                    if (runway?.Start == null || runway.End == null || !runway.Landing)
                    {
                        continue;
                    }

                    _approaches.Add(runway);
                    if (includeRunways && !carrier)
                    {
                        _runways.Add(runway);
                    }
                }
            }
        }

        _approaches.DropMissingTarget();
    }

    /// <summary>
    /// Helicopters fly with <see cref="HeloControlsFilter"/>. So does the Tarantula tiltrotor, which also lands on
    /// runways, so an aircraft with a <see cref="TiltWingController"/> counts as a plane. Cached per aircraft.
    /// </summary>
    private bool IsHelicopter(Aircraft? aircraft)
    {
        if (aircraft == null)
        {
            return false;
        }

        if (!ReferenceEquals(aircraft, _checkedAircraft))
        {
            _checkedAircraft = aircraft;
            _checkedIsHelicopter = aircraft.GetControlsFilter() is HeloControlsFilter &&
                                   aircraft.GetComponentInChildren<TiltWingController>(true) == null;
        }

        return _checkedIsHelicopter;
    }

    /// <summary>
    /// Where the aircraft is in the air; null on the ground or with no aircraft. A helicopter doesn't pick a runway
    /// automatically, but it draws a targeted end's way in.
    /// </summary>
    private static FlatVector? FlyingPosition(Aircraft? aircraft)
    {
        if (aircraft == null || aircraft.disabled || aircraft.radarAlt < AirborneRadarAlt)
        {
            return null;
        }

        var global = aircraft.transform.GlobalPosition();
        return new FlatVector(global.x, global.z);
    }

    /// <summary>A targeted end shows whatever the aircraft; the nearest runway only for a plane in the air.</summary>
    private Airbase.Runway.RunwayUsage? SelectApproach(FlatVector? flying)
    {
        var choice = ApproachSelector.Select(_approaches.Lines, flying, _settings.ApproachRangeKm.Value * 1000f, _approaches.Targeted);
        return choice is { } c ? new Airbase.Runway.RunwayUsage(_approaches.Runways[c.RunwayIndex], c.Reverse) : null;
    }
}
