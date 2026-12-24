using NoMapOverhaul.Diagnostics;
using NoMapOverhaul.Hud;
using NoMapOverhaul.MapTools;
using NoMapOverhaul.MapTools.Text;
using BepInEx.Configuration;
using UnityEngine;

namespace NoMapOverhaul;

/// <summary>
/// Persistent settings, edited through the map UI or ConfigurationManager (F1). F1 lists sections in
/// the order they are first bound and settings in bind order within a section, so this constructor reads top to bottom
/// like the window: each feature's on/off switch first, tuning knobs marked advanced so F1 hides them by default.
/// </summary>
internal sealed class ModSettings
{
    private readonly ConfigFile _config;

    /// <summary>F1 lists higher Order first, so counting down keeps bind order. A setting bound without <see cref="Bind{T}"/> has Order 0 and goes last in its section.</summary>
    private int _order = 1000;

    public ModSettings(ConfigFile config)
    {
        _config = config;

        Enabled = Bind(SettingSections.General, "Enabled", true, "Enabled", "Off hides everything this mod draws, as if it were not installed. Useful for checking whether a problem comes from the mod or the game.");

        MapRunways = Bind(SettingSections.MapRunways, "ShowRunways", true, "Show runways", "Draw friendly runways and their numbers on the minimap and full map.");
        RunwayColor = Bind(SettingSections.MapRunways, "RunwayColor", Color.black, "Runway colour", "Fill colour of runway strips.");
        RunwayLabelColor = Bind(SettingSections.MapRunways, "RunwayLabelColor", Color.white, "Number colour", "Colour of the runway numbers on the map.");
        RunwayBothEnds = Bind(SettingSections.MapRunways, "NumberBothEnds", true, "Number both ends", "Number both ends of every runway. Off hides the number at the end of a one-way runway that the game never lands you from.");
        RunwayNumbersOnRunway = Bind(SettingSections.MapRunways, "NumbersOnRunway", true, "Numbers on runway", "Once you zoom in far enough for a number to fit across its runway, draw it on the runway at that end, the way it's painted, upright like the rest of the map's text.");
        RunwayNumbersOnRunwayFrom = Bind(SettingSections.MapRunways, "NumbersOnRunwayFrom", 0.75f, "On runway from", "How large a number must be able to show across its runway, as a multiple of its size beside the runway, before it moves onto it. Higher waits until you're zoomed in further.", new AcceptableValueRange<float>(0.5f, 5f));
        RunwayNumbersTurn = Bind(SettingSections.MapRunways, "NumbersOnRunwayTurn", false, "Turn with runway", "Turn a number on the runway to read for a pilot landing there, like the paint, instead of keeping it upright.");
        RunwayPaintedNumbers = Bind(SettingSections.MapRunways, "PaintedNumbers", false, "Number as painted", "Where the number painted on a runway differs from the game's own, show the paint: 34/16 rather than 33/15 on Feldspar's crossing runway, and 14/32 rather than 13/31 on Harmony Sands' southwest runway. Off shows the game's number, the one ATC calls. Applies to the map and the HUD callout.");
        RunwayLabelSize = Bind(SettingSections.MapRunways, "RunwayLabelSize", 10f, "Number size", "Runway number size on the full map.", new AcceptableValueRange<float>(4f, 64f), advanced: true);
        MinimapRunwayLabelSize = Bind(SettingSections.MapRunways, "MinimapRunwayLabelSize", 8f, "Minimap number size", "Runway number size on the minimap, which shows a smaller area.", new AcceptableValueRange<float>(4f, 64f), advanced: true);
        RunwayMinWidth = Bind(SettingSections.MapRunways, "RunwayMinWidth", 6f, "Minimum width", "Narrowest a runway strip gets when zoomed out, in map icon units.", new AcceptableValueRange<float>(1f, 30f), advanced: true);
        RunwayNumbersMinGridSquare = Bind(SettingSections.MapRunways, "NumbersMinGridSquare", 100f, "Numbers from zoom", "On the full map, hide every runway number while one grid square is narrower than this on screen, in map icon units, so zoomed far out they don't pile onto the airbases. The minimap always shows them. 0 always shows them.", new AcceptableValueRange<float>(0f, 1000f), advanced: true);

        CentreLine = Bind(SettingSections.MapCentreLine, "ShowCentreLine", true, "Show centre line", "Draw a dashed line down the middle of each runway, between its ends.");
        CentreLineColor = Bind(SettingSections.MapCentreLine, "Color", Color.white, "Line colour", "Colour of the runway centre line.");
        CentreLineWidth = Bind(SettingSections.MapCentreLine, "Width", 1f, "Line width", "Centre line width, in map icon units.", new AcceptableValueRange<float>(0.25f, 6f));
        CentreLineDash = Bind(SettingSections.MapCentreLine, "DashLength", 30f, "Dash length (m)", "Length of each dash on the ground, in metres, so the dashes grow as you zoom in like the paint. Zoomed out, once a dash would be shorter than 2 map icon units, the line isn't drawn.", new AcceptableValueRange<float>(5f, 500f));
        CentreLineGap = Bind(SettingSections.MapCentreLine, "GapLength", 60f, "Gap length (m)", "Length of the gap between dashes on the ground, in metres.", new AcceptableValueRange<float>(5f, 500f));

        ApproachLine = Bind(SettingSections.MapApproachLine, "ShowLine", true, "Show approach line", "Draw a dashed straight-in line off the end you'd land at: the nearest runway's as you fly near it, or the end you target with the map's Runway tool. Off leaves the targeted end's traffic pattern and way in, which have their own switches.");
        ApproachRangeKm = Bind(SettingSections.MapApproachLine, "TriggerRangeKm", 5f, "Show within (km)", "Show the approach line, and the HUD runway callout, for the nearest runway within this distance. A runway end targeted with the map's Runway tool shows at any distance instead.", new AcceptableValueRange<float>(0.5f, 30f));
        ApproachLineLengthKm = Bind(SettingSections.MapApproachLine, "LineLengthKm", 5f, "Line length (km)", "Length of the dashed centerline drawn off the runway end. Each dash plus gap is half a distance mark: 500 m in kilometres.", new AcceptableValueRange<float>(0.5f, 30f));
        ApproachLineColor = Bind(SettingSections.MapApproachLine, "LineColor", new Color(0f, 0.85f, 0f, 0.7f), "Line colour", "Colour of the dashed approach line on the map. Keep it fainter than the runway so the two read apart. The distance numbers use it at full strength.");
        ApproachDistanceMarks = Bind(SettingSections.MapApproachLine, "DistanceMarks", true, "Distance marks", "Cross the approach line at every whole kilometre or nautical mile from the runway end, in the map tools' Distance units, and number the marks once you're zoomed in far enough to read them.");
        ApproachCarriers = Bind(SettingSections.MapApproachLine, "Carriers", true, "Carrier approach", "Let the approach line come off a friendly carrier's deck too, chosen like a runway or targeted with the Runway tool, and moving with the ship along with its traffic pattern. The ship's icon marks the deck, so it gets no strip or number.");
        ApproachLineWidth = Bind(SettingSections.MapApproachLine, "LineWidth", 1f, "Line width", "Width of the approach line, the traffic pattern, the carrier orbit and the way in, in map icon units.", new AcceptableValueRange<float>(0.5f, 10f), advanced: true);
        ApproachBorderWidth = Bind(SettingSections.MapApproachLine, "BorderWidth", 1f, "Border width", "Width of the dark border around the approach line, the traffic pattern, the carrier orbit and the way in, in map icon units, in Map / Outline's colour. 0 turns it off.", new AcceptableValueRange<float>(0f, 6f), advanced: true);

        ApproachPattern = Bind(SettingSections.MapApproachPattern, "ShowPattern", true, "Show traffic pattern", "For the runway end you target with the map's Runway tool, draw the traffic pattern to it: upwind beside the runway and past its far end, crosswind, downwind, base, and final, with an arrow on each leg for the way it's flown. It's on the left, or on a carrier on the right for a VTOL aircraft, and on parallel runways on the side away from the other runway. Flip in the Runway tool's strip moves it. On a carrier deck, Orbit in the Runway tool adds its orbit and the turn in from it. Slot in the Runway tool turns base 10 seconds later per place in line. The nearest runway's automatic line never gets one.");
        ApproachPatternOffsetNm = Bind(SettingSections.MapApproachPattern, "DownwindOffsetNm", 2.5f, "Downwind offset (nm)", "How far the downwind leg runs from the runway centre line. Base is turned once the runway end is 45 degrees behind, so final is this long too, plus about 1 nm for each later Slot in the Runway tool (about 0.33 nm on a carrier's VTOL circuit). On a carrier, a VTOL aircraft's circuit is 1 nm whatever this is.", new AcceptableValueRange<float>(0.5f, 5f));
        ApproachPatternUpwindNm = Bind(SettingSections.MapApproachPattern, "UpwindNm", 0.5f, "Upwind (nm)", "How far the upwind leg runs past the far end of the runway before the crosswind turn.", new AcceptableValueRange<float>(0f, 5f));
        ApproachJoinGuidance = Bind(SettingSections.MapApproachPattern, "ShowJoinGuidance", true, "Show the way in", "For the runway end you target, draw dashes from your aircraft to the way into its pattern, chosen by where you are: a straight-in lined up 3 nm out, or further for a later Slot, when you're in front of the runway, a 45 degree entry onto midfield downwind from the pattern side, across the runway's middle onto downwind from the other side, or onto a carrier's orbit. None inside the pattern.");

        ShowAirbaseNames = Bind(SettingSections.MapAirbaseNames, "ShowNames", true, "Show airbase names", "Name your faction's airbases just under them on the full map.");
        AirbaseNameColor = Bind(SettingSections.MapAirbaseNames, "Color", new Color(0.75f, 1f, 0.75f, 1f), "Name colour", "Colour of the airbase names, a fainter version of the runway numbers' green by default. Much lower alpha loses the green text over the map's green linework.");
        AirbaseNameSize = Bind(SettingSections.MapAirbaseNames, "Size", 14f, "Name size", "Airbase name size on the map.", new AcceptableValueRange<float>(4f, 64f), advanced: true);

        ShowBoundaries = Bind(SettingSections.MapAirbaseBoundary, "ShowBoundary", true, "Show landing zone", "Shade each friendly airbase's landing zone: stop inside it after landing and the sortie ends as returned instead of crashed. The same circle is the capture zone. Uses the game's friendly map colour.");
        BoundaryFillOpacity = Bind(SettingSections.MapAirbaseBoundary, "FillOpacity", 0.01f, "Fill opacity", "Opacity of the shaded zone, 0 to 1. The game blends in linear colour space, so small values already read strongly over the dark map.", new AcceptableValueRange<float>(0f, 1f), advanced: true, display: new() { ShowRangeAsPercent = false });
        BoundaryEdgeOpacity = Bind(SettingSections.MapAirbaseBoundary, "EdgeOpacity", 0.1f, "Edge opacity", "Opacity of the zone's edge line, 0 to 1. 0 hides it.", new AcceptableValueRange<float>(0f, 1f), advanced: true, display: new() { ShowRangeAsPercent = false });

        OutlineColor = Bind(SettingSections.MapOutline, "OutlineColor", Color.black, "Outline colour", "Dark rim around runways, approach dashes, and map text so they stay readable over bright map linework.", advanced: true);
        TextOutlineWidth = Bind(SettingSections.MapOutline, "TextOutlineWidth", 2f, "Text outline width", "Rim width around runway numbers and airbase names, in map icon units, in the outline colour. 0 turns it off.", new AcceptableValueRange<float>(0f, 3f), advanced: true);
        OutlineWidth = Bind(SettingSections.MapOutline, "OutlineWidth", 1f, "Outline width", "Rim width around runways, in map icon units; the approach line, traffic pattern, orbit and way in have their own Border width under Map / Approach Line. 0 turns it off. Text outline width sets the rim around map text.", new AcceptableValueRange<float>(0f, 6f), advanced: true);

        BaseMapColor = Bind(SettingSections.MapBaseMap, "BaseMapColor", Color.green, "Base map colour", "Colour of the terrain and coastline on the minimap and full map. At the default, the game's stock green, the map follows the game's colour theme.");
        Greyscale = Bind(SettingSections.MapBaseMap, "Greyscale", false, "Greyscale", "Show the terrain and coastline in grey without changing the saved Base map colour. Grid lines keep Grid colour.");
        GridColor = Bind(SettingSections.MapBaseMap, "GridColor", Color.green, "Grid colour", "Colour of the grid lines on the minimap and full map. Grid square labels keep theirs. At the default, the game's stock green, the grid follows the game's colour theme.");

        SupplyMapGlyphs = Bind(SettingSections.MapSupplySources, "ShowGlyphs", true, "Supply glyphs", "Show your side's ammo and fuel sources on the minimap and full map with an ammo or fuel glyph instead of their own icon, and name an airbase's ammo and fuel with glyphs after its name. A unit that supplies both gets the ammo glyph.");

        HudCallout = Bind(SettingSections.HudRunwayCallout, "ShowRunwayCallout", true, "Show runway callout", "Label the nearest runway end in the 3D view, for ATC calls.");
        HudPatternSlope = Bind(SettingSections.HudRunwayCallout, "PatternGlideslope", true, "Pattern glide slope", "Show the selected runway's approach and turn heights in cockpit view. With gear down, the game's glide slope takes over final when it appears.");
        HudPatternGearUpRangeNm = Bind(SettingSections.HudRunwayCallout, "PatternGearUpRangeNm", 4f, "Gear-up pattern range (NM)", "With gear up, show the cockpit pattern within this many nautical miles of the nearest point on the selected runway. With gear down, there is no range limit.", new AcceptableValueRange<float>(1f, 10f));
        HudGearDownOnly = Bind(SettingSections.HudRunwayCallout, "OnlyWithGearDown", false, "Only with gear down", "Show the callout only while the landing gear is down.");
        HudAirbaseName = Bind(SettingSections.HudRunwayCallout, "IncludeAirbaseName", true, "Include airbase name", "Prefix the callout with the abbreviated airbase name, e.g. NBSCLI RWY 27.");
        HudColor = Bind(SettingSections.HudRunwayCallout, "CalloutColor", new Color(0.2f, 1f, 0.2f, 1f), "Callout colour", "Colour of the HUD runway callout.");

        FormationInfo = Bind(SettingSections.HudFormationInfo, "ShowOnFriendlyHover", true, "Show formation info", "When the HUD names a friendly aircraft near your aim, add its range, closure rate, height above or below you, and a rough time to reach it. Never shown for enemy or neutral aircraft.");
        FormationRangeNm = Bind(SettingSections.HudFormationInfo, "FormationRangeNm", FormationRange.DefaultNauticalMiles, "Formation range", "Farthest a friendly aircraft can be and still show formation info. The file uses nautical miles, from 0.1 to 50. Use 51 for Unlimited.",
            new AcceptableValueRange<float>(FormationRange.MinNauticalMiles, FormationRange.UnlimitedNauticalMiles),
            display: new ConfigurationManagerAttributes { CustomDrawer = DrawFormationRange });
        TargetEta = Bind(SettingSections.HudFormationInfo, "ShowTargetEta", true, "Show target ETA", "Beside the game's range under your target on the HUD, add a rough time to reach it. A ground target, or a target your side has lost track of, reads a dash.");
        WeaponEta = Bind(SettingSections.HudFormationInfo, "ShowWeaponEta", true, "Show weapon ETA", "Left of your target on the HUD, show a selected bomb's fall time or an estimate of how long the selected missile would take to reach it if fired now (TOF ~23s), and beside your missiles in flight their time to impact (TTI 18s), one per missile type and target.");
        EstimatePrecision = Bind(SettingSections.HudFormationInfo, "EstimatePrecision", Hud.EstimatePrecision.WithinASecond, "Estimate precision", "How closely the missile time estimate (TOF, and the TTI it counts down from) is worked out. Perfect: closest, about 0.01 ms per frame. ±1 s (default): within about a second, about 0.004 ms. Rough: within about 1.5 s, about 0.002 ms. In the file: Perfect, WithinASecond, or Rough.",
            advanced: true, display: new ConfigurationManagerAttributes { CustomDrawer = DrawEstimatePrecision });

        MarkAmmoSources = Bind(SettingSections.HudSupplySources, "MarkAmmoSources", true, "Mark ammo sources", "With the landing gear down, tag your side's ammo sources near you on the HUD with an ammo glyph, the distance and the ammunition the source holds, and ! when that won't cover a full rearm of your loadout as it is now.");
        MarkFuelSources = Bind(SettingSections.HudSupplySources, "MarkFuelSources", true, "Mark fuel sources", "With the landing gear down, tag your side's fuel sources near you on the HUD with a fuel glyph and the distance. The game doesn't track how much fuel a source holds, so no amount shows.");
        SupplyRangeKm = Bind(SettingSections.HudSupplySources, "RangeKm", SupplyPicker.DefaultRangeKm, "Range (km)", "Tag only sources within this distance.", new AcceptableValueRange<float>(1f, 10f));
        SupplySourcesPerKind = Bind(SettingSections.HudSupplySources, "PerKind", SupplyPicker.DefaultPerKind, "Sources per kind", "Most tags of each kind, nearest first: 2 tags the two nearest ammo sources and the two nearest fuel sources. Sources bunched together on screen, like trucks outside a depot, share one tag, and an ammo tag shows their total stock.", new AcceptableValueRange<int>(1, 5));
        SupplyHudIconSize = Bind(SettingSections.HudSupplySources, "IconSize", SupplyTags.DefaultIconPercent, "Icon size (%)", "Height of the ammo or fuel glyph before each tag's text, as a percentage of the text size.", new AcceptableValueRange<int>(30, 150));

        ShowMapTools = Bind(SettingSections.MapToolsGeneral, "ShowTools", true, "Show map tools", "Show the Tools button on the full map and everything drawn with it. Off hides both; drawings come back when it's on again, until you leave the mission.");
        MapToolShowOnMinimap = Bind(SettingSections.MapToolsGeneral, "ShowOnMinimap", true, "Show on minimap", "Show drawings on the minimap as well as the full map. Off keeps the minimap clear; the full map and the 3D labels still show them.");
        MapToolShowDrawTo = Bind(SettingSections.MapToolsGeneral, "ShowDrawTo", true, "Show draw-to channel", "While sharing is on with a broadcast channel, name the channel new drawings go to beside the Tools button on the full map with the menu closed.");
        MapToolCirclesIn3D = Bind(SettingSections.MapToolsGeneral, "ShowCirclesIn3D", true, "Circles in 3D view", "Draw each circle in the 3D view as well, as a thin ring level with its centre: a unit's altitude, or the ground under a fixed point.");
        MapToolUnits = Bind(SettingSections.MapToolsGeneral, "DistanceUnits", UnitsSetting.Game, "Distance units", "Units for distances the tools show. Game setting follows the game: kilometres for metric, nautical miles for imperial.");
        MapToolMenuScale = Bind(SettingSections.MapToolsGeneral, "MenuScale", 1f, "Menu scale", "Size of the full map's Tools menu, its colour picker and the drawing author label, text and layout together. 1 matches the game's HUD text, and 0.75 is the menu's earlier, smaller size.", new AcceptableValueRange<float>(MenuPlan.MinScale, MenuPlan.MaxScale));

        MapToolBearingRangeShown = BindToolShown("ShowBearingRange", "Bearing/range");
        MapToolCircleShown = BindToolShown("ShowCircle", "Circle");
        MapToolTextShown = BindToolShown("ShowText", "Text");
        MapToolPenShown = BindToolShown("ShowPen", "Pen");
        MapToolWaypointShown = BindToolShown("ShowWaypoint", "Waypoint");
        MapToolEraserShown = BindToolShown("ShowEraser", "Eraser");
        MapToolRecolorShown = BindToolShown("ShowRecolor", "Recolour");
        MapToolTrackShown = BindToolShown("ShowTrack", "Track");
        MapToolRunwayShown = BindToolShown("ShowRunway", "Runway");
        MapToolRacetrackShown = BindToolShown("ShowRacetrack", "Racetrack");

        MapSharingEnabled = Bind(SettingSections.MapToolsSharing, "Enabled", false, "Share drawings", "Managed by Channels in the full map's Tools menu. Off stops sending and receiving drawings.", display: new ConfigurationManagerAttributes { Browsable = false });
        MapBroadcastChannels = Bind(SettingSections.MapToolsSharing, "BroadcastChannels", string.Empty, "Broadcast channels", "Managed by Channels in the full map's Tools menu. Channels where you send, receive and collaborate, up to 10. Empty keeps your drawings local. Channel keys choose the channel for new drawings, defaulting to Shift+1 to Shift+9 and Shift+0. Change them in the game's controls menu, under Map Overhaul.", display: new ConfigurationManagerAttributes { Browsable = false });
        MapBlockedPlayers = Bind(SettingSections.MapToolsSharing, "BlockedPlayers", string.Empty, "Blocked players", "Managed by Block and Unblock under Players in the full map's Tools menu. Comma-separated Steam IDs of players whose shared drawings, tracks, runway picks and emergencies you don't see. They aren't told.", display: new ConfigurationManagerAttributes { Browsable = false });
        MapReceiveChannels = Bind(SettingSections.MapToolsSharing, "ReceiveChannels", string.Empty, "Receive-only channels", "Managed by Channels in the full map's Tools menu. Extra channels whose drawings you only view, up to 10. Broadcast channels are already received and allow collaboration. Names use ASCII letters, digits, spaces, dots, underscores or hyphens, up to 32 characters.", display: new ConfigurationManagerAttributes { Browsable = false });

        MapToolColor = Bind(SettingSections.MapToolsDrawing, "Color", (Color)new Color32(51, 255, 51, 255), "Drawing colour", "Colour of new lines, arrows, and text. The menu's swatches set it; any colour works here.", advanced: true);
        MapToolCustomColors = Bind(SettingSections.MapToolsDrawing, "CustomColors", string.Empty, "Custom colours", "Managed by the + swatch in the full map's Tools menu. Up to six comma-separated #RRGGBB colours for the menu's second row of swatches. Entries that aren't #RRGGBB are ignored.", display: new ConfigurationManagerAttributes { Browsable = false });
        MapToolColorFollowsChannel = Bind(SettingSections.MapToolsDrawing, "ColorFollowsChannel", true, "Colour per channel", "Each broadcast channel keeps its own drawing colour. Picking a colour while drawing to a channel sets that channel's colour, and switching channel switches to its colour. Choose a colour when adding a channel in Tools > Channels. Off, one colour serves every channel.");
        MapToolChannelColors = Bind(SettingSections.MapToolsDrawing, "ChannelColors", string.Empty, "Channel colours", "Managed by the colours in the full map's Tools menu. Comma-separated channel=#RRGGBB entries, the colour each broadcast channel draws in.", display: new ConfigurationManagerAttributes { Browsable = false });
        OtherChannelsOpacity = Bind(SettingSections.MapToolsDrawing, "OtherChannelsOpacity", 0.5f, "Other channels opacity", "Opacity of drawings on a channel other than the one you're drawing to, yours and teammates', as a share of their own. 1 shows them like the rest.", new AcceptableValueRange<float>(0f, 1f));
        OtherChannelsBrightness = Bind(SettingSections.MapToolsDrawing, "OtherChannelsBrightness", 0.6f, "Other channels brightness", "Brightness of drawings on a channel other than the one you're drawing to, as a share of their own colour. 1 keeps their colour.", new AcceptableValueRange<float>(0f, 1f));
        MapToolLineWidth = Bind(SettingSections.MapToolsDrawing, "LineWidth", 1.5f, "Line width", "Width of drawn lines, in map icon units. Arrowheads grow with it.", new AcceptableValueRange<float>(0.5f, 8f), advanced: true);
        MapToolStraightPen = Bind(SettingSections.MapToolsDrawing, "StraightPen", true, "Straight pen lines", "Hold either Shift key to draw straight segments with Pen.");
        MapToolCircleRanges = Bind(SettingSections.MapToolsDrawing, "CircleRanges", true, "Circle range assist", "Snap to the outer edge of a unit's range ring. Double-tap the Circle key for a threat circle.");
        MapToolTextSize = Bind(SettingSections.MapToolsDrawing, "TextSize", 10f, "Text size", "Size of text the tools draw on the map.", new AcceptableValueRange<float>(4f, 64f), advanced: true);
        MapToolNoteSize = Bind(SettingSections.MapToolsDrawing, "NoteSize", NoteSize.M, "Note size", "Size of new Text notes: S, M, L or XL. M is Text size, S is 0.8 times it, L 1.4 times and XL twice. The Text tool's buttons set it, and teammates see each note at the size it was placed.");

        MapToolTeammateRoutes = Bind(SettingSections.MapToolsWaypoints, "TeammateRoutes", true, "Fly teammates' routes", "When you have no route of your own, fly a teammate's route from a channel you broadcast or receive: its waypoints get the same labels in the 3D view as yours. Off keeps their routes to the map.");
        MapToolWaypointReachKm = Bind(SettingSections.MapToolsWaypoints, "WaypointReachKm", 2.5f, "Reached within (km)", "A waypoint counts as reached once you fly within this distance of it, and the route moves on to the next. NOAutopilot's default.", new AcceptableValueRange<float>(0.1f, 20f), advanced: true);
        MapToolWaypointPassedKm = Bind(SettingSections.MapToolsWaypoints, "WaypointPassedKm", 10f, "Passed within (km)", "A waypoint behind you also counts as reached while it's within this distance, so a wide miss still moves the route on. NOAutopilot's default. 0 turns it off.", new AcceptableValueRange<float>(0f, 50f), advanced: true);

        MapToolTracksInHud = Bind(SettingSections.MapToolsTracks, "ShowInHud", true, "Tracks in HUD", "Show each track's data block in the 3D view too, under the aircraft. Off keeps tracks to the maps.");
        MapToolAtcMode = Bind(SettingSections.MapToolsTracks, "AtcMode", false, "ATC mode", "Work as air traffic control on the maps, in the cockpit or out of it: each friendly airbase gets its own colour, the Runway tool sets each one's runway in use, and aircraft near your airbases are tracked. The ATC switch in the full map's Tools menu sets it too.");
        MapToolGlideScale = Bind(SettingSections.MapToolsTracks, "GlideScale", true, "Glide path scale", "On your full map, show the target height above the runway and how far off it you are while you fly a selected circuit. In ATC mode, show a high or low reading beside each tracked pilot's block on the circuit and final.");
        MapToolMaxTracks = Bind(SettingSections.MapToolsTracks, "MaxTracks", 32, "Most tracks", "Most aircraft you track at once. Click a tracked aircraft to drop its track and make room. Teammates' tracks don't count.", new AcceptableValueRange<int>(1, 64), advanced: true);

        MapChannelKeysInFlight = Bind(SettingSections.MapToolsKeysAndLimits, "ChannelKeysInFlight", false, "Channel keys in flight",
            "Let the channel keys pick the channel for new drawings with the full map closed too. Set the keys in the game's controls menu, under Map Overhaul. Left Shift is also the game's default Increase Throttle key, so with a keyboard throttle each Shift press nudges the throttle up while held. Tool, undo and redo keys stay on the full map.");

        MapToolMaxShapes = Bind(SettingSections.MapToolsKeysAndLimits, "MaxShapes", 100, "Most drawings", "Most drawings kept at once. Tools can't add more until something is erased or undone.", new AcceptableValueRange<int>(10, 100), advanced: true);
        MapToolMaxPenPoints = Bind(SettingSections.MapToolsKeysAndLimits, "MaxPenPoints", 2500, "Most pen points", "Most freehand points kept across all pen strokes, so the map stays fast.", new AcceptableValueRange<int>(500, 2500), advanced: true);

        PerfTest = Bind(SettingSections.Diagnostics, "PerfTest", false, "Perf test", "In a mission, in an aircraft: measures the frame rate with the mod off, on, and on with a typical and a heavy set of drawings, on the minimap and the full map, then puts everything back. About 85 seconds; press again to cancel. Results go to the screen and BepInEx/LogOutput.log.", display: PerfTestButton);
        PerfTestSharing = Bind(SettingSections.Diagnostics, "PerfTestSharing", Diagnostics.PerfTestSharing.LocalOnly, "Perf test sharing", "Where the perf test's drawings go. LocalOnly keeps them on this map. Send also sends them over sharing, Receive draws none and shows a teammate's, Bidirectional does both: start the test on both PCs within the same half minute, in a Steam multiplayer mission on the same team, and their slices line up. The test uses its own perf-test channel and needs no channel set up; your drawings and your teammates' are kept and sent as before.", advanced: true);
        PerfTestCycles = Bind(SettingSections.Diagnostics, "PerfTestCycles", 4, "Perf test cycles", "How many times the perf test measures each condition. 4 takes about 85 seconds; more measures sustained performance, and the log gets a line per cycle to show any drift.", new AcceptableValueList<int>(4, 8, 16, 32, 64, 128), advanced: true);
        LogPerformance = Bind(SettingSections.Diagnostics, "LogPerformance", false, "Log performance", "Every 5 seconds, log the game's frame rate and the mod's own time per frame and per map refresh to BepInEx/LogOutput.log. Flip Enabled while it's on to compare with and without the mod.", advanced: true);
        LogNetwork = Bind(SettingSections.Diagnostics, "LogNetwork", false, "Log network", "Log drawing-sharing connections, handshakes, channel changes, packet counts and rejection reasons to BepInEx/LogOutput.log. No Steam IDs, IPs, note text or coordinates. Enable when troubleshooting sharing.");
        RingsOnCpu = Bind(SettingSections.Diagnostics, "RingsOnCpu", false, "Draw 3D rings on the CPU", "Build the circles' rings in the 3D view on the CPU, as the mod does when its shader file is missing, instead of drawing them with the shader. For comparing the two, or if the rings look wrong on your graphics card.", advanced: true);

        // 0.6.0 beta 4 and later betas switched both logs on once to find a multiplayer slowdown, and saved this marker.
        // Those players get both switched back off once, and turning either on afterwards sticks.
        var logsOnFor = Bind(SettingSections.Diagnostics, "LogsTurnedOnFor", string.Empty, "Logs turned on for", "The beta that switched Log performance and Log network on, until 0.6.0 switches them back off once.", display: new ConfigurationManagerAttributes { Browsable = false });
        if (logsOnFor.Value.Length > 0)
        {
            LogPerformance.Value = false;
            LogNetwork.Value = false;
            logsOnFor.Value = string.Empty;
        }

        var lookFor = Bind(SettingSections.Diagnostics, "LookUpdatedFor", string.Empty, "Look updated for", "The release that last moved the map's look to its new defaults once (LookUpgrade).", display: new ConfigurationManagerAttributes { Browsable = false });
        if (lookFor.Value != LookUpgrade.Release)
        {
            foreach (var (_, section, key, _, _) in LookUpgrade.Changes)
            {
                var definition = new ConfigDefinition(section, key);
                if (_config.ContainsKey(definition) &&
                    LookUpgrade.Upgrade(lookFor.Value, section, key, _config[definition].GetSerializedValue()) is { } upgraded)
                {
                    _config[definition].SetSerializedValue(upgraded);
                }
            }

            lookFor.Value = LookUpgrade.Release;
        }
    }

    public ConfigEntry<float> OtherChannelsOpacity { get; }
    public ConfigEntry<float> OtherChannelsBrightness { get; }

    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> LogPerformance { get; }
    public ConfigEntry<bool> LogNetwork { get; }
    public ConfigEntry<bool> RingsOnCpu { get; }

    /// <summary>Drawn as a button in F1, which starts or cancels the test; set true any other way, it does the same and resets.</summary>
    public ConfigEntry<bool> PerfTest { get; }
    public ConfigEntry<Diagnostics.PerfTestSharing> PerfTestSharing { get; }
    public ConfigEntry<int> PerfTestCycles { get; }

    /// <summary>The F1 button's look. <see cref="Diagnostics.PerfTest"/> sets its drawer.</summary>
    public ConfigurationManagerAttributes PerfTestButton { get; } = new() { HideDefaultButton = true };

    public ConfigEntry<Color> BaseMapColor { get; }
    public ConfigEntry<bool> Greyscale { get; }
    public ConfigEntry<Color> GridColor { get; }

    public ConfigEntry<bool> SupplyMapGlyphs { get; }
    public ConfigEntry<bool> MarkAmmoSources { get; }
    public ConfigEntry<bool> MarkFuelSources { get; }
    public ConfigEntry<float> SupplyRangeKm { get; }
    public ConfigEntry<int> SupplySourcesPerKind { get; }
    public ConfigEntry<int> SupplyHudIconSize { get; }

    public ConfigEntry<bool> MapRunways { get; }
    public ConfigEntry<Color> RunwayColor { get; }
    public ConfigEntry<Color> RunwayLabelColor { get; }
    public ConfigEntry<bool> RunwayBothEnds { get; }
    public ConfigEntry<bool> RunwayPaintedNumbers { get; }
    public ConfigEntry<bool> RunwayNumbersOnRunway { get; }
    public ConfigEntry<float> RunwayNumbersOnRunwayFrom { get; }
    public ConfigEntry<bool> RunwayNumbersTurn { get; }
    public ConfigEntry<float> RunwayLabelSize { get; }
    public ConfigEntry<float> MinimapRunwayLabelSize { get; }
    public ConfigEntry<float> RunwayMinWidth { get; }
    public ConfigEntry<float> RunwayNumbersMinGridSquare { get; }
    public ConfigEntry<Color> OutlineColor { get; }
    public ConfigEntry<float> OutlineWidth { get; }
    public ConfigEntry<float> TextOutlineWidth { get; }

    public ConfigEntry<bool> ShowBoundaries { get; }
    public ConfigEntry<float> BoundaryFillOpacity { get; }
    public ConfigEntry<float> BoundaryEdgeOpacity { get; }

    public ConfigEntry<bool> ShowAirbaseNames { get; }
    public ConfigEntry<Color> AirbaseNameColor { get; }
    public ConfigEntry<float> AirbaseNameSize { get; }

    public ConfigEntry<bool> CentreLine { get; }
    public ConfigEntry<Color> CentreLineColor { get; }
    public ConfigEntry<float> CentreLineWidth { get; }
    public ConfigEntry<float> CentreLineDash { get; }
    public ConfigEntry<float> CentreLineGap { get; }
    public ConfigEntry<float> ApproachRangeKm { get; }
    public ConfigEntry<float> ApproachLineLengthKm { get; }
    public ConfigEntry<Color> ApproachLineColor { get; }
    public ConfigEntry<float> ApproachLineWidth { get; }
    public ConfigEntry<float> ApproachBorderWidth { get; }
    public ConfigEntry<bool> ApproachLine { get; }
    public ConfigEntry<bool> ApproachDistanceMarks { get; }
    public ConfigEntry<bool> ApproachPattern { get; }
    public ConfigEntry<float> ApproachPatternOffsetNm { get; }
    public ConfigEntry<float> ApproachPatternUpwindNm { get; }
    public ConfigEntry<bool> ApproachJoinGuidance { get; }
    public ConfigEntry<bool> ApproachCarriers { get; }

    public ConfigEntry<bool> HudCallout { get; }
    public ConfigEntry<bool> HudPatternSlope { get; }
    public ConfigEntry<float> HudPatternGearUpRangeNm { get; }
    public ConfigEntry<bool> HudGearDownOnly { get; }
    public ConfigEntry<bool> HudAirbaseName { get; }
    public ConfigEntry<Color> HudColor { get; }

    public ConfigEntry<bool> FormationInfo { get; }
    public ConfigEntry<float> FormationRangeNm { get; }
    public ConfigEntry<bool> TargetEta { get; }
    public ConfigEntry<bool> WeaponEta { get; }
    public ConfigEntry<EstimatePrecision> EstimatePrecision { get; }

    public ConfigEntry<bool> ShowMapTools { get; }
    public ConfigEntry<bool> MapSharingEnabled { get; }
    public ConfigEntry<string> MapBroadcastChannels { get; }
    public ConfigEntry<string> MapReceiveChannels { get; }

    /// <summary>The blocked players' Steam IDs, comma-separated (<see cref="Sharing.PlayerBlocks"/>). Hidden from F1, like the sharing lists.</summary>
    public ConfigEntry<string> MapBlockedPlayers { get; }
    public ConfigEntry<bool> MapToolShowOnMinimap { get; }
    public ConfigEntry<bool> MapToolShowDrawTo { get; }

    /// <summary>
    /// True while the perf test runs: the map tools and their drawings show on both maps as if ShowTools and
    /// ShowOnMinimap were on, without writing either, so a crash mid-test can't save them on.
    /// </summary>
    public bool PerfTestShowsDrawings { get; set; }
    public ConfigEntry<bool> MapToolCirclesIn3D { get; }
    public ConfigEntry<Color> MapToolColor { get; }

    /// <summary>The menu's custom swatches as <c>#RRGGBB</c>, comma-separated (<see cref="MapTools.CustomColors"/>). Hidden from F1, like the sharing lists.</summary>
    public ConfigEntry<string> MapToolCustomColors { get; }
    public ConfigEntry<bool> MapToolColorFollowsChannel { get; }

    /// <summary>Each broadcast channel's drawing colour as <c>channel=#RRGGBB</c>, comma-separated (<see cref="MapTools.ChannelColors"/>). Hidden from F1, like the sharing lists.</summary>
    public ConfigEntry<string> MapToolChannelColors { get; }
    public ConfigEntry<float> MapToolLineWidth { get; }
    public ConfigEntry<bool> MapToolStraightPen { get; }
    public ConfigEntry<bool> MapToolCircleRanges { get; }
    public ConfigEntry<float> MapToolTextSize { get; }

    public ConfigEntry<NoteSize> MapToolNoteSize { get; }
    public ConfigEntry<UnitsSetting> MapToolUnits { get; }
    public ConfigEntry<float> MapToolMenuScale { get; }
    public ConfigEntry<int> MapToolMaxShapes { get; }
    public ConfigEntry<int> MapToolMaxPenPoints { get; }
    public ConfigEntry<bool> MapChannelKeysInFlight { get; }

    public ConfigEntry<bool> MapToolBearingRangeShown { get; }
    public ConfigEntry<bool> MapToolCircleShown { get; }
    public ConfigEntry<bool> MapToolTextShown { get; }
    public ConfigEntry<bool> MapToolPenShown { get; }
    public ConfigEntry<bool> MapToolWaypointShown { get; }
    public ConfigEntry<bool> MapToolEraserShown { get; }
    public ConfigEntry<bool> MapToolRecolorShown { get; }
    public ConfigEntry<bool> MapToolTrackShown { get; }
    public ConfigEntry<bool> MapToolRunwayShown { get; }
    public ConfigEntry<bool> MapToolRacetrackShown { get; }

    public ConfigEntry<bool> MapToolTeammateRoutes { get; }
    public ConfigEntry<float> MapToolWaypointReachKm { get; }
    public ConfigEntry<float> MapToolWaypointPassedKm { get; }

    public ConfigEntry<bool> MapToolTracksInHud { get; }
    public ConfigEntry<bool> MapToolAtcMode { get; }
    public ConfigEntry<bool> MapToolGlideScale { get; }
    public ConfigEntry<int> MapToolMaxTracks { get; }

    private static void DrawEstimatePrecision(ConfigEntryBase entry)
    {
        var precision = (ConfigEntry<EstimatePrecision>)entry;
        var current = (int)precision.Value;
        var selected = Mathf.RoundToInt(GUILayout.HorizontalSlider(current, 0, (int)Hud.EstimatePrecision.Rough, GUILayout.ExpandWidth(true)));
        if (selected != current)
        {
            precision.Value = (EstimatePrecision)selected;
        }

        GUILayout.Label(precision.Value switch
        {
            Hud.EstimatePrecision.Perfect => "Perfect",
            Hud.EstimatePrecision.Rough => "Rough",
            _ => "±1 s",
        }, GUILayout.Width(75f));
    }

    private void DrawFormationRange(ConfigEntryBase entry)
    {
        var range = (ConfigEntry<float>)entry;
        var unit = NavFormat.Resolve(MapToolUnits.Value, PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric);
        var current = FormationRange.SliderStepAt(range.Value);
        var selected = Mathf.RoundToInt(GUILayout.HorizontalSlider(current, 0, FormationRange.LastSliderStep, GUILayout.ExpandWidth(true)));
        if (selected != current)
        {
            range.Value = FormationRange.NauticalMilesAtStep(selected);
        }

        GUILayout.Label(FormationRange.FormatLimit(range.Value, unit), GUILayout.Width(75f));
    }

    /// <summary>
    /// Binds one setting with its F1 name, position, and advanced flag. <paramref name="display"/> carries any other F1
    /// attributes; this fills in the rest.
    /// </summary>
    private ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, string name, string description, AcceptableValueBase? values = null, bool advanced = false, ConfigurationManagerAttributes? display = null)
    {
        display ??= new ConfigurationManagerAttributes();
        display.DispName = name;
        display.Order = _order--;
        display.IsAdvanced = advanced;
        return _config.Bind(section, key, defaultValue, new ConfigDescription(description, values, display));
    }

    /// <summary>Whether one map tool has a cell in the Tools menu; see <see cref="MenuPlan.ShownTools"/>.</summary>
    private ConfigEntry<bool> BindToolShown(string key, string tool) =>
        Bind(SettingSections.MapToolsInMenu, key, true, tool,
            $"Show the {tool} tool in the full map's Tools menu. Off takes it out of the menu and its key does nothing; what you already drew with it stays on the map and is still shared. With every tool off, the menu keeps Bearing/range.");
}
