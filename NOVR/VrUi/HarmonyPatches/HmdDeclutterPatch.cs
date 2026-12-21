using HarmonyLib;
using UnityEngine;

namespace NOVR.VrUi.HarmonyPatches;

/// <summary>
/// HMD declutter for VR.
///
/// <c>HeadMountedDisplay.Update</c> hides each helmet readout (speed, altitude, bearing, horizon)
/// while it is within <c>hideDistance</c> of <c>FlightHud.GetHUDCenter().position</c>. On a flat
/// screen both are pixels of the same space. In VR the main HUD is fixed in the cockpit at +Z of
/// the HUD space and the HMD is a head-locked plane, and the game additionally rewrites the HUD
/// centre to flat-screen pixel coordinates every frame, so the comparison is meaningless: the
/// readouts only came back once the head was turned 90 degrees or more.
///
/// In VR the update is replaced by the same work with an angular test: each readout is shown as
/// soon as its direction from the eye is more than HMD Hide Angle away from the main HUD's
/// direction, so the readouts peel off the main HUD one by one as the head turns away.
/// </summary>
[HarmonyPatch(typeof(HeadMountedDisplay), "Update")]
internal static class HmdDeclutterPatch
{
    private static readonly AccessTools.FieldRef<HeadMountedDisplay, HUDApp> HorizonRef =
        AccessTools.FieldRefAccess<HeadMountedDisplay, HUDApp>("horizon");
    private static readonly AccessTools.FieldRef<HeadMountedDisplay, HUDApp> AltitudeRef =
        AccessTools.FieldRefAccess<HeadMountedDisplay, HUDApp>("altitude");
    private static readonly AccessTools.FieldRef<HeadMountedDisplay, HUDApp> SpeedRef =
        AccessTools.FieldRefAccess<HeadMountedDisplay, HUDApp>("speed");
    private static readonly AccessTools.FieldRef<HeadMountedDisplay, HUDApp> BearingRef =
        AccessTools.FieldRefAccess<HeadMountedDisplay, HUDApp>("bearing");
    private static readonly AccessTools.FieldRef<HeadMountedDisplay, Aircraft> AircraftPrevRef =
        AccessTools.FieldRefAccess<HeadMountedDisplay, Aircraft>("aircraftPrev");
    private static readonly AccessTools.FieldRef<HeadMountedDisplay, bool> TelemetryVisibleRef =
        AccessTools.FieldRefAccess<HeadMountedDisplay, bool>("telemetryVisible");

    private static float _nextLog;

    [HarmonyPrefix]
    private static bool Prefix(HeadMountedDisplay __instance)
    {
        if (!UnityEngine.XR.XRSettings.enabled) return true;

        var combatHud = SceneSingleton<CombatHUD>.i;
        if (!TelemetryVisibleRef(__instance) || combatHud == null || combatHud.aircraft == null) return false;

        var horizon = HorizonRef(__instance);
        var altitude = AltitudeRef(__instance);
        var speed = SpeedRef(__instance);
        var bearing = BearingRef(__instance);
        if (horizon == null || altitude == null || speed == null || bearing == null) return true;

        var aircraft = combatHud.aircraft;
        if (aircraft != AircraftPrevRef(__instance))
        {
            bearing.Initialize(aircraft);
            horizon.Initialize(aircraft);
            altitude.Initialize(aircraft);
            speed.Initialize(aircraft);
            AircraftPrevRef(__instance) = aircraft;
        }

        horizon.Refresh();
        altitude.Refresh();
        speed.Refresh();
        bearing.Refresh();

        // The HUD space has the eye at its origin and the main HUD straight ahead (+Z).
        var hideAngle = Mathf.Clamp(VrUi.SpecialBehavior.PitchLadderConfig.HmdHideAngle.Value, 0f, 60f);
        var log = Time.unscaledTime >= _nextLog;
        if (log) _nextLog = Time.unscaledTime + 5f;
        var report = log ? new System.Text.StringBuilder("[NOVR] HMD declutter:") : null;

        Apply(altitude, hideAngle, report);
        Apply(speed, hideAngle, report);
        Apply(bearing, hideAngle, report);
        Apply(horizon, hideAngle, report);

        if (report != null) Debug.Log(report.ToString());
        return false;
    }

    private static void Apply(HUDApp app, float hideAngle, System.Text.StringBuilder? report)
    {
        var angle = Vector3.Angle(app.transform.position, Vector3.forward);
        var show = angle > hideAngle;
        if (app.gameObject.activeSelf != show) app.gameObject.SetActive(show);
        report?.Append($" {app.name}={angle:F0}deg/{(show ? "on" : "off")}/{(app.gameObject.activeInHierarchy ? "vis" : "hidden-parent")}");
    }
}
