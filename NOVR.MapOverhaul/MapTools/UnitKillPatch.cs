using System;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// Tells the map tools when a unit is destroyed. The server reports each kill once, in <c>Unit.ReportKilled</c>, as
/// <c>MessageManager.RpcKillMessage</c> to every client and to the host itself, the call the kill feed is drawn from.
/// It covers what the game counts as a kill: an aircraft shot down or crashed away from a friendly airbase, a ship, a
/// building, a vehicle whose critical part breaks. It never fires for a unit that only leaves the game: a sortie that
/// returns sets <c>Unit.UnitState.Returned</c> before it disables the aircraft, a landed aircraft despawned at a
/// friendly airbase skips <c>ReportKilled</c>, and a player who disconnects has their aircraft disabled with no report.
/// <c>Unit.disabled</c> alone can't tell those apart, and <c>UnitState.Destroyed</c> is also set on every unit the
/// game destroys at the end of a mission. A building the game repairs comes back under the same ID and is announced
/// with <c>MessageManager.RpcRepairMessage</c>, which tells the map tools it can die again.
/// <para>
/// The handlers' names carry a generated hash, so they're found by their prefixes. Without them, a destroyed unit's
/// drawings read <c>lost</c>, as before. A throw is logged and the kill feed goes on.
/// </para>
/// </summary>
internal static class UnitKillPatch
{
    private const string KillHandlerPrefix = "UserCode_RpcKillMessage";
    private const string RepairHandlerPrefix = "UserCode_RpcRepairMessage";

    private static Harmony? _harmony;
    private static MapToolHost? _host;
    private static ManualLogSource? _logger;

    public static void Apply(MapToolHost host, ManualLogSource logger)
    {
        var kill = Handler(KillHandlerPrefix);
        var repair = Handler(RepairHandlerPrefix);
        if (kill == null || repair == null)
        {
            logger.LogWarning($"MessageManager has no {(kill == null ? KillHandlerPrefix : RepairHandlerPrefix)} in this game version: a destroyed unit's drawings read lost instead of going.");
            return;
        }

        _host = host;
        _logger = logger;
        _harmony = new Harmony(Plugin.PluginGuid + ".kills");
        _harmony.Patch(kill, postfix: new HarmonyMethod(typeof(UnitKillPatch), nameof(AfterKillMessage)));
        _harmony.Patch(repair, postfix: new HarmonyMethod(typeof(UnitKillPatch), nameof(AfterRepairMessage)));
    }

    public static void Remove()
    {
        _harmony?.UnpatchSelf();
        _harmony = null;
        _host = null;
    }

    private static MethodInfo? Handler(string prefix) =>
        AccessTools.GetDeclaredMethods(typeof(MessageManager)).FirstOrDefault(method => method.Name.StartsWith(prefix, StringComparison.Ordinal));

    private static void AfterKillMessage(PersistentID killedID)
    {
        try
        {
            _host?.OnUnitKilled(killedID.Id);
        }
        catch (Exception exception)
        {
            _logger?.LogError($"A destroyed unit's drawings stay after an error. {exception}");
        }
    }

    private static void AfterRepairMessage(PersistentID id)
    {
        try
        {
            _host?.OnUnitRepaired(id.Id);
        }
        catch (Exception exception)
        {
            _logger?.LogError($"A repaired unit stays marked destroyed after an error. {exception}");
        }
    }
}
