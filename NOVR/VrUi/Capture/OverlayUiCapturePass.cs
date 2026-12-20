using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace NOVR.VrUi.Capture;

/// <summary>
/// Draws the game's ScreenSpaceOverlay canvases into whatever target the
/// capture camera is rendering to.
///
/// The overlay-UI renderer list is the engine's own overlay-UI entry point —
/// the same one URP's <c>DrawScreenSpaceUIPass</c> uses — so the canvases
/// render through the real overlay path: strict hierarchy draw order, render
/// queue ignored, local z ignored, layers and cameras irrelevant, stencil
/// masks behaving exactly as they do on a flat screen. That is the whole point
/// of this backend: rather than converting canvases to world space and then
/// repairing the differences one by one, it never leaves the mode the UI was
/// authored for.
///
/// Nuclear Option 0.35 moved to Unity 6.3, where URP records its frame through
/// the Render Graph: the pass used to draw from <c>Execute</c> with
/// <c>ScriptableRenderContext.DrawUIOverlay</c>, which URP no longer calls (and
/// only compiles in URP's compatibility mode), so it is recorded as a raster
/// pass over the camera's colour target instead.
/// </summary>
internal class OverlayUiCapturePass : ScriptableRenderPass
{
    private sealed class PassData
    {
        public RendererListHandle OverlayUi;
    }

    public OverlayUiCapturePass()
    {
        profilingSampler = new ProfilingSampler(nameof(OverlayUiCapturePass));
        renderPassEvent = RenderPassEvent.AfterRendering;
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        var resourceData = frameData.Get<UniversalResourceData>();
        var cameraData = frameData.Get<UniversalCameraData>();
        if (!resourceData.activeColorTexture.IsValid()) return;

        using var builder = renderGraph.AddRasterRenderPass<PassData>(
            nameof(OverlayUiCapturePass), out var passData, profilingSampler);

        passData.OverlayUi = renderGraph.CreateUIOverlayRendererList(cameraData.camera);
        builder.UseRendererList(passData.OverlayUi);
        builder.SetRenderAttachment(resourceData.activeColorTexture, 0, AccessFlags.Write);
        builder.AllowPassCulling(false);
        builder.SetRenderFunc(static (PassData data, RasterGraphContext context) =>
            context.cmd.DrawRendererList(data.OverlayUi));
    }
}
