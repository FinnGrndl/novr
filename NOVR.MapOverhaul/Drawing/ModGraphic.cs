using NoMapOverhaul.Diagnostics;
using UnityEngine.UI;

namespace NoMapOverhaul.Drawing;

/// <summary>
/// The base of every mesh the mod builds itself. Unity rebuilds a graphic's mesh in its canvas update, outside the
/// mod's frame, so this times each rebuild for the perf test's Meshes column. TextMeshPro's own rebuilds aren't in it.
/// </summary>
internal abstract class ModGraphic : MaskableGraphic
{
    protected override void UpdateGeometry()
    {
        var start = ModTimings.Start();
        ModActivity.MeshRebuilds++;
        base.UpdateGeometry();
        ModTimings.Stop(ModSection.MeshRebuilds, start);
    }

    /// <summary>
    /// Fits the rect around the mesh, writing only what changed: Unity counts any transform write as a change that
    /// re-batches the canvas, even one that sets the same value.
    /// </summary>
    protected void FitRect(UnityEngine.Vector2 center, UnityEngine.Vector2 size)
    {
        var rect = rectTransform;
        if ((UnityEngine.Vector2)rect.localPosition != center)
        {
            rect.localPosition = center;
        }

        if (rect.sizeDelta != size)
        {
            rect.sizeDelta = size;
        }
    }

    /// <summary>
    /// Fits the rect around [<paramref name="min"/>, <paramref name="max"/>] while keeping localPosition at zero,
    /// so mesh vertices stay in the parent's frame without subtracting an origin from every vertex.
    /// </summary>
    protected void FitRectAtOrigin(UnityEngine.Vector2 min, UnityEngine.Vector2 max)
    {
        var size = new UnityEngine.Vector2(
            UnityEngine.Mathf.Max(max.x - min.x, 1e-3f),
            UnityEngine.Mathf.Max(max.y - min.y, 1e-3f));
        var pivot = new UnityEngine.Vector2(-min.x / size.x, -min.y / size.y);
        var rect = rectTransform;
        if (rect.sizeDelta != size)
        {
            rect.sizeDelta = size;
        }

        if (rect.pivot != pivot)
        {
            rect.pivot = pivot;
        }
    }
}
