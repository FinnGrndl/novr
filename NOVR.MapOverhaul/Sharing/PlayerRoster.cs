using System;
using System.Collections.Generic;
using NoMapOverhaul.MapTools;

namespace NoMapOverhaul.Sharing;

/// <summary>One player on the Tools menu's PLAYERS roster: who, what they do on this side's channels, and whether they're blocked.</summary>
internal readonly struct RosterRow
{
    public RosterRow(ulong id, string name, string detail, bool blocked)
    {
        Id = id;
        Name = name;
        Detail = detail;
        Blocked = blocked;
    }

    /// <summary>The player's Steam ID, which a block is kept by.</summary>
    public ulong Id { get; }

    public string Name { get; }

    /// <summary>The line under the name: the channels they broadcast or only receive among this side's, or that they're blocked.</summary>
    public string Detail { get; }

    public bool Blocked { get; }
}

/// <summary>
/// The Tools menu's PLAYERS roster: every teammate whose sharing session is paired, so one still pairing doesn't show.
/// It reads what sharing already knows, the channel lists each advertised in the handshake, so nothing new goes over the
/// wire. A blocked player stays on it, with Unblock, for as long as they stay paired.
/// </summary>
internal static class PlayerRoster
{
    public const int PageSize = 6;
    public const string BlockedDetail = "blocked, hidden from you";

    /// <summary>
    /// The rows in the order the menu shows them: those broadcasting on <paramref name="drawingChannel"/> first, then the
    /// rest, each part by name, and blocked players last, so the list holds still as teammates come and go.
    /// </summary>
    /// <param name="broadcast">This side's Broadcast channels.</param>
    /// <param name="receive">This side's Receive only channels.</param>
    /// <param name="nameOf">A teammate's name on the game's roster, or null when the roster doesn't have one.</param>
    public static List<RosterRow> Rows(string drawingChannel, IReadOnlyList<string> broadcast, IReadOnlyList<string> receive,
        IEnumerable<(ulong Id, bool Live, IReadOnlyList<string> Broadcast, IReadOnlyList<string> Receive)> peers,
        Func<ulong, string?> nameOf, Func<ulong, bool> blocked)
    {
        var rows = new List<(RosterRow Row, bool OnChannel)>();
        foreach (var peer in peers)
        {
            if (!peer.Live)
            {
                continue;
            }

            var name = nameOf(peer.Id) is { Length: > 0 } known ? known : DrawingAuthor.UnknownName;
            var isBlocked = blocked(peer.Id);
            var detail = isBlocked ? BlockedDetail : Detail(broadcast, receive, peer.Broadcast, peer.Receive);
            rows.Add((new RosterRow(peer.Id, name, detail, isBlocked),
                !isBlocked && drawingChannel.Length > 0 && Contains(peer.Broadcast, drawingChannel)));
        }

        rows.Sort((a, b) =>
        {
            var order = a.Row.Blocked.CompareTo(b.Row.Blocked);
            if (order == 0) order = b.OnChannel.CompareTo(a.OnChannel);
            if (order == 0) order = StringComparer.OrdinalIgnoreCase.Compare(a.Row.Name, b.Row.Name);
            return order != 0 ? order : a.Row.Id.CompareTo(b.Row.Id);
        });
        var sorted = new List<RosterRow>(rows.Count);
        foreach (var (row, _) in rows)
        {
            sorted.Add(row);
        }

        return sorted;
    }

    /// <summary>How many pages <paramref name="count"/> rows take, one for none.</summary>
    public static int Pages(int count) => Math.Max(1, (count + PageSize - 1) / PageSize);

    /// <summary>
    /// What a teammate does on this side's channels: the ones they broadcast that this side broadcasts or receives,
    /// otherwise the ones they only receive that this side broadcasts.
    /// </summary>
    private static string Detail(IReadOnlyList<string> broadcast, IReadOnlyList<string> receive, IReadOnlyList<string> theirBroadcast,
        IReadOnlyList<string> theirReceive)
    {
        var sends = new List<string>();
        foreach (var channel in theirBroadcast)
        {
            if (Contains(broadcast, channel) || Contains(receive, channel))
            {
                sends.Add(channel);
            }
        }

        if (sends.Count > 0)
        {
            return "broadcasts " + string.Join(", ", sends);
        }

        var takes = new List<string>();
        foreach (var channel in theirReceive)
        {
            if (Contains(broadcast, channel))
            {
                takes.Add(channel);
            }
        }

        return takes.Count > 0 ? "receive only: " + string.Join(", ", takes) : "on none of your channels";
    }

    private static bool Contains(IReadOnlyList<string> channels, string channel)
    {
        for (var i = 0; i < channels.Count; i++)
        {
            if (channels[i] == channel)
            {
                return true;
            }
        }

        return false;
    }
}
