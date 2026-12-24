using System;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.UIStyleSystem;
using UnityEngine;
using UnityEngine.UI;

namespace NoMapOverhaul.Drawing;

internal static class MapColourPatch
{
    private static readonly Harmony Harmony = new(Plugin.PluginGuid + ".map-colour");
    private static ModSettings? _settings;
    private static DynamicMap? _map;

    public static void Apply(ModSettings settings, ManualLogSource logger)
    {
        var update = AccessTools.Method(typeof(GridLabels), nameof(GridLabels.UpdateGridColor));
        if (update == null || AccessTools.Field(typeof(GridLabels), "gridImages") == null)
        {
            logger.LogWarning("GridLabels.UpdateGridColor or gridImages is missing in this game version: Map / Base Map settings have no effect.");
            return;
        }

        Harmony.Patch(update, postfix: new HarmonyMethod(typeof(MapColourPatch), nameof(AfterGridColor)));
        _settings = settings;
        settings.Enabled.SettingChanged += OnChange;
        settings.BaseMapColor.SettingChanged += OnChange;
        settings.Greyscale.SettingChanged += OnChange;
        settings.GridColor.SettingChanged += OnChange;
    }

    public static void Remove()
    {
        if (_settings == null)
        {
            return;
        }

        Harmony.UnpatchSelf();
        _settings.Enabled.SettingChanged -= OnChange;
        _settings.BaseMapColor.SettingChanged -= OnChange;
        _settings.Greyscale.SettingChanged -= OnChange;
        _settings.GridColor.SettingChanged -= OnChange;
        _settings = null;
        Refresh();
        _map = null;
    }

    private static void OnChange(object sender, EventArgs args) => Refresh();

    private static void Refresh()
    {
        if (_map != null)
        {
            _map.mapImage.GetComponent<Image>().color = ThemeManager.Active.ColorTheme.MapBackground;
            _map.gridLabels.UpdateGridColor();
        }
    }

    private static void AfterGridColor(GameObject[] ___gridImages)
    {
        _map = SceneSingleton<DynamicMap>.i;
        if (_map == null || _settings == null || !_settings.Enabled.Value)
        {
            return;
        }

        var terrain = _settings.BaseMapColor.Value;
        bool greyscale = _settings.Greyscale.Value;
        if (terrain != Color.green || greyscale)
        {
            var image = _map.mapImage.GetComponent<Image>();
            var tint = terrain == Color.green ? image.color : terrain;
            float grey = tint.grayscale;
            image.color = greyscale ? new Color(grey, grey, grey, tint.a) : tint;
        }

        var grid = _settings.GridColor.Value;
        if (grid != Color.green)
        {
            foreach (var tile in ___gridImages)
            {
                tile.GetComponent<Image>().color = grid;
            }
        }
    }
}
