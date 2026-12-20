using System;
using System.Reflection;
using HarmonyLib;
using NOVR.VrUi.Capture;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NOVR.VrUi.HarmonyPatches;

/// <summary>
/// The two render-pipeline hooks the captured-menu backend needs.
///
/// 1. <see cref="Install"/> enqueues <see cref="OverlayUiCapturePass"/> on the
///    capture camera's renderer from <c>RenderPipelineManager.beginCameraRendering</c>.
///    A BepInEx plugin cannot edit the URP asset's renderer feature list, so the
///    pass is injected per camera, per frame. (It used to be injected from a
///    <c>UniversalRenderer.Setup</c> postfix; Unity 6's Render Graph path, which
///    Nuclear Option 0.35 uses, never calls Setup.)
/// 2. <see cref="RendersOverlayUiPatch"/> / <see cref="UniversalRendersOverlayUiPatch"/>
///    stop URP drawing the same canvases into the eye buffers. URP's overlay-UI
///    passes are gated on <c>rendersOverlayUI</c> — on <c>CameraData</c> in
///    compatibility mode and on <c>UniversalCameraData</c> under Render Graph —
///    so denying it there leaves the capture pass as the only thing that draws
///    them; otherwise the menu would appear twice: once on the panel and once
///    smeared flat across both eyes.
/// </summary>
internal static class OverlayUiCaptureRenderPatches
{
    private static readonly OverlayUiCapturePass CapturePass = new();
    private static bool _installed;

    internal static void Install()
    {
        if (_installed) return;
        _installed = true;
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        var isMenuCapture = MenuCaptureBackend.IsCaptureCamera(camera);
        if (!isMenuCapture && !FlightHudCaptureBackend.IsCaptureCamera(camera)) return;

        try
        {
            var renderer = camera.GetUniversalAdditionalCameraData()?.scriptableRenderer;
            if (renderer == null) return;

            renderer.EnqueuePass(CapturePass);
            if (isMenuCapture) MenuCaptureBackend.NotifyCapturePassEnqueued();
        }
        catch (Exception e)
        {
            MenuCaptureBackend.ReportRenderHookFailure($"EnqueuePass failed: {e.Message}");
        }
    }

    private static bool ShouldSuppressOverlayUi =>
        // Either backend: whichever one is capturing has taken ownership of
        // the overlay canvases, and URP must stop drawing them into the eye
        // buffers or they appear twice — once on the panel, once smeared
        // flat across both eyes.
        MenuCaptureBackend.SuppressesScreenOverlayUi || FlightHudCaptureBackend.IsActive;

    // Both getters are looked up rather than named in [HarmonyPatch]: if a URP update turned
    // either into a field, a hard-coded getter target would throw inside PatchAll and take every
    // other patch of the mod down with it. A missing getter only skips its own patch.
    [HarmonyPatch]
    private static class RendersOverlayUiPatch
    {
        private static MethodBase? TargetMethod() =>
            AccessTools.PropertyGetter(typeof(CameraData), nameof(CameraData.rendersOverlayUI));

        private static bool Prepare() => TargetMethod() != null;

        [HarmonyPostfix]
        private static void Postfix(ref bool __result)
        {
            if (__result && ShouldSuppressOverlayUi) __result = false;
        }
    }

    [HarmonyPatch]
    private static class UniversalRendersOverlayUiPatch
    {
        private static MethodBase? TargetMethod() =>
            AccessTools.PropertyGetter(typeof(UniversalCameraData), nameof(UniversalCameraData.rendersOverlayUI));

        private static bool Prepare() => TargetMethod() != null;

        [HarmonyPostfix]
        private static void Postfix(ref bool __result)
        {
            if (__result && ShouldSuppressOverlayUi) __result = false;
        }
    }
}
