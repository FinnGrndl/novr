using System;
using System.Collections.Generic;
using System.Linq;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// The colour saved for each broadcast channel, kept in the hidden ChannelColors setting as comma-separated
/// <c>channel=#RRGGBB</c>, the latest pick first. Only the drawing colour follows a channel: shapes and
/// received drawings keep the colour they were drawn in, so nothing new is sent. Free of Unity so it's unit-tested.
/// </summary>
internal static class ChannelColors
{
    /// <summary>Entries kept, room for two full broadcast lists, so a channel dropped and listed again keeps its colour.</summary>
    public const int Max = DrawingChannels.MaxChannels * 2;

    public static string Migrate(IReadOnlyList<string> names, string saved, ShapeColor fallback)
    {
        if (names.All(name => TryFind(saved, name, out _))) return saved;
        var result = saved;
        for (var i = names.Count - 1; i >= 0; i--)
        {
            result = With(result, names[i], TryFind(saved, names[i], out var color) ? color : fallback);
        }
        return result;
    }

    /// <summary>The colour saved for <paramref name="channel"/>, false for none, a malformed entry or the empty local channel.</summary>
    public static bool TryFind(string text, string channel, out ShapeColor color)
    {
        color = default;
        if (channel.Length == 0)
        {
            return false;
        }

        foreach (var entry in text.Split(','))
        {
            if (TryParseEntry(entry, out var name, out var entryColor) && name == channel)
            {
                color = entryColor;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The setting with <paramref name="channel"/> set to <paramref name="color"/>, opaque, moved to the front, dropping
    /// malformed entries and the oldest inactive channel past <see cref="Max"/>. The text unchanged for the empty local channel.
    /// </summary>
    public static string With(string text, string channel, ShapeColor color, IReadOnlyList<string>? active = null)
    {
        if (channel.Length == 0)
        {
            return text;
        }

        var entries = new List<string> { channel + "=" + CustomColors.ToHex(color) };
        foreach (var entry in text.Split(','))
        {
            if (TryParseEntry(entry, out var name, out var entryColor) && name != channel)
            {
                entries.Add(name + "=" + CustomColors.ToHex(entryColor));
                if (entries.Count > Max)
                {
                    var oldest = entries.FindLastIndex(item =>
                        active == null || !active.Contains(item.Substring(0, item.IndexOf('='))));
                    entries.RemoveAt(oldest < 0 ? Max : oldest);
                }
            }
        }

        return string.Join(",", entries);
    }

    private static bool TryParseEntry(string entry, out string name, out ShapeColor color)
    {
        color = default;
        var split = entry.IndexOf('=');
        name = split < 0 ? string.Empty : entry.Substring(0, split).Trim(' ');
        return split > 0 && DrawingChannels.IsCanonicalName(name) &&
               CustomColors.TryParseHex(entry.Substring(split + 1).Trim(' '), out color);
    }
}
