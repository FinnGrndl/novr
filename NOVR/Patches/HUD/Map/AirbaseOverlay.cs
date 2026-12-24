using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.UIStyleSystem;
using UnityEngine;

namespace NOVR.Patches.HUD.Map;

/// <summary>
/// "Show All Airbases": a bindable key that toggles every airbase on the map - own, enemy and
/// not captured - whatever weapon or HUD mode is selected and also while flying (the game only
/// shows its own faction's airbases, and only while choosing where to spawn).
///
/// Enemy and neutral bases get their own map icons, coloured hostile/neutral; they cannot be
/// clicked to spawn. Turning the overlay off removes them and hands visibility back to the game.
/// </summary>
internal static class AirbaseOverlay
{
    public static ConfigEntry<KeyboardShortcut> Shortcut = null!;
    public static ConfigEntry<bool> Active = null!;

    private static readonly AccessTools.FieldRef<DynamicMap, Dictionary<Airbase, AirbaseMapIcon>> LookupRef =
        AccessTools.FieldRefAccess<DynamicMap, Dictionary<Airbase, AirbaseMapIcon>>("airbaseIconLookup");
    private static readonly MethodInfo? ShouldShowAirbaseMethod =
        AccessTools.Method(typeof(DynamicMap), "ShouldShowAirbase");

    private static readonly HashSet<AirbaseMapIcon> ExtraIcons = new();
    private static float _nextSync;

    /// <summary>Name of the game input action (bindable in the game's own controls settings).</summary>
    public const string ActionName = "Show All Airbases";
    /// <summary>
    /// Registers <see cref="ActionName"/> as a game control, bindable in the game's controls settings to any key,
    /// joystick or HOTAS button (needs the Extra Input Framework mod).
    /// </summary>
    public static void RegisterGameAction() => GameInputActions.Register(ActionName);

    private static bool GameActionPressed() => GameInputActions.Pressed(ActionName);

    public static void Bind(ConfigFile config)
    {
        Shortcut = config.Bind(
            "Map",
            "Show All Airbases Shortcut",
            new KeyboardShortcut(KeyCode.F10),
            "Toggles all airbases on the map: own (friendly colour), enemy (hostile colour) and not captured (neutral colour), regardless of weapon or HUD mode. For HOTAS users, map a joystick button to this key via external software.");
        Active = config.Bind(
            "Map",
            "Show All Airbases",
            false,
            "Current state of the Show All Airbases toggle; kept between sessions.");
    }

    [HarmonyPatch(typeof(DynamicMap), "Update")]
    private static class MapUpdatePatch
    {
        private static void Postfix(DynamicMap __instance)
        {
            if (Shortcut == null) return;

            if (Shortcut.Value.IsDown() || GameActionPressed())
            {
                Active.Value = !Active.Value;
                Debug.Log($"[NOVR] Show All Airbases: {(Active.Value ? "on" : "off")}.");
                Sync(__instance);
                try
                {
                    GameplayUI.i?.GameMessage(Active.Value ? "All airbases shown on map" : "All airbases hidden");
                }
                catch
                {
                    // The message feed only exists in flight scenes.
                }
                return;
            }

            // Airbases change hands during a mission; pick up any that are missing.
            if (Active.Value && Time.unscaledTime >= _nextSync)
            {
                _nextSync = Time.unscaledTime + 2f;
                Sync(__instance);
            }
        }
    }

    [HarmonyPatch(typeof(DynamicMap), "RefreshAirbases")]
    private static class RefreshAirbasesPatch
    {
        // The game destroyed every icon in the lookup, ours included.
        private static void Postfix(DynamicMap __instance)
        {
            ExtraIcons.Clear();
            if (Active != null && Active.Value) Sync(__instance);
        }
    }

    [HarmonyPatch(typeof(DynamicMap), "GenerateMap")]
    private static class GenerateMapPatch
    {
        private static void Postfix(DynamicMap __instance)
        {
            ExtraIcons.Clear();
            if (Active != null && Active.Value) Sync(__instance);
        }
    }

    [HarmonyPatch(typeof(AirbaseMapIcon), nameof(AirbaseMapIcon.UpdateIcon))]
    private static class UpdateIconPatch
    {
        private static void Postfix(AirbaseMapIcon __instance, bool mapMaximized)
        {
            if (Active == null || !Active.Value || !mapMaximized || __instance.airbase == null) return;

            if (!__instance.gameObject.activeSelf) __instance.gameObject.SetActive(true);
            if (__instance.iconImage != null && !__instance.iconImage.enabled) __instance.iconImage.enabled = true;
        }
    }

    [HarmonyPatch(typeof(AirbaseMapIcon), "GetColor")]
    private static class GetColorPatch
    {
        private static void Postfix(AirbaseMapIcon __instance, ref Color __result)
        {
            var airbase = __instance.airbase;
            var theme = ThemeManager.Active;
            if (airbase == null || theme == null) return;

            var hq = airbase.CurrentHQ;
            var ownHq = SceneSingleton<DynamicMap>.i != null ? SceneSingleton<DynamicMap>.i.HQ : null;
            if (hq == null)
                __result = theme.ColorTheme.MapIconNeutral;
            else if (ownHq != null && hq != ownHq)
                __result = theme.ColorTheme.MapIconHostile;
        }
    }

    [HarmonyPatch(typeof(AirbaseMapIcon), nameof(AirbaseMapIcon.ClickIcon))]
    private static class ClickIconPatch
    {
        // Enemy and neutral bases are for orientation only, never a spawn point.
        private static bool Prefix(AirbaseMapIcon __instance) => !ExtraIcons.Contains(__instance);
    }

    private static void Sync(DynamicMap map)
    {
        var lookup = LookupRef(map);
        if (lookup == null) return;

        if (Active.Value)
        {
            foreach (var airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (airbase == null || lookup.ContainsKey(airbase)) continue;
                map.AddIcon(airbase);
                if (lookup.TryGetValue(airbase, out var icon) && icon != null) ExtraIcons.Add(icon);
            }

            return;
        }

        if (ExtraIcons.Count > 0)
        {
            var remove = new List<Airbase>();
            foreach (var pair in lookup)
            {
                if (pair.Value != null && ExtraIcons.Contains(pair.Value)) remove.Add(pair.Key);
            }

            foreach (var airbase in remove)
            {
                var icon = lookup[airbase];
                lookup.Remove(airbase);
                if (icon != null) Object.Destroy(icon.gameObject);
            }

            ExtraIcons.Clear();
        }

        // Back to the game's own rule for its own airbases.
        if (DynamicMap.mapMaximized && ShouldShowAirbaseMethod != null)
        {
            if ((bool)ShouldShowAirbaseMethod.Invoke(map, null)) map.ShowAirbases();
            else map.HideAirbases();
        }
    }
}
