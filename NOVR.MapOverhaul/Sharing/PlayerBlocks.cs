using System.Collections.Generic;
using System.Globalization;

namespace NoMapOverhaul.Sharing;

/// <summary>
/// The players blocked from this side's map, kept in the hidden BlockedPlayers setting as comma-separated Steam IDs.
/// A player is known by Steam ID, never by name, so a rename keeps a block and a namesake isn't caught by it. Free of
/// Unity so the parsing is unit-tested.
/// </summary>
internal static class PlayerBlocks
{
    /// <summary>The IDs in a saved list. An entry that isn't a non-zero decimal ID is skipped.</summary>
    public static HashSet<ulong> Parse(string text) => new(Entries(text));

    /// <summary>The saved list with <paramref name="id"/> added, or taken out when it's already there.</summary>
    public static string Toggle(string text, ulong id)
    {
        var ids = Entries(text);
        if (!ids.Remove(id))
        {
            ids.Add(id);
        }

        var entries = new string[ids.Count];
        for (var i = 0; i < entries.Length; i++)
        {
            entries[i] = ids[i].ToString(CultureInfo.InvariantCulture);
        }

        return string.Join(",", entries);
    }

    private static List<ulong> Entries(string text)
    {
        var ids = new List<ulong>();
        foreach (var entry in text.Split(','))
        {
            if (ulong.TryParse(entry.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id != 0 && !ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }
}
