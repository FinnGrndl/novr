using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NoMapOverhaul.MapTools.Track;

/// <summary>
/// The alias list of the Client-Side Renamer mod (<c>aliases.json</c>), read for callsigns and fed with the ones the
/// Track tool learns. The file belongs to that mod, so this reads it tolerantly and writes only in the shape it
/// already has: schema version 1, a <c>players</c> array of rows with <c>enabled</c>, <c>steamId</c>,
/// <c>steamName</c> and <c>displayName</c>. A row's display name is how the Renamer shows that player, such as
/// "name | Viper 1-1". Unity-free.
/// </summary>
public sealed class RenamerAliases
{
    /// <summary>The only schema this writes into. A file in any other shape is still read where it can be, but never written.</summary>
    public const int SchemaVersion = 1;

    /// <summary>The lowest SteamID64 of an individual account, as the Renamer checks it.</summary>
    private const ulong IndividualSteamIdBase = 76561197960265728;

    private readonly JObject _document;
    private readonly JArray _players;

    private RenamerAliases(JObject document, JArray players, bool writable)
    {
        _document = document;
        _players = players;
        Writable = writable;
    }

    /// <summary>Whether new rows may go into this file: the Renamer would load it as it is (<see cref="IsValid"/>).</summary>
    public bool Writable { get; }

    /// <summary>The list in a file's text, or null when it isn't JSON or has no <c>players</c> array.</summary>
    public static RenamerAliases? Parse(string json)
    {
        try
        {
            if (JToken.Parse(json) is not JObject document || document["players"] is not JArray players)
            {
                return null;
            }

            return new RenamerAliases(document, players, IsValid(document, players));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether the Renamer would load this list. It refuses the whole file over one bad row and then won't save until
    /// the file loads again, so nothing is written into a file that fails, or that would fail after the write: schema
    /// 1; every row an object with a bool <c>enabled</c>, string <c>steamId</c> and <c>steamName</c>, and a non-blank
    /// <c>displayName</c>; a <c>steamId</c> either blank with a <c>steamName</c> unique among such rows, or an
    /// individual SteamID64 in canonical form, unique in the list.
    /// </summary>
    private static bool IsValid(JObject document, JArray players)
    {
        if (document["schemaVersion"] is not JValue { Type: JTokenType.Integer } version || version.Value<long>() != SchemaVersion)
        {
            return false;
        }

        var steamIds = new HashSet<string>(StringComparer.Ordinal);
        var steamNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in players)
        {
            if (row is not JObject entry || entry["enabled"]?.Type != JTokenType.Boolean ||
                entry["steamId"] is not JValue { Type: JTokenType.String } idValue ||
                entry["steamName"] is not JValue { Type: JTokenType.String } nameValue ||
                entry["displayName"] is not JValue { Type: JTokenType.String } display || string.IsNullOrWhiteSpace((string?)display))
            {
                return false;
            }

            var steamId = (string)idValue!;
            var steamName = (string)nameValue!;
            var unique = steamId.Length > 0
                ? IsSteamId64(steamId) && steamIds.Add(steamId)
                : steamName.Length > 0 && steamNames.Add(steamName);
            if (!unique)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSteamId64(string value) =>
        ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) &&
        parsed > IndividualSteamIdBase && parsed <= IndividualSteamIdBase + uint.MaxValue &&
        parsed.ToString(CultureInfo.InvariantCulture) == value;

    /// <summary>
    /// A player's display name from the list, enabled row or not: the row with their SteamID64, else a row with no
    /// SteamID and their Steam name, as the Renamer matches them.
    /// </summary>
    public bool TryFind(ulong steamId, string steamName, out string displayName)
    {
        var id = steamId.ToString(CultureInfo.InvariantCulture);
        string? byName = null;
        foreach (var row in _players)
        {
            if (row is not JObject entry || entry["displayName"] is not JValue { Type: JTokenType.String } display ||
                string.IsNullOrWhiteSpace((string?)display))
            {
                continue;
            }

            var rowId = entry["steamId"]?.Type == JTokenType.String ? (string?)entry["steamId"] : null;
            if (rowId == id)
            {
                displayName = (string)display!;
                return true;
            }

            if (string.IsNullOrEmpty(rowId) && byName == null && entry["steamName"]?.Type == JTokenType.String &&
                (string?)entry["steamName"] == steamName)
            {
                byName = (string)display!;
            }
        }

        displayName = byName ?? string.Empty;
        return byName != null;
    }

    /// <summary>
    /// The file's text with a disabled row added for a player, so the Renamer lists them without renaming anyone, or
    /// null when the file isn't <see cref="Writable"/>, the SteamID isn't an individual account's, or the list already
    /// has a row for them. The rest of the file is kept as it was.
    /// </summary>
    public string? WithPlayer(ulong steamId, string steamName, string displayName)
    {
        var id = steamId.ToString(CultureInfo.InvariantCulture);
        if (!Writable || !IsSteamId64(id) || string.IsNullOrWhiteSpace(displayName) || TryFind(steamId, steamName, out _))
        {
            return null;
        }

        _players.Add(new JObject
        {
            ["enabled"] = false,
            ["steamId"] = id,
            ["steamName"] = steamName,
            ["displayName"] = displayName,
        });
        return _document.ToString(Formatting.Indented) + Environment.NewLine;
    }
}
