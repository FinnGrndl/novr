using System.Collections.Generic;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// One of the mod's keys, listed in the Map Overhaul section of the game's controls menu. Unity-free: <see cref="MapKeyBindings"/>
/// puts the list into the menu and reads the keys.
/// </summary>
internal sealed class MapKey
{
    public static readonly MapKey Tools = new(5641, "Open Tools Menu", 'H', oldSetting: "ToolsKey");
    public static readonly MapKey Undo = new(5642, "Undo Drawing", 'Z', oldSetting: "UndoKey");
    public static readonly MapKey Redo = new(5643, "Redo Drawing", 'Y', oldSetting: "RedoKey");
    public static readonly MapKey BearingRange = new(5644, "Bearing/Range Tool", '1', oldSetting: "BearingRangeKey");
    public static readonly MapKey Circle = new(5645, "Circle Tool", '2', oldSetting: "CircleKey");
    public static readonly MapKey Text = new(5646, "Text Tool", '3', oldSetting: "TextKey");
    public static readonly MapKey Pen = new(5647, "Pen Tool", '4', oldSetting: "PenKey");
    public static readonly MapKey Waypoint = new(5648, "Waypoint Tool", '5', oldSetting: "WaypointKey");
    public static readonly MapKey Eraser = new(5649, "Eraser Tool", '6', oldSetting: "EraserKey");
    public static readonly MapKey Recolor = new(5650, "Recolour Tool", '7', oldSetting: "RecolorKey");
    public static readonly MapKey Track = new(5651, "Track Tool", '8', oldSetting: "TrackKey");
    public static readonly MapKey Runway = new(5652, "Runway Tool", '9', oldSetting: "RunwayKey");

    /// <summary>The keys that pick a Broadcast channel, by slot: Shift+1 to Shift+9, then Shift+0.</summary>
    public static readonly IReadOnlyList<MapKey> Channels = new[]
    {
        Channel(1), Channel(2), Channel(3), Channel(4), Channel(5), Channel(6), Channel(7), Channel(8), Channel(9), Channel(10),
    };

    public static readonly MapKey WorldDrawings = new(5663, "Toggle 3D Drawings", 'J');

    /// <summary>Every key, in the order the menu lists them.</summary>
    public static readonly IReadOnlyList<MapKey> All = new List<MapKey>
    {
        Tools, BearingRange, Circle, Text, Pen, Waypoint, Eraser, Recolor, Track, Runway, Undo, Redo, WorldDrawings,
        Channels[0], Channels[1], Channels[2], Channels[3], Channels[4], Channels[5], Channels[6], Channels[7], Channels[8], Channels[9],
    };

    private MapKey(int id, string name, char defaultKey, bool shift = false, string? oldSetting = null)
    {
        Id = id;
        Name = name;
        DefaultKey = defaultKey;
        Shift = shift;
        OldSetting = oldSetting;
    }

    /// <summary>
    /// The control's id in the game's input library, Rewired. Saved in players' controls, so it never changes. The game's own
    /// ids count up from 0, and NoWingmen's is 9001. Rewired sizes arrays by the highest id, so a very large one runs out of
    /// memory. 5640 was the 3D drawings key in builds before this list.
    /// </summary>
    public int Id { get; }

    public string Name { get; }

    /// <summary>The key a new player starts with, a capital letter or a digit on the number row.</summary>
    public char DefaultKey { get; }

    /// <summary>The default key is pressed with Shift held.</summary>
    public bool Shift { get; }

    /// <summary>The setting that held this key up to 0.7.6, or null for a key that never had one.</summary>
    public string? OldSetting { get; }

    /// <summary>The default as the old setting wrote it.</summary>
    public string OldDefault => (char.IsDigit(DefaultKey) ? "Alpha" : string.Empty) + DefaultKey + (Shift ? " + LeftShift" : string.Empty);

    private static MapKey Channel(int slot) =>
        new(5652 + slot, "Draw to Channel " + slot, (char)('0' + slot % 10), shift: true, oldSetting: "ChannelKey" + slot);
}
