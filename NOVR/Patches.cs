using HarmonyLib;
using UnityEngine;
using UnityEngine.XR;

namespace NOVR;

[HarmonyPatch(typeof(Camera), "set_fieldOfView")]
public static class CameraPatches
{
    [HarmonyPrefix]
    // Unity already prevents this on XR cameras, but it also nags you constantly about it.
    // Some games try to change the FOV every frame, and all those logs can reduce performance.
    //
    // Only block it on stereo/XR display cameras while XR is active: render-texture and mono
    // cameras (e.g. the TargetCam screen) must keep their fieldOfView, or Unity's LODGroup and
    // distance culling run against the wrong angle. On Nuclear Option 0.35 / Unity 6 a blocked
    // TargetCam FOV inflates LODs to the point of a large frame-time spike (port of upstream
    // NOVR f1747a0).
    private static bool PreventChangingFov(Camera __instance)
    {
        if (!XRSettings.enabled)
        {
            return true;
        }

        return __instance != null &&
               (__instance.targetTexture != null || __instance.stereoTargetEye == StereoTargetEyeMask.None);
    }
}
