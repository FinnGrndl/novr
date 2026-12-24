using System;
using System.Collections.Generic;
using NoMapOverhaul.MapTools;

namespace NoMapOverhaul;

/// <summary>
/// Carries saved values over from the 0.4.0 settings layout, where every setting sat in a flat section, and drops the
/// values of settings that are gone. BepInEx keeps a saved value only under its exact section and key, and writes back
/// every saved value no setting claims, so without this a moved setting would reset to its default, and its old entry,
/// like a removed setting's, would linger in the file. On the first start after the rename from Baanish UI Improvements
/// it copies that plugin's settings file in first. Delete this once players have had a release or two to pick up the move.
/// </summary>
internal static class SettingsMigration
{
    /// <summary>Every setting that moved. Keys didn't change, only sections.</summary>
    internal static readonly (string OldSection, string Key, string NewSection)[] Moves =
    {
        ("General", "LogPerformance", SettingSections.Diagnostics),
        ("General", "PerfTest", SettingSections.Diagnostics),
        ("Map", "ShowRunways", SettingSections.MapRunways),
        ("Map", "RunwayColor", SettingSections.MapRunways),
        ("Map", "RunwayLabelColor", SettingSections.MapRunways),
        ("Map", "NumberBothEnds", SettingSections.MapRunways),
        ("Map", "RunwayLabelSize", SettingSections.MapRunways),
        ("Map", "RunwayMinWidth", SettingSections.MapRunways),
        ("Map", "OutlineColor", SettingSections.MapOutline),
        ("Map", "OutlineWidth", SettingSections.MapOutline),
        ("Approach", "TriggerRangeKm", SettingSections.MapApproachLine),
        ("Approach", "LineLengthKm", SettingSections.MapApproachLine),
        ("Approach", "LineColor", SettingSections.MapApproachLine),
        ("Approach", "LineWidth", SettingSections.MapApproachLine),
        ("Airbase Names", "ShowNames", SettingSections.MapAirbaseNames),
        ("Airbase Names", "Color", SettingSections.MapAirbaseNames),
        ("Airbase Names", "Size", SettingSections.MapAirbaseNames),
        ("Airbase Boundary", "ShowBoundary", SettingSections.MapAirbaseBoundary),
        ("Airbase Boundary", "FillOpacity", SettingSections.MapAirbaseBoundary),
        ("Airbase Boundary", "EdgeOpacity", SettingSections.MapAirbaseBoundary),
        ("HUD", "ShowRunwayCallout", SettingSections.HudRunwayCallout),
        ("HUD", "OnlyWithGearDown", SettingSections.HudRunwayCallout),
        ("HUD", "IncludeAirbaseName", SettingSections.HudRunwayCallout),
        ("HUD", "CalloutColor", SettingSections.HudRunwayCallout),
        ("Map Tools", "ShowTools", SettingSections.MapToolsGeneral),
        ("Map Tools", "ShowOnMinimap", SettingSections.MapToolsGeneral),
        ("Map Tools", "ShowCirclesIn3D", SettingSections.MapToolsGeneral),
        ("Map Tools", "DistanceUnits", SettingSections.MapToolsGeneral),
        ("Map Tools", "Color", SettingSections.MapToolsDrawing),
        ("Map Tools", "LineWidth", SettingSections.MapToolsDrawing),
        ("Map Tools", "TextSize", SettingSections.MapToolsDrawing),
        ("Map Tools", "WaypointReachKm", SettingSections.MapToolsWaypoints),
        ("Map Tools", "WaypointPassedKm", SettingSections.MapToolsWaypoints),
        ("Map Tools", "UndoKey", SettingSections.MapToolsKeysAndLimits),
        ("Map Tools", "RedoKey", SettingSections.MapToolsKeysAndLimits),
        ("Map Tools", "MaxShapes", SettingSections.MapToolsKeysAndLimits),
        ("Map Tools", "MaxPenPoints", SettingSections.MapToolsKeysAndLimits),
    };

    /// <summary>
    /// Settings that are gone, in every section they were saved under. Airbase names are your own side's only since
    /// 0.5.0: enemy and neutral ones showed where bases are that the game doesn't mark. The missile arrows moved to
    /// their own mod, NO Missile Indicators. The pre-launch missile estimate had its own switch while it was tested and is
    /// part of Show weapon ETA since 0.7.2.
    /// </summary>
    internal static readonly (string Section, string Key)[] Removed =
    {
        ("Airbase Names", "ShowEnemyAndNeutral"),
        (SettingSections.MapAirbaseNames, "ShowEnemyAndNeutral"),
        ("Missile Arrows", "ShowArrows"),
        ("Missile Arrows", "Color"),
        ("HUD / Missile Arrows", "ShowArrows"),
        ("HUD / Missile Arrows", "Color"),
        (SettingSections.Diagnostics, "ShowChannelBroadcasters"),
        (SettingSections.HudFormationInfo, "MissileEtaBeta"),
    };

    /// <summary>
    /// Copies every value saved in the old plugin's settings file (<paramref name="oldFileLines"/>) into
    /// <paramref name="saved"/>, but only while <paramref name="saved"/> is empty, as it is on the first start after the
    /// rename. <see cref="MoveSavedValues"/> then moves and drops them as it would in the old file, so the missile
    /// arrows' values stay behind. Returns how many values were copied.
    /// </summary>
    internal static int CarryOver<TKey>(IDictionary<TKey, string> saved, IEnumerable<string> oldFileLines, Func<string, string, TKey> keyOf)
    {
        if (saved.Count > 0)
        {
            return 0;
        }

        foreach (var (section, key, value) in ReadSavedValues(oldFileLines))
        {
            saved[keyOf(section, key)] = value;
        }

        return saved.Count;
    }

    /// <summary>
    /// A settings file's saved values as BepInEx reads them: each <c>key = value</c> line under the last
    /// <c>[Section]</c>, split at the first '=' and trimmed. Comments and other lines are skipped.
    /// </summary>
    internal static IEnumerable<(string Section, string Key, string Value)> ReadSavedValues(IEnumerable<string> lines)
    {
        var section = "";
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
            {
                section = line.Substring(1, line.Length - 2);
                continue;
            }

            var parts = line.Split(new[] { '=' }, 2);
            if (parts.Length == 2)
            {
                yield return (section, parts[0].Trim(), parts[1].Trim());
            }
        }
    }

    /// <summary>
    /// Moves each saved value in <paramref name="saved"/> (section and key to the value as written in the file) from its
    /// old place to its new one. A value already saved in the new place wins. Either way the old entry goes, so the file
    /// holds each setting once. A removed setting's value goes too. Returns how many values moved.
    /// </summary>
    internal static int MoveSavedValues<TKey>(IDictionary<TKey, string> saved, Func<string, string, TKey> keyOf)
    {
        var moved = 0;
        foreach (var (oldSection, key, newSection) in Moves)
        {
            var from = keyOf(oldSection, key);
            if (!saved.TryGetValue(from, out var value))
            {
                continue;
            }

            saved.Remove(from);
            var to = keyOf(newSection, key);
            if (!saved.ContainsKey(to))
            {
                saved[to] = value;
                moved++;
            }
        }

        foreach (var (section, key) in Removed)
        {
            saved.Remove(keyOf(section, key));
        }

        return moved;
    }

    /// <summary>
    /// The saved keys the player had changed from their defaults, while keys were settings under Map Tools / Keys and Limits.
    /// The game's controls hold them now, where <see cref="MapKeyBindings"/> puts these. A cleared key is "None".
    /// </summary>
    internal static List<(MapKey Key, string Value)> ChangedKeys<TKey>(IDictionary<TKey, string> saved, Func<string, string, TKey> keyOf)
    {
        var changed = new List<(MapKey, string)>();
        foreach (var key in MapKey.All)
        {
            if (key.OldSetting != null && saved.TryGetValue(keyOf(SettingSections.MapToolsKeysAndLimits, key.OldSetting), out var value) &&
                value != key.OldDefault)
            {
                changed.Add((key, value));
            }
        }

        return changed;
    }

    /// <summary>Drops every saved key, once the game's controls hold them. Returns how many there were.</summary>
    internal static int DropKeys<TKey>(IDictionary<TKey, string> saved, Func<string, string, TKey> keyOf)
    {
        var dropped = 0;
        foreach (var key in MapKey.All)
        {
            if (key.OldSetting != null && saved.Remove(keyOf(SettingSections.MapToolsKeysAndLimits, key.OldSetting)))
            {
                dropped++;
            }
        }

        return dropped;
    }
}
