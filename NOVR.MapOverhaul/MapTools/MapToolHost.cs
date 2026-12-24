using NoMapOverhaul.Diagnostics;
using NoMapOverhaul.MapTools.BearingRange;
using NoMapOverhaul.MapTools.Circle;
using NoMapOverhaul.MapTools.Eraser;
using NoMapOverhaul.MapTools.Pen;
using NoMapOverhaul.MapTools.Racetrack;
using NoMapOverhaul.MapTools.Recolor;
using NoMapOverhaul.MapTools.Runway;
using NoMapOverhaul.MapTools.Text;
using NoMapOverhaul.MapTools.Track;
using NoMapOverhaul.MapTools.Waypoint;
using NoMapOverhaul.Runways;
using BepInEx.Configuration;
using TMPro;
using NoMapOverhaul.Vr;
using UnityEngine;
using System.Collections.Generic;
using System.Linq;
using NoMapOverhaul.Sharing;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// The map tools: a Tools button on the full map opens a menu of drawing tools, and what they draw shows on both maps
/// and, for some shapes, in the 3D view. The host owns the drawings (<see cref="ShapeStore"/>) and the tools, and
/// connects them to the game through the menu, the input routing, the map layer, and the 3D labels.
/// Local drawings and undo belong to this player; received drawings never enter the store.
/// </summary>
internal sealed class MapToolHost
{
    private readonly ModSettings _settings;
    private readonly ShapeStore _store = new();
    private readonly MapToolContext _context;
    private readonly MapTool[] _tools;
    private readonly RailIcon[] _icons;
    private readonly MapKey?[] _keys;
    private readonly ConfigEntry<bool>[] _shownSettings;
    private readonly System.Func<int, bool> _keyDown;

    /// <summary>The tools the menu shows (<see cref="MenuPlan.ShownTools"/>), worked out again only when a Tools in Menu setting changes.</summary>
    private int[] _shown;
    private bool _shownChanged;

    /// <summary>
    /// The tool the Tools button opens the rail on: the last one picked this session, across missions, since it's a
    /// preference rather than a drawing. Bearing/range, tool 1, until one is picked.
    /// </summary>
    private int _openingTool;
    private readonly MapShapeLayer _layer;
    private readonly MapToolMenu _menu;
    private readonly MapToolInput _input = new();
    private readonly MapIconHover _iconHover = new();

    /// <summary>The Bearing/range key pressed twice puts the measurement's start on the player's aircraft.</summary>
    private readonly DoubleTap _bearingKeyTap = new();
    private readonly WorldLabelPool _worldLabels;

    /// <summary>The player has hidden the drawings in the 3D view (<see cref="MapKey.WorldDrawings"/>). A new mission shows them again.</summary>
    private bool _worldDrawingsHidden;
    private readonly CircleTool _circle;
    private readonly WaypointTool _waypoints;
    private readonly EraserTool _eraser;
    private readonly TrackTool _track;
    private readonly DrawingAuthor _author = new();
    private DynamicMap? _map;
    private FactionHQ? _hq;
    private MissionManager? _mission;
    private double _missionStart;
    private List<MapShape> _visibleReceived = new();
    private List<MapShape> _receivedCandidates = new();
    private List<MapShape> _erasableReceived = new();
    private readonly System.Func<uint, bool> _knowsSharedUnit;
    private readonly HashSet<uint> _killedUnits = new();
    private readonly System.Func<uint, bool> _isKilledUnit;
    private int _visibleReceivedVersion;
    private (int Version, float MapTick, bool Testing, bool ShowsReceived, int AutoTracks) _receivedKey = (-1, -1f, false, false, -1);
    private List<TrackMark> _autoTracks = new();
    private int _autoTracksVersion;
    private int _nextAutoTrackId = int.MinValue;
    private int _active = -1;
    private int _unfinished = -1;
    private string? _broadcastConfiguration;
    private string? _receiveConfiguration;
    private PerfSharing? _configuredPerf;
    private (string Channel, bool Receives, string Error, bool Enabled, string Transport, bool Atc, int OtherVersion) _sharingStatusKey;
    private string _sharingStatus = string.Empty;
    private List<RosterRow>? _roster;
    private string _rosterChannel = string.Empty;
    private float _nextRoster;
    private int _rosterPage;
    private string? _blockedConfiguration;
    private bool _editingChannels;

    /// <summary>How long the closed menu shows its band after a channel key picks a channel.</summary>
    private const float BandFlashSeconds = 1.5f;
    private float _bandFlashUntil;
    private bool _pickingColor;
    private string? _customConfiguration;
    private IReadOnlyList<ShapeColor> _customColors = CustomColors.None;

    /// <summary>The Channels panel or the colour picker is open: the map and the tools' keys take no input.</summary>
    private bool MenuPanelOpen => _editingChannels || _pickingColor;

    /// <summary>No panel, chat, game menu, dialogue or text field has the keyboard, so the mod's keys may act.</summary>
    private bool KeysFree => !MenuPanelOpen && !_input.Typing &&
        !CursorManager.GetFlag(CursorFlags.Chat | CursorFlags.GameMenu | CursorFlags.Dialogue | CursorFlags.SelectionMenu) &&
        !NuclearOption.MissionEditorScripts.InputFieldChecker.InsideInputField;

    public DrawingChannels Channels { get; } = new();
    public DrawingChannels ReceiveChannels { get; } = new();
    public bool ChannelsValid { get; private set; }
    public string ChannelError { get; private set; } = string.Empty;
    /// <summary>Holds with no channels too, so a pilot sharing on none still sends ATC their runway pick.</summary>
    public bool SharingEligible => (PerfOnlyLists || ChannelsValid) &&
        (_settings.MapSharingEnabled.Value || PerfSharing != null) &&
        _settings.Enabled.Value && (_settings.ShowMapTools.Value || _settings.PerfTestShowsDrawings);

    /// <summary>
    /// The perf test's own sharing while it runs one of its sharing modes, in memory only, so no setting is written. With
    /// Sharing on, its channel joins the Broadcast list when it sends, or the Receive only list when it only receives. With
    /// Sharing off, sharing runs for the test alone: on the test's channel and nothing else, so the player's channels and
    /// drawings stay off the network as Sharing says. Null otherwise.
    /// </summary>
    public PerfSharing? PerfSharing { get; set; }

    private static readonly IReadOnlyList<string> PerfChannelOnly = System.Array.AsReadOnly(new[] { Diagnostics.PerfSharing.Channel });
    private static readonly IReadOnlyList<string> NoChannels = System.Array.AsReadOnly(System.Array.Empty<string>());

    /// <summary>A perf test runs with Sharing off: sharing gets the test's channel alone.</summary>
    public bool PerfOnlyLists => PerfSharing != null && !_settings.MapSharingEnabled.Value;

    public IReadOnlyList<string> SharingBroadcast => PerfOnlyLists ? (PerfSharing!.Sends ? PerfChannelOnly : NoChannels) : Channels.Names;

    /// <summary>The Receive only channels sharing advertises, chosen as <see cref="SharingBroadcast"/> is.</summary>
    public IReadOnlyList<string> SharingReceive => PerfOnlyLists ? (PerfSharing!.Sends ? NoChannels : PerfChannelOnly) : ReceiveChannels.Names;

    /// <summary>
    /// While the perf test has swapped its drawings into the store: the player's own, which sharing keeps sending as
    /// they were, and whether the store's test drawings go out after them. Null otherwise.
    /// </summary>
    private IReadOnlyList<MapShape>? _heldShapes;
    private bool _sendsStore;
    private List<MapShape>? _outgoing;
    private (object? Held, int Store, object? Pick, object? InUse, object? Emergency) _outgoingKey = (null, -1, null, null, null);
    private RunwayPick? _pick;
    private EmergencyStatus? _emergency;
    private readonly List<RunwayPick> _receivedPicks = new();
    private IReadOnlyList<RunwayInUse> _inUse = System.Array.Empty<RunwayInUse>();
    private readonly List<RunwayInUse> _receivedInUse = new();
    private readonly Dictionary<uint, Emergency> _receivedEmergencies = new();
    private readonly List<MapShape> _receivedDynamic = new();
    private readonly List<CircleShape> _receivedCircles = new();
    private int _indexedReceivedVersion = -1;

    /// <summary>Has sharing send <paramref name="pick"/> ahead of the player's drawings, or stop sending one when null.</summary>
    public void SetRunwayPick(RunwayPick? pick) => _pick = pick;

    public RunwayPick? RunwayPick => _pick;

    /// <summary>Has sharing send ATC's runways in use ahead of the player's drawings; a new list is sent again, an empty one stops them.</summary>
    public void SetRunwaysInUse(IReadOnlyList<RunwayInUse> inUse) => _inUse = inUse;

    public IReadOnlyList<RunwayInUse> RunwaysInUse => _inUse;

    /// <summary>The runways in use controllers send, gathered each frame.</summary>
    public IReadOnlyList<RunwayInUse> ReceivedRunwaysInUse => _receivedInUse;
    /// <summary>Has sharing send <paramref name="status"/> ahead of the player's drawings, or stop sending one when null.</summary>
    public void SetEmergency(EmergencyStatus? status) => _emergency = status;

    public EmergencyStatus? OwnEmergency => _emergency;

    public const string AtcChannelName = "atc";

    /// <summary>True while the plugin has ATC mode on, shown in the channel status.</summary>
    public bool AtcMode { get; set; }


    /// <summary>The runway picks shared by teammates, gathered each frame.</summary>
    public IReadOnlyList<RunwayPick> ReceivedPicks => _receivedPicks;
    private int _outgoingVersion;

    /// <summary>Has sharing send <paramref name="held"/>, after the store's drawings if <paramref name="sendStore"/>, until <see cref="ReleaseOutgoing"/>.</summary>
    public void HoldOutgoing(IReadOnlyList<MapShape> held, bool sendStore)
    {
        _heldShapes = held;
        _sendsStore = sendStore;
    }

    public void ReleaseOutgoing() => _heldShapes = null;

    /// <summary>True while the perf test holds the player's drawings aside: a teammate's erase request then has nothing it may remove.</summary>
    public bool OutgoingHeld => _heldShapes != null;

    /// <summary>What sharing sends: the store's drawings, or while the perf test holds them aside, see <see cref="HoldOutgoing"/>.</summary>
    public IReadOnlyList<MapShape> OutgoingShapes
    {
        get
        {
            RefreshOutgoing();
            return _outgoing ?? _store.Shapes;
        }
    }

    /// <summary>Changes whenever <see cref="OutgoingShapes"/> may have, and never repeats, so a peer sent an older set is sent again.</summary>
    public int OutgoingVersion
    {
        get
        {
            RefreshOutgoing();
            return _outgoingVersion;
        }
    }

    private void RefreshOutgoing()
    {
        var key = (_heldShapes as object, _heldShapes == null || _sendsStore ? _store.Version : -1, _pick as object, _inUse as object,
            _emergency as object);
        if (ReferenceEquals(key.Item1, _outgoingKey.Held) && key.Item2 == _outgoingKey.Store && ReferenceEquals(key.Item3, _outgoingKey.Pick) &&
            ReferenceEquals(key.Item4, _outgoingKey.InUse) && ReferenceEquals(key.Item5, _outgoingKey.Emergency))
        {
            return;
        }

        _outgoingKey = key;
        _outgoingVersion++;
        if (_heldShapes == null && _pick == null && _inUse.Count == 0 && _emergency == null)
        {
            _outgoing = null;
            return;
        }

        // The emergency, the pick and the runways in use first, so a snapshot cut at the wire limits still carries them.
        _outgoing = new List<MapShape>(2 + _inUse.Count + (_heldShapes?.Count ?? 0) + (_heldShapes == null || _sendsStore ? _store.Shapes.Count : 0));
        if (_emergency != null)
        {
            _outgoing.Add(_emergency);
        }

        if (_pick != null)
        {
            _outgoing.Add(_pick);
        }

        _outgoing.AddRange(_inUse);

        if (_heldShapes == null)
        {
            _outgoing.AddRange(_store.Shapes);
            return;
        }

        // The test's drawings first: a snapshot past the wire limits keeps its first drawings, and a teammate testing too
        // must get the whole test set. One who isn't testing gets only the player's own, the test's channel filtered out.
        if (_sendsStore)
        {
            _outgoing.AddRange(_store.Shapes);
        }

        _outgoing.AddRange(_heldShapes);
    }

    /// <summary>
    /// Which received drawings show while the perf test runs: none, so the player's teammates' drawings stay out of the
    /// numbers, or with <see cref="PerfShowsReceived"/> only those on the test's channel. Every received drawing is kept
    /// and shows again once the test ends.
    /// </summary>
    public bool PerfShowsReceived { get; set; }
    public string SharingStatus { get; set; } = "waiting for session";
    public int OtherVersionCount { get; set; }

    /// <summary>Whether sharing has a team session to send to and receive from.</summary>
    public bool SharingConnected { get; set; }
    public ReceivedDrawings Received { get; } = new();
    public IReadOnlyList<MapShape> VisibleReceived => _visibleReceived;
    public int MissionVersion { get; private set; }
    public System.Func<MapShape, bool>? RequestSharedErase { private get; set; }
    public System.Func<MapShape, bool>? CanRequestSharedErase { private get; set; }

    /// <summary>A received drawing's owner's name on the game's roster, or null; see <see cref="DrawingAuthor"/>.</summary>
    public System.Func<ulong, string?>? OwnerName { private get; set; }

    /// <summary>The paired teammates for the PLAYERS roster, given the drawing channel; see <see cref="PlayerRoster"/>.</summary>
    public System.Func<string, List<RosterRow>>? RosterOf { private get; set; }

    public MapToolHost(ModSettings settings, ApproachRunways runways)
    {
        _settings = settings;
        _context = new MapToolContext(settings, _store);
        _knowsSharedUnit = _context.KnowsSharedUnit;
        _isKilledUnit = _killedUnits.Contains;
        _layer = new MapShapeLayer(settings, _context);
        _eraser = new EraserTool(_context, _layer, () => _erasableReceived, CanEraseReceived,
            shape => RequestSharedErase?.Invoke(shape) ?? false);
        _track = new TrackTool(_context, new GameTrackSource(settings, runways, _receivedEmergencies));
        _waypoints = new WaypointTool(_context, settings);
        _circle = new CircleTool(_context, id => _map != null ? _iconHover.ReadCircleRanges(_map, id) : default,
            () => settings.MapToolCircleRanges.Value, () => Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt));
        // Rail order, each with its icon, the key that picks it (1 to 9 by default, null for a click-only tool) and its
        // Tools in Menu switch. At most MenuPlan.ToolSlots. Each tool lives in its own folder under MapTools.
        var tools = new (MapTool Tool, RailIcon Icon, MapKey? Key, ConfigEntry<bool> Shown)[]
        {
            (new BearingRangeTool(_context), RailIcon.BearingRange, MapKey.BearingRange, settings.MapToolBearingRangeShown),
            (_circle, RailIcon.Circle, MapKey.Circle, settings.MapToolCircleShown),
            (new TextTool(_context, () => settings.MapToolNoteSize.Value, size => settings.MapToolNoteSize.Value = size), RailIcon.Text, MapKey.Text, settings.MapToolTextShown),
            (new PenTool(_context, () => settings.MapToolStraightPen.Value &&
                (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)), ScreenPointerInIconUnits), RailIcon.Pen, MapKey.Pen,
                settings.MapToolPenShown),
            (_waypoints, RailIcon.Waypoint, MapKey.Waypoint, settings.MapToolWaypointShown),
            (_eraser, RailIcon.Eraser, MapKey.Eraser, settings.MapToolEraserShown),
            (new RecolorTool(_context, _layer), RailIcon.Recolor, MapKey.Recolor, settings.MapToolRecolorShown),
            (_track, RailIcon.Track, MapKey.Track, settings.MapToolTrackShown),
            (new RunwayTool(_context, runways), RailIcon.Runway, MapKey.Runway, settings.MapToolRunwayShown),
            (new RacetrackTool(_context), RailIcon.Racetrack, null, settings.MapToolRacetrackShown),
        };
        _tools = System.Array.ConvertAll(tools, entry => entry.Tool);
        _openingTool = System.Array.FindIndex(_tools, tool => tool is BearingRange.BearingRangeTool);
        _icons = System.Array.ConvertAll(tools, entry => entry.Icon);
        _keys = System.Array.ConvertAll(tools, entry => entry.Key);
        _keyDown = tool => _keys[tool] is { } key && MapKeyBindings.IsDown(key);
        _shownSettings = System.Array.ConvertAll(tools, entry => entry.Shown);
        _shown = MenuPlan.ShownTools(System.Array.ConvertAll(_shownSettings, entry => entry.Value));
        foreach (var entry in _shownSettings)
        {
            entry.SettingChanged += (_, _) => _shownChanged = true;
        }
        _menu = new MapToolMenu(settings);
        _worldLabels = new WorldLabelPool(settings);
    }

    /// <summary>The drawings and the game lookups the tools use, for the perf test's generated drawings.</summary>
    public MapToolContext Context => _context;

    /// <summary>How far the player has flown their route, which the perf test's own route would otherwise reset.</summary>
    public RouteProgress RouteProgress => _waypoints.Progress;

    /// <summary>
    /// The menu is open and no selected unit would take a move order, so a right-click on the map is the tools' and
    /// NOAutopilot must not act on it too. Read by <see cref="AutopilotRightClickPatch"/> inside the game's map update,
    /// before this frame's <see cref="Update"/>, so the menu is as the last frame left it. False after <see cref="Reset"/>.
    /// </summary>
    public bool TakesRightClick(DynamicMap map) => RightClickRule.ToolsTake(_active >= 0, GameOrdersRightClick(map));

    /// <summary>Builds the menu on a map that just loaded; see <see cref="MapToolMenu.Prepare"/>.</summary>
    public void PrepareMenu()
    {
        if (_settings.ShowMapTools.Value)
        {
            _menu.Prepare(SceneSingleton<DynamicMap>.i, _tools, _icons, _shown);
        }
    }

    /// <summary>Per frame, after the HUD callout has found its label.</summary>
    public void Update(TextMeshProUGUI? hudStyle)
    {
        FinishDeactivation();
        RefreshChannels();
        var map = SceneSingleton<DynamicMap>.i;
        NoMapOverhaul.Vr.MapScreen.Bind(map);
        TrackMission(map);
        if (map == null || !(_settings.ShowMapTools.Value || _settings.PerfTestShowsDrawings))
        {
            Reset();
            return;
        }

        var input = ModTimings.Start();
        _context.BeginFrame(map);
        try
        {
        _store.MaxShapes = _settings.MapToolMaxShapes.Value;
        _store.MaxPoints = _settings.MapToolMaxPenPoints.Value;
        var open = DynamicMap.mapMaximized;
        if (open)
        {
            RefreshCustomColors();
            if (_shownChanged)
            {
                _shownChanged = false;
                _shown = MenuPlan.ShownTools(System.Array.ConvertAll(_shownSettings, entry => entry.Value));
                _menu.Reset();
                if (_active >= 0)
                {
                    Select(MenuPlan.OpeningTool(_shown, _active));
                }
            }

            Apply(_menu.TakeCommand());
            ApplySharingMenu();
            ApplyColorPanel();
            // Keys before the render, which switches the pointer catcher on or off, so the next click goes where the rail now says.
            if (KeysFree)
            {
                if (TakeChannelShortcut())
                {
                    // Channel keys belong to channel selection even when that channel is not configured.
                }
                else if (MapKeyBindings.IsDown(MapKey.Undo))
                {
                    _store.Undo();
                }
                else if (MapKeyBindings.IsDown(MapKey.Redo))
                {
                    _store.Redo();
                }
                else if (MapKeyBindings.IsDown(MapKey.Tools))
                {
                    Apply((MenuCommand.Toggle, 0));
                }
                else
                {
                    var keyed = MenuPlan.KeyedTool(_shown, _keyDown);
                    if (keyed >= 0)
                    {
                        Apply((MenuCommand.Tool, keyed)); // opens the rail on that tool if it's closed
                        if (_tools[keyed] is BearingRangeTool bearing && _bearingKeyTap.Press(UnityEngine.Time.unscaledTime))
                        {
                            bearing.StartAtOwnAircraft();
                        }
                        else if (_tools[keyed] is CircleTool circle && circle.OnKeyPress(UnityEngine.Time.unscaledTime))
                        {
                            _input.Cancel();
                        }
                    }
                }
            }

            _menu.Render(map, _tools, _icons, _shown, _keys, _active, _store, _context.Color, _customColors, hudStyle, ChannelStatus(), Channels,
                ReceiveChannels, MenuPlan.Share(_settings.MapSharingEnabled.Value && ChannelsValid, _store.DrawingChannel.Length > 0,
                    ReceiveChannels.Names.Count > 0, SharingConnected), AtcMode, _settings.MapToolAtcMode.Value, UnityEngine.Time.unscaledTime < _bandFlashUntil || DrawToIndicator().Length > 0,
                Roster(), _rosterPage);
        }
        else
        {
            Select(-1);
            _menu.Hide();
            if (_settings.MapChannelKeysInFlight.Value && ChannelsValid && Channels.Names.Count > 0 && KeysFree)
            {
                TakeChannelShortcut();
            }

            if (MapKeyBindings.IsDown(MapKey.WorldDrawings) && KeysFree)
            {
                _worldDrawingsHidden = !_worldDrawingsHidden;
                _worldLabels.Reset();
            }

            _editingChannels = false;
            _pickingColor = false;
        }

        _input.HoldWheel(_menu.WheelSteps);

        var receivedVersion = _visibleReceivedVersion;
        RefreshReceived(map);
        _context.UpdateCircleNames(_visibleReceived);
        if (receivedVersion != _visibleReceivedVersion)
        {
            // Snapshot replacements must have their displayed label boxes before a click can select them.
            _layer.Render(map, _store, _tools, hudStyle, _menu.Areas, _menu.LayoutVersion,
                _visibleReceived, _visibleReceivedVersion);
        }

        var activeTool = _active >= 0 ? _tools[_active] : null;
        if (activeTool is PenTool pen)
        {
            pen.ObserveModifier();
        }
        else if (activeTool is CircleTool circle)
        {
            circle.ObserveModifiers();
        }
        _input.Update(map, _menu.Catcher, activeTool, MenuPanelOpen, _editingChannels);
        _input.HoldMap(map, _menu.Hovered);
        // Without teammates' drawings there's nothing to name, so skip cursor projection and hit testing altogether.
        MapShape? hoveredAuthorShape = null;
        if (_erasableReceived.Count > 0)
        {
            // With the rail closed no catcher covers the map, so the cursor is on it where the game's own map takes it to be, off the Tools button.
            var cursor = _active >= 0 ? _input.Hover
                : open && !_menu.HeadHovered && map.IsCursorInMapRectangle() ? MapToolInput.CursorMeters(map) : null;
            if (cursor is { } at)
            {
                hoveredAuthorShape = _eraser.FindAt(at);
            }
        }

        _author.Hover(hoveredAuthorShape, Received, OwnerName);
        if (open)
        {
            _menu.ShowAuthor(_author.Name, hudStyle);
        }
        if (!MenuPanelOpen && _active >= 0 && _input.TakeRightClick(map, _menu.Catcher, _tools[_active].SnapsToUnits) is { } rightClick)
        {
            RightClick(map, _tools[_active], rightClick);
        }

        if (open && !MenuPanelOpen && _active >= 0)
        {
            _iconHover.Update(map, _menu.Catcher, (_tools[_active] as CircleTool)?.CenterUnitId ?? 0);
        }
        else
        {
            _iconHover.Reset();
        }

        ModTimings.Stop(ModSection.InputAndMenu, input);
        var world = ModTimings.Start();
        _context.UpdateCircleNames(_visibleReceived);
        var worldLabels = _worldDrawingsHidden ? null : _worldLabels;
        worldLabels?.Begin(hudStyle);
        if (_indexedReceivedVersion != _visibleReceivedVersion)
        {
            IndexVisibleReceived();
        }

        foreach (var tool in _tools)
        {
            if (tool != _circle)
            {
                tool.OnFrame(worldLabels);
            }
        }

        for (var i = 0; i < _receivedDynamic.Count; i++)
        {
            switch (_receivedDynamic[i])
            {
                case BearingRangeShape bearing when worldLabels != null: bearing.AddWorldLabel(_context, worldLabels); break;
                case TextNote note when worldLabels != null: note.AddWorldLabel(_context, worldLabels); break;
                case TrackMark track: _track.FollowReceived(track, worldLabels); break;
            }
        }

        if (worldLabels != null)
        {
            _circle.OnFrame(worldLabels);
            foreach (var circle in _receivedCircles)
            {
                circle.AddWorldRing(_context, worldLabels);
            }

            worldLabels.End();
        }

        ModTimings.Stop(ModSection.WorldLabels, world);
        _layer.Render(map, _store, _tools, hudStyle, _menu.Areas, _menu.LayoutVersion,
            _visibleReceived, _visibleReceivedVersion);
        }
        finally
        {
            _context.EndFrame();
        }
    }

    /// <summary>
    /// Master switch teardown: every graphic goes and the controls come straight back. The drawings stay for when it's
    /// on again. No tool code runs here, since a broken tool may be why the plugin is shutting down; the active tool
    /// hears it was switched off on the next update, if there is one.
    /// </summary>
    public void Reset(bool gameQuitting = false)
    {
        _pick = null;
        _inUse = System.Array.Empty<RunwayInUse>();
        _receivedPicks.Clear();
        _receivedInUse.Clear();
        _receivedEmergencies.Clear();
        _receivedDynamic.Clear();
        _receivedCircles.Clear();
        _indexedReceivedVersion = -1;
        _emergency = null;
        _editingChannels = false;
        _pickingColor = false;
        _input.Reset(gameQuitting);
        _iconHover.Reset();
        _menu.Reset();
        _layer.Reset();
        _worldLabels.Reset();
        if (_active >= 0)
        {
            _unfinished = _active;
            _active = -1;
        }
    }

    private void FinishDeactivation()
    {
        if (_unfinished >= 0)
        {
            var tool = _unfinished;
            _unfinished = -1;
            _tools[tool].OnDeactivate();
        }
    }

    public void RefreshChannels()
    {
        var broadcast = _settings.MapBroadcastChannels.Value;
        var receive = _settings.MapReceiveChannels.Value;
        // With Sharing off, a test's channel stays out of the player's lists: sharing uses the test's alone (SharingBroadcast).
        var perfJoins = _settings.MapSharingEnabled.Value ? PerfSharing : null;
        if (broadcast == _broadcastConfiguration && receive == _receiveConfiguration && ReferenceEquals(perfJoins, _configuredPerf))
        {
            return;
        }

        _broadcastConfiguration = broadcast;
        _receiveConfiguration = receive;
        _configuredPerf = perfJoins;
        if (perfJoins is { } perf)
        {
            // Last in its list, so the player's channels keep their shortcut slots.
            if (perf.Sends) broadcast += "," + PerfSharing.Channel;
            else receive += "," + PerfSharing.Channel;
        }

        ChannelsValid = DrawingChannels.TryConfigurePair(Channels, ReceiveChannels, broadcast, receive, out var error);
        ChannelError = error;
        if (ChannelsValid && perfJoins == null)
        {
            _settings.MapToolChannelColors.Value = ChannelColors.Migrate(Channels.Names,
                _settings.MapToolChannelColors.Value, _context.Color);
        }
        SetDrawingChannel(ChannelsValid ? Channels.Selected : string.Empty);
    }

    private void ApplySharingMenu()
    {
        var panel = _menu.Channels;
        if (panel == null)
        {
            _editingChannels = false;
            return;
        }

        if (panel.TakeApply())
        {
            if (!DrawingChannels.TryConfigurePair(Channels, ReceiveChannels, panel.DraftBroadcast, panel.DraftReceive, out var error))
            {
                panel.ShowError(error);
            }
            else
            {
                _settings.MapToolChannelColors.Value = panel.DraftColors;
                _settings.MapBroadcastChannels.Value = string.Join(",", Channels.Names);
                _settings.MapReceiveChannels.Value = string.Join(",", ReceiveChannels.Names);
                _settings.MapSharingEnabled.Value = panel.DraftEnabled;
                RefreshChannels();
                if (_settings.MapToolColorFollowsChannel.Value &&
                    ChannelColors.TryFind(panel.DraftColors, Channels.Selected, out var color))
                {
                    SetDrawingColor(color);
                }
                panel.Close();
            }
        }

        if (panel.Open && !_editingChannels && _active >= 0)
        {
            Drop(_tools[_active]);
        }

        if (panel.Open && (Input.GetKeyDown(KeyCode.Escape) || !_input.CaptureMenuKeyboard()))
        {
            panel.Close();
        }

        _editingChannels = panel.Open;
    }

    /// <summary>
    /// The colour picker: Add saves the colour in the next custom slot and draws with it, or for a colour a swatch already
    /// has, just draws with it, which picks that swatch (<see cref="CustomColors.With"/>). Escape cancels. Opening the
    /// Channels panel closes it. It has no text field, so while it's open only Escape is held from the game's menu
    /// (<see cref="MapToolInput.Update"/>) and the map key still closes the map, which cancels it. A press on it holds the
    /// mouse until release, so dragging on the wheel doesn't pan the map.
    /// </summary>
    private void ApplyColorPanel()
    {
        var panel = _menu.ColorPanel;
        if (panel == null)
        {
            _pickingColor = false;
            return;
        }

        if (panel.Open && _menu.Channels is { Open: true })
        {
            panel.Close();
        }

        if (panel.TakeAdd())
        {
            var color = panel.Picked;
            SaveCustomColors(CustomColors.With(_customColors, color));
            PickDrawingColor(color);
            panel.Close();
        }

        if (panel.Open && !_pickingColor && _active >= 0)
        {
            Drop(_tools[_active]);
        }

        if (panel.Open && panel.Pressed)
        {
            _input.HoldMouseUntilRelease();
        }

        if (panel.Open && Input.GetKeyDown(KeyCode.Escape))
        {
            panel.Close();
        }

        _pickingColor = panel.Open;
    }

    /// <summary>Reads the custom colours again when the setting's text changes, as when Add or a right-click saves it.</summary>
    private void RefreshCustomColors()
    {
        var text = _settings.MapToolCustomColors.Value;
        if (text == _customConfiguration)
        {
            return;
        }

        _customConfiguration = text;
        _customColors = CustomColors.Parse(text);
    }

    private void SaveCustomColors(IReadOnlyList<ShapeColor> colors)
    {
        if (ReferenceEquals(colors, _customColors))
        {
            return;
        }

        _settings.MapToolCustomColors.Value = CustomColors.Format(colors);
        RefreshCustomColors();
    }

    /// <summary>A picked colour: the drawing colour, and the colour of the channel drawn to while Colour per channel is on.</summary>
    private void PickDrawingColor(ShapeColor color)
    {
        if (_settings.MapToolColorFollowsChannel.Value)
        {
            _settings.MapToolChannelColors.Value =
                ChannelColors.With(_settings.MapToolChannelColors.Value, _store.DrawingChannel, color);
        }

        SetDrawingColor(color);
    }

    private void SetDrawingColor(ShapeColor color)
    {
        _settings.MapToolColor.Value = color.ToColor32();
        if (_active >= 0)
        {
            _tools[_active].InvalidateOverlay(); // a preview draws in the picked colour
        }
    }

    private System.Numerics.Vector2 ScreenPointerInIconUnits()
    {
        var mouse = MapScreen.Mouse;
        var scale = _map != null ? MapToolInput.PixelsPerIconUnit(_map) : 1f;
        return new System.Numerics.Vector2(mouse.x / scale, mouse.y / scale);
    }

    private void SetDrawingChannel(string channel)
    {
        if (_store.DrawingChannel == channel)
        {
            return;
        }

        if (_active >= 0 && _tools[_active].InProgress)
        {
            Drop(_tools[_active]);
        }

        _store.DrawingChannel = channel;
        if (_settings.MapToolColorFollowsChannel.Value &&
            ChannelColors.TryFind(_settings.MapToolChannelColors.Value, channel, out var color))
        {
            SetDrawingColor(color);
        }
    }

    private string DrawToIndicator() => MenuPlan.DrawTo(_settings.MapToolShowDrawTo.Value, _settings.MapSharingEnabled.Value, _store.DrawingChannel);

    private bool TakeChannelShortcut()
    {
        for (var index = 0; index < MapKey.Channels.Count; index++)
        {
            if (!MapKeyBindings.IsDown(MapKey.Channels[index]))
            {
                continue;
            }

            if (ChannelsValid && Channels.TrySelect(index))
            {
                SetDrawingChannel(Channels.Selected);
                _bandFlashUntil = UnityEngine.Time.unscaledTime + BandFlashSeconds;
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// The PLAYERS roster for the menu, or null with sharing off. Asked for again twice a second, when the channel changes
    /// and after a block, and the same list while the rows stay the same, so the menu lays out again only when they change.
    /// </summary>
    private List<RosterRow>? Roster()
    {
        if (!_settings.MapSharingEnabled.Value || RosterOf == null)
        {
            return _roster = null;
        }

        var channel = _store.DrawingChannel;
        var now = UnityEngine.Time.unscaledTime;
        if (_roster != null && channel == _rosterChannel && now < _nextRoster)
        {
            return _roster;
        }

        _rosterChannel = channel;
        _nextRoster = now + 0.5f;
        var rows = RosterOf(channel);
        if (_roster == null || !rows.SequenceEqual(_roster))
        {
            _roster = rows;
        }

        _rosterPage = Mathf.Min(_rosterPage, PlayerRoster.Pages(_roster.Count) - 1);
        return _roster;
    }

    /// <summary>
    /// Hides what the blocked players send when the setting's text changes, as when Block or Unblock saves it or the
    /// config file is edited.
    /// </summary>
    public void RefreshBlockedPlayers()
    {
        var text = _settings.MapBlockedPlayers.Value;
        if (text == _blockedConfiguration)
        {
            return;
        }

        _blockedConfiguration = text;
        Received.SetBlocked(PlayerBlocks.Parse(text));
    }

    private string ChannelStatus()
    {
        var receives = ReceiveChannels.Names.Count > 0;
        var key = (_store.DrawingChannel, receives, ChannelError, _settings.MapSharingEnabled.Value, SharingStatus, AtcMode, OtherVersionCount);
        if (key != _sharingStatusKey || _sharingStatus.Length == 0)
        {
            _sharingStatusKey = key;
            var status = _settings.MapSharingEnabled.Value ? SharingStatus : "Sharing off.";
            _sharingStatus = !ChannelsValid ? "Local. " + ChannelError
                : _store.DrawingChannel.Length == 0 ? (receives ? "Receive only. " : "Local. ") + status
                : (AtcMode ? "ATC mode. " : string.Empty) + "Broadcast: " + _store.DrawingChannel + ". " + status;
            if (ChannelsValid && _settings.MapSharingEnabled.Value)
                _sharingStatus = MenuPlan.WithVersionWarning(_sharingStatus, OtherVersionCount);
        }

        return _sharingStatus;
    }

    /// <summary>
    /// Missions discard drawings; team changes make all prior work local-only, including undo, and discard cached knowledge.
    /// </summary>
    public void TrackMission(DynamicMap? map)
    {
        var current = map == null ? null : map;
        var hq = current != null ? current.HQ : null;
        var mission = MissionManager.i;
        var start = mission != null ? mission.multiplayerStartTime : 0;
        var newMission = !ReferenceEquals(current, _map) || !ReferenceEquals(mission, _mission) || start != _missionStart;
        if (!newMission && ReferenceEquals(hq, _hq))
        {
            return;
        }

        _map = current;
        _hq = hq;
        _mission = mission;
        _missionStart = start;
        MissionVersion++;
        Select(-1);
        FinishDeactivation();
        if (newMission) _store.Reset();
        else _store.KeepLocal();
        if (newMission) _killedUnits.Clear();
        if (newMission) _worldDrawingsHidden = false;
        Received.Clear();
        _context.ForgetUnits();
        if (newMission) foreach (var tool in _tools)
        {
            tool.OnMissionStart();
        }
    }

    /// <summary>
    /// A unit was destroyed (<see cref="UnitKillPatch"/>): its drawings (<see cref="UnitDeath"/>) go from the store and
    /// its undo history, so sharing drops them from teammates' maps with the next snapshot, and a teammate's drawings on
    /// it hide here at once, also from a teammate whose build keeps them as lost.
    /// </summary>
    public void OnUnitKilled(uint unitId)
    {
        if (unitId == 0 || !_killedUnits.Add(unitId))
        {
            return;
        }

        UnitDeath.ForgetDrawings(_store, RouteProgress, unitId);
        _receivedKey = (-1, -1f, false, false, -1);
    }

    /// <summary>A building the game repaired is back under the same ID, so drawings on it show and its next kill counts.</summary>
    public void OnUnitRepaired(uint unitId)
    {
        if (_killedUnits.Remove(unitId))
        {
            _receivedKey = (-1, -1f, false, false, -1);
        }
    }

    /// <summary>
    /// Which received drawings show, worked out again when they change, on each of the game's 10 Hz map refreshes, and
    /// when the perf test changes what it shows. A drawing hides while a unit it's on was never known to the player's
    /// side, which the map refresh is quick enough for, and for good once the unit is destroyed
    /// (<see cref="UnitDeath"/>); a track going stale leaves it showing, as lost.
    /// </summary>
    private void RefreshReceived(DynamicMap map)
    {
        var key = (Received.Version, map.mapLastUpdated, _settings.PerfTestShowsDrawings, PerfShowsReceived, _autoTracksVersion);
        if (key.Equals(_receivedKey))
        {
            return;
        }

        _receivedKey = key;
        _receivedCandidates.Clear();
        var received = Received.Shapes;
        var testing = _settings.PerfTestShowsDrawings;
        for (var i = 0; i < received.Count; i++) // foreach over the interface would allocate an enumerator every frame
        {
            if (testing && !(PerfShowsReceived && received[i].Channel == PerfSharing.Channel))
            {
                continue;
            }

            if (SharedShapeVisibility.HasKnownAnchors(received[i], _knowsSharedUnit) && !UnitDeath.TakesShape(received[i], _isKilledUnit))
            {
                _receivedCandidates.Add(received[i]);
            }
        }

        _receivedCandidates.AddRange(_autoTracks);

        var changed = _receivedCandidates.Count != _visibleReceived.Count;
        for (var i = 0; !changed && i < _receivedCandidates.Count; i++)
        {
            changed = !ReferenceEquals(_receivedCandidates[i], _visibleReceived[i]);
        }

        if (changed)
        {
            (_visibleReceived, _receivedCandidates) = (_receivedCandidates, _visibleReceived);
            _erasableReceived = _visibleReceived.GetRange(0, _visibleReceived.Count - _autoTracks.Count);
            _visibleReceivedVersion++;
        }
    }

    /// <summary>Splits <see cref="_visibleReceived"/> by kind once per change rather than scanning it twice every frame.</summary>
    private void IndexVisibleReceived()
    {
        _indexedReceivedVersion = _visibleReceivedVersion;
        _receivedEmergencies.Clear();
        _receivedPicks.Clear();
        _receivedInUse.Clear();
        _receivedDynamic.Clear();
        _receivedCircles.Clear();
        for (var i = 0; i < _visibleReceived.Count; i++)
        {
            var shape = _visibleReceived[i];
            switch (shape)
            {
                case EmergencyStatus status:
                    _receivedEmergencies[status.Aircraft.UnitId] = status.Emergency;
                    break;
                case RunwayPick pick:
                    _receivedPicks.Add(pick);
                    break;
                case RunwayInUse inUse:
                    _receivedInUse.Add(inUse);
                    break;
                case CircleShape circle:
                    _receivedCircles.Add(circle);
                    break;
                case BearingRangeShape or TextNote or TrackMark:
                    _receivedDynamic.Add(shape);
                    break;
            }
        }

        _waypoints.OnReceivedChanged(_visibleReceived);
    }

    /// <summary>
    /// ATC mode's automatic tracks, from the plugin's map refresh. They show with the received drawings but live only
    /// here: never sent, never in the undo history, and the eraser passes over them to what's beneath, since no teammate owns them. Their ids
    /// count up from the bottom of the range, clear of the store's and the received ones. One that stays keeps its mark,
    /// channel switches included, so its data block keeps its trend. They're on the channel new drawings go to, so they never draw dimmed.
    /// </summary>
    public void SetAutoTracks(IReadOnlyList<(uint UnitId, System.Numerics.Vector2 Position, ShapeColor Color)> aircraft)
    {
        var changed = aircraft.Count != _autoTracks.Count;
        for (var i = 0; !changed && i < aircraft.Count; i++)
        {
            changed = _autoTracks[i].At.UnitId != aircraft[i].UnitId || _autoTracks[i].Color != aircraft[i].Color ||
                _autoTracks[i].Channel != _store.DrawingChannel;
        }

        if (!changed)
        {
            return;
        }

        var next = new List<TrackMark>(aircraft.Count);
        foreach (var (unitId, position, color) in aircraft)
        {
            var mark = _autoTracks.Find(kept => kept.At.UnitId == unitId && kept.Color == color) ??
                new TrackMark(new MapPoint(position, unitId), color) { Id = _nextAutoTrackId++, IsAutomatic = true };
            mark.MoveTo(_store.DrawingChannel);
            next.Add(mark);
        }

        _autoTracks = next;
        _autoTracksVersion++;
    }

    private bool CanEraseReceived(MapShape shape) => SharingEligible && RequestSharedErase != null &&
        (CanRequestSharedErase?.Invoke(shape) ?? false);

    private void Apply((MenuCommand Command, int Index) command)
    {
        switch (command.Command)
        {
            case MenuCommand.Toggle:
                Select(_active >= 0 ? -1 : MenuPlan.OpeningTool(_shown, _openingTool));
                break;
            case MenuCommand.Tool:
                Select(command.Index);
                break;
            case MenuCommand.Option when _active >= 0:
                _tools[_active].OnOption(command.Index);
                _tools[_active].InvalidateOverlay();
                break;
            case MenuCommand.Swatch:
                PickDrawingColor(ShapeColor.Palette[command.Index]);
                break;
            case MenuCommand.CustomSwatch when command.Index < _customColors.Count:
                PickDrawingColor(_customColors[command.Index]);
                break;
            case MenuCommand.CustomSwatch when command.Index == _customColors.Count && _menu.ColorPanel != null:
                _menu.ColorPanel.Show(_context.Color);
                break;
            case MenuCommand.RemoveCustomSwatch when _map != null && !GameOrdersRightClick(_map):
                // The drawing colour stays as it is, even if it was this one.
                SaveCustomColors(CustomColors.Without(_customColors, command.Index));
                break;
            case MenuCommand.Undo:
                _store.Undo();
                break;
            case MenuCommand.Redo:
                _store.Redo();
                break;
            case MenuCommand.Clear:
                _store.Clear();
                break;
            case MenuCommand.StepChannel when ChannelsValid && Channels.TryStep(command.Index):
                SetDrawingChannel(Channels.Selected);
                break;
            case MenuCommand.ToggleSharing:
                _settings.MapSharingEnabled.Value = !_settings.MapSharingEnabled.Value;
                RefreshChannels();
                break;
            case MenuCommand.ToggleAtc:
                _settings.MapToolAtcMode.Value = !_settings.MapToolAtcMode.Value;
                break;
            case MenuCommand.EditChannels:
                _menu.ColorPanel?.Close();
                _menu.Channels?.OpenDraft(Channels, ReceiveChannels, _settings.MapSharingEnabled.Value,
                    _settings.MapToolChannelColors.Value, _context.Color);
                break;
            case MenuCommand.StepPlayers when _roster != null:
                _rosterPage = Mathf.Clamp(_rosterPage + command.Index, 0, PlayerRoster.Pages(_roster.Count) - 1);
                break;
            case MenuCommand.BlockPlayer when _roster != null && _rosterPage * PlayerRoster.PageSize + command.Index < _roster.Count:
                _settings.MapBlockedPlayers.Value = PlayerBlocks.Toggle(_settings.MapBlockedPlayers.Value,
                    _roster[_rosterPage * PlayerRoster.PageSize + command.Index].Id);
                RefreshBlockedPlayers();
                _nextRoster = 0f;
                break;
        }
    }

    /// <summary>
    /// A right-click on the map with the menu open, from any tool: cancels what's half-drawn, else removes the tool's
    /// own mark under it, else deletes the drawing in the eraser's reach. The game reads the same click for a move
    /// order, which wins (see <see cref="RightClickRule"/>).
    /// </summary>
    private void RightClick(DynamicMap map, MapTool tool, MapPointer pointer)
    {
        var shape = _eraser.FindAt(pointer.Position);
        switch (RightClickRule.Decide(menuOpen: true, GameOrdersRightClick(map), tool.InProgress, tool.HasMarkAt(pointer.Position), shape != null))
        {
            case RightClickAction.Cancel:
                Drop(tool);
                break;
            case RightClickAction.RemoveMark:
                tool.OnRightClick(pointer);
                break;
            case RightClickAction.Delete:
                _eraser.TryErase(shape!);
                break;
        }
    }

    /// <summary>
    /// The test <c>DynamicMap.MapControls</c> makes before a right-click move order: the first selected icon is a
    /// friendly unit that takes commands, outside the mission editor.
    /// </summary>
    private static bool GameOrdersRightClick(DynamicMap map) =>
        GameManager.gameState != GameState.Editor && map.selectedIcons.Count > 0 &&
        map.selectedIcons[0] is UnitMapIcon icon && icon.unit != null && icon.unit is ICommandable &&
        DynamicMap.GetFactionMode(icon.unit.NetworkHQ) == FactionMode.Friendly;

    private void Drop(MapTool tool)
    {
        _input.Cancel();
        tool.OnDeactivate();
        tool.InvalidateOverlay();
    }

    private void Select(int tool)
    {
        if (tool == _active)
        {
            return;
        }

        if (_active >= 0)
        {
            Drop(_tools[_active]);
        }

        _active = tool;
        if (_active >= 0)
        {
            _openingTool = _active;
            _tools[_active].OnActivate();
            _tools[_active].InvalidateOverlay();
        }
    }
}
