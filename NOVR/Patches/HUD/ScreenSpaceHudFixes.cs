using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NOVR.VrUi.HarmonyPatches;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace NOVR.Patches.HUD;

/// <summary>
/// Legacy HUD elements that Nuclear Option 0.35 still places with the flat main camera's
/// WorldToScreenPoint (monitor pixels), which NOVR 0.5.2 did not re-project into the VR HUD
/// space (eye at the origin, HUD symbols at <see cref="VrHudProjectionHelper.HudDistance"/>).
/// Each fix only runs while XR is active and leaves the game's own logic in place.
/// </summary>
internal static class ScreenSpaceHudFixes
{
    private static void PlaceOnHud(Transform target, Vector3 worldPosition, Behaviour? visibility)
    {
        if (VrHudProjectionHelper.TryProjectToCockpitHud(worldPosition, out var hudPosition))
        {
            target.position = hudPosition;
            var hudCamera = APIBus.CockpitHudCamera;
            if (hudCamera != null) target.rotation = hudCamera.transform.rotation;
        }
        else if (visibility != null)
        {
            visibility.enabled = false;
        }
    }

    // ------------------------------------------------------------------ radar warning

    /// <summary>RWR direction pings (RadarWarning+RadarWarningIcon.Position).</summary>
    [HarmonyPatch]
    private static class RadarWarningIconPatch
    {
        private static readonly Type? IconType = AccessTools.Inner(typeof(RadarWarning), "RadarWarningIcon");
        private static readonly FieldInfo? ImageField = IconType != null ? AccessTools.Field(IconType, "image") : null;
        private static readonly FieldInfo? DirectionField = IconType != null ? AccessTools.Field(IconType, "direction") : null;

        private static bool Prepare() => IconType != null && ImageField != null && DirectionField != null;

        private static MethodBase TargetMethod() => AccessTools.Method(IconType, "Position");

        private static void Postfix(object __instance)
        {
            if (!XRSettings.enabled) return;
            if (ImageField!.GetValue(__instance) is not Image image || image == null || !image.enabled) return;

            var camera = SceneSingleton<CameraStateManager>.i;
            if (camera == null) return;
            var direction = (Vector3)DirectionField!.GetValue(__instance);
            PlaceOnHud(image.transform, camera.transform.position + direction * 10000f, image);
        }
    }

    /// <summary>Jammer icons (RadarWarning+JammingIcon.Position).</summary>
    [HarmonyPatch]
    private static class JammingIconPatch
    {
        private static readonly Type? IconType = AccessTools.Inner(typeof(RadarWarning), "JammingIcon");
        private static readonly FieldInfo? ImageField = IconType != null ? AccessTools.Field(IconType, "image") : null;
        private static readonly FieldInfo? UnitField = IconType != null ? AccessTools.Field(IconType, "unit") : null;

        private static bool Prepare() => IconType != null && ImageField != null && UnitField != null;

        private static MethodBase TargetMethod() => AccessTools.Method(IconType, "Position");

        private static void Postfix(object __instance)
        {
            if (!XRSettings.enabled) return;
            if (ImageField!.GetValue(__instance) is not Image image || image == null || !image.enabled) return;
            if (UnitField!.GetValue(__instance) is not Unit unit || unit == null) return;

            PlaceOnHud(image.transform, unit.transform.position, image);
        }
    }

    // ------------------------------------------------------------------ hit markers

    /// <summary>Hit markers (CombatHUD+HitMarker.Position).</summary>
    [HarmonyPatch]
    private static class HitMarkerPatch
    {
        private static readonly Type? MarkerType = AccessTools.Inner(typeof(CombatHUD), "HitMarker");

        private static bool Prepare() => MarkerType != null;

        private static MethodBase TargetMethod() => AccessTools.Method(MarkerType, "Position");

        private static void Postfix(object __instance)
        {
            if (!XRSettings.enabled) return;
            var traverse = Traverse.Create(__instance);
            var marker = traverse.Field<GameObject>("marker").Value;
            var hitUnit = traverse.Field<Unit>("hitUnit").Value;
            if (marker == null || !marker.activeSelf || hitUnit == null) return;

            var world = hitUnit.transform.position + traverse.Field<Vector3>("hitOffset").Value;
            if (VrHudProjectionHelper.TryProjectToCockpitHud(world, out var hudPosition))
            {
                marker.transform.position = hudPosition;
                var hudCamera = APIBus.CockpitHudCamera;
                if (hudCamera != null) marker.transform.rotation = hudCamera.transform.rotation;
            }
            else
            {
                marker.SetActive(false);
            }
        }
    }

    // ------------------------------------------------------------------ target selection

    /// <summary>
    /// CombatHUD.TargetSelect compares the target designator, which in VR is a HUD-space
    /// position, against candidate units. The HUD-marker path already compares HUD positions,
    /// but the fallback over the tracking database projects units with the main camera's
    /// WorldToScreenPoint (monitor pixels), so those candidates never matched or matched the
    /// wrong thing. In VR that call is answered with the HUD-space position instead (z &lt; 0
    /// when the unit is behind the view, as the game checks).
    /// </summary>
    [HarmonyPatch(typeof(CombatHUD), "TargetSelect")]
    private static class TargetSelectPatch
    {
        private static readonly MethodInfo WorldToScreen =
            AccessTools.Method(typeof(Camera), nameof(Camera.WorldToScreenPoint), new[] { typeof(Vector3) });

        private static readonly MethodInfo Replacement =
            AccessTools.Method(typeof(TargetSelectPatch), nameof(WorldToHudPoint));

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(WorldToScreen))
                {
                    instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                    instruction.operand = Replacement;
                }

                yield return instruction;
            }
        }

        private static Vector3 WorldToHudPoint(Camera camera, Vector3 world)
        {
            if (!XRSettings.enabled) return camera.WorldToScreenPoint(world);
            return VrHudProjectionHelper.TryProjectToCockpitHud(world, out var hud)
                ? hud
                : new Vector3(0f, 0f, -1f);
        }
    }
}
