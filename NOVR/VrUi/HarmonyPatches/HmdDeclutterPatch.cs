using HarmonyLib;
using UnityEngine;

namespace NOVR.VrUi.HarmonyPatches;

/// <summary>
/// Makes the game's own HMD declutter work in VR (idea ported from the FinnGrndl fork).
///
/// <c>HeadMountedDisplay.Update</c> hides each helmet readout (speed, altitude, bearing,
/// horizon) when <c>FlightHud.GetHUDCenter().position</c> is within <c>hideDistance</c> canvas
/// pixels of it: on a flat screen, "this readout overlaps the HUD". In VR the HUD is fixed in
/// the cockpit and the helmet display is a separate head-locked plane, so that comparison mixes
/// two spaces and the readouts appear or vanish at the wrong place around the HUD's edge.
///
/// For the duration of the call the HUD centre is moved to where it actually appears on the
/// helmet display's plane (seen from the eye at the HUD space origin), and hideDistance is
/// converted from canvas pixels to world units of that plane. The hide logic itself runs
/// unchanged, per readout, with the game's own setting. Both values are restored afterwards.
/// </summary>
[HarmonyPatch(typeof(HeadMountedDisplay), "Update")]
internal static class HmdDeclutterPatch
{
    private static readonly AccessTools.FieldRef<HeadMountedDisplay, float> HideDistanceRef =
        AccessTools.FieldRefAccess<HeadMountedDisplay, float>("hideDistance");

    private struct State
    {
        public Transform HudCenter;
        public Vector3 HudCenterPosition;
        public float HideDistance;
    }

    [HarmonyPrefix]
    private static void Prefix(HeadMountedDisplay __instance, out State? __state)
    {
        __state = null;
        if (!UnityEngine.XR.XRSettings.enabled) return;

        var hudCenter = SceneSingleton<FlightHud>.i != null ? SceneSingleton<FlightHud>.i.GetHUDCenter() : null;
        if (hudCenter == null) return;

        var hmd = __instance.transform;
        __state = new State
        {
            HudCenter = hudCenter,
            HudCenterPosition = hudCenter.position,
            HideDistance = HideDistanceRef(__instance),
        };

        // NOVRHMDBehavior and NOVRFlightHudBehavior both place their canvases around the HUD
        // space origin (the eye), so the ray from the origin through the HUD centre is the
        // direction the pilot sees the HUD in.
        var direction = hudCenter.position.normalized;
        var normal = hmd.forward;
        var facing = Vector3.Dot(direction, normal);
        hudCenter.position = facing > 0.05f
            ? direction * (Vector3.Dot(hmd.position, normal) / facing)
            : hmd.position - normal * 1e6f; // HUD behind the view: nothing overlaps it

        // The game's own radius (bearing angle * half the HMD size, in pixels) works out to
        // roughly 90 degrees here, so the readouts only came back when looking fully sideways.
        // Hide a readout only while it is within HMD Hide Angle of the main HUD centre, so each
        // one appears as soon as it is clear of the HUD.
        var angle = Mathf.Clamp(VrUi.SpecialBehavior.PitchLadderConfig.HmdHideAngle.Value, 2f, 60f);
        HideDistanceRef(__instance) = Mathf.Abs(Vector3.Dot(hmd.position, normal)) * Mathf.Tan(angle * Mathf.Deg2Rad);
    }

    [HarmonyFinalizer]
    private static void Finalizer(HeadMountedDisplay __instance, State? __state)
    {
        if (__state == null) return;
        var state = __state.Value;
        if (state.HudCenter != null) state.HudCenter.position = state.HudCenterPosition;
        HideDistanceRef(__instance) = state.HideDistance;
    }
}
