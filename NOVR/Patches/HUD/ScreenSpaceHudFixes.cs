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
    /// CombatHUD.AssessUnitPriority ranks the candidates inside the designator circle by
    /// threat/opportunity divided by range * (designator to marker)^2, with the marker given as a
    /// 2D screen point at z = 0. In VR the designator is a HUD-space point about 1000 units deep,
    /// so that distance is ~1000 for every candidate and the ranking collapses to range and threat:
    /// the game picked the nearest or most threatening unit in the circle instead of the one under
    /// the diamond. In VR the unit whose marker is closest to the diamond wins.
    /// </summary>
    [HarmonyPatch(typeof(CombatHUD), "AssessUnitPriority")]
    private static class AssessUnitPriorityPatch
    {
        // About 2 degrees at the HUD distance: roughly the size of a marker.
        private const float OverlapPenalty = 35f;

        private static bool Prefix(CombatHUD __instance, Unit unit, Vector3 designatorPos, Vector2 screenPos, ref float __result)
        {
            if (!XRSettings.enabled || unit == null) return true;

            var d = VrHudProjectionHelper.HudDistance;
            var z = Mathf.Sqrt(Mathf.Max(0f, d * d - screenPos.x * screenPos.x - screenPos.y * screenPos.y));
            var marker = new Vector3(screenPos.x, screenPos.y, z);
            var distance = (designatorPos - marker).magnitude;

            // Among markers that overlap under the diamond, the nearer unit wins (e.g. a missile
            // in front of the aircraft behind it): range adds up to one marker size, on a log
            // scale from 50 m to 100 km, so it only decides between near-equal candidates.
            var aircraft = __instance.aircraft;
            if (aircraft != null)
            {
                var range = Mathf.Max(Vector3.Distance(aircraft.transform.position, unit.transform.position), 50f);
                distance += OverlapPenalty * Mathf.Clamp01(Mathf.Log10(range / 50f) / 3.3f);
            }

            __result = 1f / (1f + distance * distance);
            return false;
        }
    }

    /// <summary>Logs what the designator sees on every target select, for tuning in the headset.</summary>
    [HarmonyPatch(typeof(CombatHUD), "TargetSelect")]
    private static class TargetSelectDiagnostics
    {
        private static void Prefix(CombatHUD __instance)
        {
            if (!XRSettings.enabled || __instance.targetDesignator == null) return;

            var desig = __instance.targetDesignator.transform.position;
            var report = new System.Text.StringBuilder(
                $"[NOVR] TargetSelect: designator {desig} ({Vector3.Angle(desig, Vector3.forward):F1} deg off HUD forward).");
            var markers = Traverse.Create(__instance).Field<List<HUDUnitMarker>>("markers").Value;
            if (markers != null)
            {
                foreach (var m in markers)
                {
                    if (m == null || m.image == null || !m.image.enabled || m.unit == null) continue;
                    var p = m.image.transform.position;
                    var angle = Vector3.Angle(p, desig);
                    if (angle > 25f) continue;
                    report.Append($" | {m.unit.unitName}: {angle:F1} deg, dist {Vector3.Distance(p, desig):F0}");
                }
            }

            Debug.Log(report.ToString());
        }

        private static void Postfix(CombatHUD __instance)
        {
            if (!XRSettings.enabled) return;
            var list = __instance.TargetList;
            Debug.Log($"[NOVR] TargetSelect result: {(list != null && list.Count > 0 && list[0] != null ? list[0].unitName : "none")}");
        }
    }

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
