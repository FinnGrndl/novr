using System.Collections.Generic;
using NoMapOverhaul.Diagnostics;
using UnityEngine;
using UnityEngine.UI;

namespace NoMapOverhaul.Drawing;

/// <summary>
/// Any number of <see cref="FeatheredRect"/> rectangles, each at its own place and angle, as one mesh: one graphic for
/// Unity to cull and batch instead of one per rectangle. Positions are in the parent's space. <see cref="Apply"/> fits
/// this graphic's rect around them, since a RectMask2D culls a graphic by its rect.
/// </summary>
internal sealed class FeatheredRectBatch : ModGraphic
{
    /// <summary>
    /// The shared mesh's 16-bit indices reach 65535 vertices; past that the canvas update would fail, where nothing
    /// catches it. A rimmed label plate
    /// is 16 vertices, so rectangles past about 4,000 plates are dropped instead.
    /// </summary>
    private const int MaxVertices = 64000;

    private readonly List<Item> _items = new();
    private readonly (float Offset, Color32 Color)[] _profile = new (float, Color32)[EdgeProfile.MaxRings];

    /// <summary>Each written chunk's ring count this pass, and the ones <see cref="_indices"/> was built for.</summary>
    private readonly List<int> _chunks = new();
    private readonly List<int> _builtChunks = new();
    private Vector2 _min;
    private Vector2 _max;
    private bool _wasEmpty = true;

    /// <summary>
    /// Draws every rim first and every fill over them, so rims that touch, as on the chords of a curve, join under the
    /// fills instead of cutting across them. A fill over an opaque rim is drawn opaque, already blended with the rim, so
    /// it doesn't build up where two fills meet.
    /// </summary>
    public bool RimsUnder { get; set; }

    public void Clear() => _items.Clear();

    /// <param name="across">A unit vector along the rectangle's width.</param>
    public void Add(Vector2 center, Vector2 across, Vector2 half, Color32 fill, float rimWidth, Color32 rim, float feather)
    {
        var reach = new Vector2(Mathf.Abs(across.x) * half.x + Mathf.Abs(across.y) * half.y,
            Mathf.Abs(across.y) * half.x + Mathf.Abs(across.x) * half.y) + Vector2.one * (rimWidth + feather);
        if (_items.Count == 0)
        {
            _min = center - reach;
            _max = center + reach;
        }
        else
        {
            _min = Vector2.Min(_min, center - reach);
            _max = Vector2.Max(_max, center + reach);
        }

        _items.Add(new Item(center, across, half, fill, rimWidth, rim, feather));
    }

    /// <summary>A line as a thin rectangle, faded at its ends as at its sides.</summary>
    public void AddLine(Vector2 from, Vector2 to, float halfWidth, Color32 color, float feather)
    {
        var along = to - from;
        var length = along.magnitude;
        if (length > 1e-5f)
        {
            Add((from + to) * 0.5f, along / length, new Vector2(length * 0.5f, halfWidth), color, 0f, color, feather);
        }
    }

    /// <summary>Fits the rect and queues the mesh rebuild. Skips the rebuild when the batch was empty and still is.</summary>
    public void Apply()
    {
        var empty = _items.Count == 0;
        if (empty && _wasEmpty)
        {
            return;
        }

        _wasEmpty = empty;
        if (!empty)
        {
            FitRect((_min + _max) * 0.5f, _max - _min);
        }

        SetVerticesDirty();
    }

    /// <summary>
    /// The mesh handed to the canvas, filled straight from these lists: <see cref="VertexHelper"/> would write and upload
    /// eight channels per vertex where a rectangle needs two, positions and colours. Keeping a mesh per batch lets passes
    /// with the same ring counts update positions and colours in place without clearing and re-uploading the index buffer.
    /// </summary>
    private static readonly List<Vector3> Vertices = new();
    private static readonly List<Color32> VertexColors = new();

    /// <summary>This batch's own mesh and indices, kept between passes that don't change their ring layout.</summary>
    private Mesh? _mesh;
    private readonly List<int> _indices = new();

    protected override void UpdateGeometry()
    {
        var start = ModTimings.Start();
        if (_mesh == null)
        {
            _mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            _mesh.MarkDynamic();
        }

        if (_items.Count == 0)
        {
            _mesh.Clear();
            _builtChunks.Clear();
            canvasRenderer.SetMesh(_mesh);
            ModTimings.Stop(ModSection.MeshRebuilds, start);
            return;
        }

        Vertices.Clear();
        VertexColors.Clear();
        _chunks.Clear();
        var origin = (Vector2)rectTransform.localPosition;
        if (RimsUnder)
        {
            foreach (var item in _items)
            {
                if (item.RimWidth > 0f && item.Rim.a > 0)
                {
                    Add(item.Center - origin, item.Across, item.Half + Vector2.one * item.RimWidth, item.Rim, 0f, item.Feather);
                }
            }
        }

        foreach (var item in _items)
        {
            if (!RimsUnder)
            {
                Add(item.Center - origin, item.Across, item.Half, item.Fill, item.RimWidth, item.Feather, item.Rim);
                continue;
            }

            var fill = item.Fill;
            if (item.RimWidth > 0f && item.Rim.a == 255)
            {
                fill = Color32.Lerp(item.Rim, item.Fill, item.Fill.a / 255f);
                fill.a = 255;
            }

            Add(item.Center - origin, item.Across, item.Half, fill, 0f, item.Feather);
        }

        var topologyChanged = _mesh.vertexCount != Vertices.Count;
        if (ChunksChanged())
        {
            _indices.Clear();
            var first = 0;
            for (var chunk = 0; chunk < _builtChunks.Count; chunk++)
            {
                FeatheredRect.AddIndices(_indices, first, _builtChunks[chunk]);
                first += _builtChunks[chunk] * 4;
            }

            topologyChanged = true;
        }

        if (topologyChanged)
        {
            _mesh.Clear();
        }

        _mesh.SetVertices(Vertices);
        _mesh.SetColors(VertexColors);
        if (topologyChanged)
        {
            _mesh.SetTriangles(_indices, 0, false);
        }

        canvasRenderer.SetMesh(_mesh);
        ModTimings.Stop(ModSection.MeshRebuilds, start);
    }

    protected override void OnDestroy()
    {
        if (_mesh != null)
        {
            Destroy(_mesh);
        }

        base.OnDestroy();
    }

    /// <summary>Writes one rectangle into the mesh lists, unless it would pass <see cref="MaxVertices"/>.</summary>
    private void Add(Vector2 center, Vector2 across, Vector2 half, Color32 fill, float rimWidth, float feather, Color32 rim = default)
    {
        var rings = EdgeProfile.Write(_profile, fill, rimWidth, rim, feather);
        if (Vertices.Count + rings * 4 <= MaxVertices)
        {
            _chunks.Add(rings);
            FeatheredRect.AddVertices(Vertices, VertexColors, center, across, half, _profile, rings);
        }
    }

    /// <summary>
    /// Whether this pass wrote a different sequence of ring counts from the one <see cref="_indices"/> holds, which is all
    /// the indices depend on: each chunk fans out the same way whatever its rectangles' places, angles and colours.
    /// </summary>
    private bool ChunksChanged()
    {
        if (_chunks.Count != _builtChunks.Count)
        {
            KeepChunks();
            return true;
        }

        for (var i = 0; i < _chunks.Count; i++)
        {
            if (_chunks[i] != _builtChunks[i])
            {
                KeepChunks();
                return true;
            }
        }

        return false;
    }

    private void KeepChunks()
    {
        _builtChunks.Clear();
        _builtChunks.AddRange(_chunks);
    }

    /// <summary>Unused: <see cref="UpdateGeometry"/> builds the mesh without a <see cref="VertexHelper"/>.</summary>
    protected override void OnPopulateMesh(VertexHelper vh) => vh.Clear();

    private readonly struct Item
    {
        public Item(Vector2 center, Vector2 across, Vector2 half, Color32 fill, float rimWidth, Color32 rim, float feather)
        {
            Center = center;
            Across = across;
            Half = half;
            Fill = fill;
            RimWidth = rimWidth;
            Rim = rim;
            Feather = feather;
        }

        public Vector2 Center { get; }
        public Vector2 Across { get; }
        public Vector2 Half { get; }
        public Color32 Fill { get; }
        public float RimWidth { get; }
        public Color32 Rim { get; }
        public float Feather { get; }
    }
}
