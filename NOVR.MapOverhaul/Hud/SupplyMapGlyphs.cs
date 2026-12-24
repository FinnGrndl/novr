using System.Collections.Generic;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace NoMapOverhaul.Hud;

/// <summary>
/// Gives friendly ammo and fuel sources away from an airbase the supply glyphs on the map in place of their own icons; an
/// airbase's own are named on its label instead (<see cref="SupplySources.AirbaseOf"/>). Each unit's map icon is one
/// <c>UnitMapIcon</c> whose image takes the unit's sprite once, in <c>SetIcon</c>, and the minimap is the same map moved
/// to the corner, so swapping the sprite there covers both and keeps the game's click, tooltip, colour and size. The
/// glyph stays upright and square: a truck's icon otherwise turns with its heading and a depot's stretches to its
/// footprint, so turning is switched off and the footprint squared to its longer side while the glyph shows, and both
/// are put back with the unit's own sprite when it goes. A captured depot changes side through the icon's faction
/// handler, which is patched too. Glyphs of one kind that overlap on screen show as one, as the HUD's tags do.
/// </summary>
internal static class SupplyMapGlyphs
{
    /// <summary>How often overlapping glyphs are sorted out again, as the map zooms and trucks move.</summary>
    private const float OverlapSeconds = 0.25f;

    /// <summary>How often supply vehicles are checked again for driving into or out of an airbase.</summary>
    private const float AirbaseSeconds = 2f;

    private static readonly AccessTools.FieldRef<UnitMapIcon, bool>? OrientRef = FieldRef<bool>("orient");
    private static readonly AccessTools.FieldRef<UnitMapIcon, Vector3>? TrueSizeRef = FieldRef<Vector3>("unitTrueSize");
    private static readonly AccessTools.FieldRef<UnitMapIcon, Vector3>? ProportionsRef = FieldRef<Vector3>("iconProportions");

    /// <summary>Each swapped icon's glyph, and its own orientation and footprint, put back when it loses the glyph.</summary>
    private static readonly Dictionary<UnitMapIcon, (SupplyKind Kind, bool Orient, Vector3 TrueSize, Vector3 Proportions)> Swapped = new();

    private static readonly List<UnitMapIcon> Shown = new();
    private static readonly Harmony Harmony = new(Plugin.PluginGuid + ".supply-glyphs");
    private static ManualLogSource? _logger;
    private static bool _on;
    private static float _nextOverlapTime;
    private static float _nextAirbaseTime;

    public static void Apply(ManualLogSource logger)
    {
        var setIcon = AccessTools.Method(typeof(UnitMapIcon), nameof(UnitMapIcon.SetIcon));
        var factionChanged = AccessTools.Method(typeof(UnitMapIcon), "UnitMapIcon_OnFactionChanged");
        if (setIcon == null || factionChanged == null || OrientRef == null || TrueSizeRef == null || ProportionsRef == null)
        {
            logger.LogWarning("UnitMapIcon has changed in this game version: no supply glyphs on the map.");
            return;
        }

        _logger = logger;
        var postfix = new HarmonyMethod(typeof(SupplyMapGlyphs), nameof(AfterIconChange));
        Harmony.Patch(setIcon, postfix: postfix);
        Harmony.Patch(factionChanged, postfix: postfix);
    }

    public static void Remove()
    {
        Sync(false);
        Harmony.UnpatchSelf();
        _logger = null;
    }

    /// <summary>
    /// Called every frame with whether glyphs should show; walks the map's icons only when that changes, and sorts out
    /// overlapping glyphs a few times a second while they show.
    /// </summary>
    public static void Sync(bool on)
    {
        if (_logger == null)
        {
            return;
        }

        if (on != _on)
        {
            _on = on;
            var map = SceneSingleton<DynamicMap>.i;
            if (map != null)
            {
                foreach (var icon in map.mapIcons)
                {
                    if (icon is UnitMapIcon unitIcon && unitIcon != null)
                    {
                        Refresh(unitIcon);
                    }
                }
            }

            if (!on)
            {
                Swapped.Clear();
            }
        }

        if (_on && Time.unscaledTime >= _nextAirbaseTime)
        {
            _nextAirbaseTime = Time.unscaledTime + AirbaseSeconds;
            RefreshVehicles();
        }

        if (_on && Time.unscaledTime >= _nextOverlapTime)
        {
            _nextOverlapTime = Time.unscaledTime + OverlapSeconds;
            HideOverlaps();
        }
    }

    /// <summary>Buildings stay where they are; a supply truck can drive into an airbase or out of one.</summary>
    private static void RefreshVehicles()
    {
        var map = SceneSingleton<DynamicMap>.i;
        if (map == null)
        {
            return;
        }

        foreach (var icon in map.mapIcons)
        {
            if (icon is UnitMapIcon unitIcon && unitIcon != null && unitIcon.unit is { } unit && unit is not Building &&
                SupplySources.MapKind(unit) != null)
            {
                Refresh(unitIcon);
            }
        }
    }

    private static void AfterIconChange(UnitMapIcon __instance)
    {
        try
        {
            Refresh(__instance);
        }
        catch (System.Exception exception)
        {
            _logger?.LogError($"Couldn't change a supply source's map icon. {exception}");
        }
    }

    private static void Refresh(UnitMapIcon icon)
    {
        var unit = icon.unit;
        var kind = _on && unit != null && !unit.disabled && unit.NetworkHQ != null &&
                   DynamicMap.GetFactionMode(unit.NetworkHQ) == FactionMode.Friendly && SupplySources.MapKind(unit) is { } supply &&
                   SupplySources.AirbaseOf(unit) == null
            ? supply
            : (SupplyKind?)null;
        var swapped = Swapped.TryGetValue(icon, out var own);
        if (kind is { } glyph)
        {
            if (!swapped)
            {
                if (Swapped.Count >= MaxSwapped)
                {
                    PruneDestroyed();
                }

                own = (glyph, OrientRef!(icon), TrueSizeRef!(icon), ProportionsRef!(icon));
            }

            Swapped[icon] = (glyph, own.Orient, own.TrueSize, own.Proportions);
            icon.iconImage.sprite = SupplyGlyphs.For(glyph, forMap: true);
            OrientRef!(icon) = false;
            var side = Mathf.Max(own.TrueSize.x, own.TrueSize.y);
            TrueSizeRef!(icon) = new Vector3(side, side, own.TrueSize.z);
            ProportionsRef!(icon) = new Vector3(side, side, own.TrueSize.z).normalized;
        }
        else if (swapped)
        {
            Swapped.Remove(icon);
            OrientRef!(icon) = own.Orient;
            TrueSizeRef!(icon) = own.TrueSize;
            ProportionsRef!(icon) = own.Proportions;
            icon.iconImage.enabled = true;
            if (unit != null)
            {
                icon.iconImage.sprite = unit.definition.mapIcon;
            }
        }
    }

    /// <summary>
    /// For each kind, keeps the first glyph of any that overlap on screen and hides the rest, so a line of trucks reads as
    /// one glyph. Hidden icons take no clicks; zoomed in far enough to part them, each shows again.
    /// </summary>
    private static void HideOverlaps()
    {
        for (var kind = SupplyKind.Ammo; kind <= SupplyKind.Fuel; kind++)
        {
            Shown.Clear();
            foreach (var pair in Swapped)
            {
                var icon = pair.Key;
                if (pair.Value.Kind != kind || icon == null || !icon.gameObject.activeInHierarchy)
                {
                    continue;
                }

                var rect = icon.iconImage.rectTransform;
                var half = HalfWidth(rect);
                var overlaps = false;
                foreach (var kept in Shown)
                {
                    var keptRect = kept.iconImage.rectTransform;
                    var reach = half + HalfWidth(keptRect);
                    var apart = rect.position - keptRect.position;
                    if (Mathf.Abs(apart.x) < reach && Mathf.Abs(apart.y) < reach)
                    {
                        overlaps = true;
                        break;
                    }
                }

                if (icon.iconImage.enabled == overlaps)
                {
                    icon.iconImage.enabled = !overlaps;
                }

                if (!overlaps)
                {
                    Shown.Add(icon);
                }
            }
        }

        Shown.Clear();
    }

    /// <summary>Half the square glyph's drawn width, in the same space as its position; it stays upright on screen.</summary>
    private static float HalfWidth(RectTransform rect) => rect.rect.width * Mathf.Abs(rect.lossyScale.x) * 0.5f;

    /// <summary>A new mission destroys the old icons without telling the patch, so their entries go once this many pile up.</summary>
    private const int MaxSwapped = 512;

    private static readonly List<UnitMapIcon> Dead = new();

    private static void PruneDestroyed()
    {
        foreach (var icon in Swapped.Keys)
        {
            if (icon == null)
            {
                Dead.Add(icon!);
            }
        }

        foreach (var icon in Dead)
        {
            Swapped.Remove(icon);
        }

        Dead.Clear();
    }

    private static AccessTools.FieldRef<UnitMapIcon, T>? FieldRef<T>(string name) =>
        AccessTools.DeclaredField(typeof(UnitMapIcon), name) is { } field && field.FieldType == typeof(T)
            ? AccessTools.FieldRefAccess<UnitMapIcon, T>(field)
            : null;
}
