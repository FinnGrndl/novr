using BepInEx.Logging;
using HarmonyLib;

namespace NoMapOverhaul.Runways;

internal static class RunwayServicePatch
{
    private static readonly Harmony Harmony = new(Plugin.PluginGuid + ".runway-service");
    private static ApproachRunways? _runways;

    public static void Apply(ApproachRunways runways, ManualLogSource logger)
    {
        _runways = runways;
        CombatHUD.onSetAircraft.AddListener(runways, OnSpawn);
        Harmony.Patch(AccessTools.Method(typeof(CountermeasureManager), nameof(CountermeasureManager.Rearm)),
            postfix: new HarmonyMethod(typeof(RunwayServicePatch), nameof(AfterRearm)));
        var refuel = AccessTools.Method(typeof(Aircraft), "SetFuelLevel");
        if (refuel == null)
        {
            logger.LogWarning("Aircraft.SetFuelLevel is missing in this game version: refuelling won't clear the selected runway.");
            return;
        }

        Harmony.Patch(refuel, postfix: new HarmonyMethod(typeof(RunwayServicePatch), nameof(AfterRefuel)));
    }

    public static void Remove()
    {
        if (_runways != null) CombatHUD.onSetAircraft.RemoveListener(_runways);
        Harmony.UnpatchSelf();
        _runways = null;
    }

    private static void OnSpawn(CombatHUD hud) => _runways?.Target(null);

    private static void AfterRearm(CountermeasureManager __instance, RearmEventArgs e)
    {
        if (GameManager.GetLocalAircraft(out var aircraft) && aircraft.countermeasureManager == __instance &&
            (System.Array.Exists(e.Stations, amount => amount > 0) || System.Array.TrueForAll(e.Stations, amount => amount == 0)))
        {
            _runways?.Target(null);
        }
    }

    private static void AfterRefuel(Aircraft __instance, Unit refueler, bool ___needsFuel)
    {
        if (refueler != null && !___needsFuel && GameManager.IsLocalAircraft(__instance))
        {
            _runways?.Target(null);
        }
    }
}
