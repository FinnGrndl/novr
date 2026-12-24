using System;
using System.Collections.Generic;
using NoMapOverhaul.Diagnostics;
using UnityEngine;
using UnityEngine.UI;

namespace NoMapOverhaul.Drawing;

/// <summary>
/// Glyph quads copied out of TextMeshPro, from any number of texts, as one mesh in one font material: one graphic for
/// Unity to cull and batch instead of one per text. Quads come four vertices at a time in TextMeshPro's order, in the
/// parent's space. <see cref="Apply"/> fits the rect around them using the pivot so localPosition stays at zero, since
/// a RectMask2D culls a graphic by its rect. Each quad is kept with the text and colour it came from, so a pass that
/// adds the same texts in the same order, at the same versions and colours, writes their positions alone and leaves the
/// colours, normals, tangents and texture coordinates the mesh already holds. That takes a mesh of the batch's own,
/// since a shared one would be holding another batch's. A label is placed again on every map refresh and its text is
/// typeset again only when its words change, so most passes move text and rebuild nothing else.
/// </summary>
internal sealed class GlyphBatch : ModGraphic
{
    /// <summary>16-bit indices reach 65535 vertices; past that the canvas update would fail, where nothing catches it.</summary>
    private const int MaxVertices = 64000;

    /// <summary>Shared quad index table (0,1,2, 2,3,0 per quad), grown lazily up to the largest batch seen.</summary>
    private static ushort[] _quadIndices = Array.Empty<ushort>();

    private readonly List<(Typeset Typeset, Color32 Color, int First, int Count)> _runs = new();

    /// <summary>The texts, colours and quad counts the mesh's colours, normals, tangents and texture coordinates were built from.</summary>
    private readonly List<(Typeset Typeset, Color32 Color, int First, int Count)> _built = new();

    private Vector3[] _positions = Array.Empty<Vector3>();
    private Color32[] _colors = Array.Empty<Color32>();
    private Vector4[] _uv0 = Array.Empty<Vector4>();
    private Vector2[] _uv1 = Array.Empty<Vector2>();
    private Vector3[] _normals = Array.Empty<Vector3>();
    private Vector4[] _tangents = Array.Empty<Vector4>();
    private int _vertexCount;
    private Mesh? _mesh;
    private Vector2 _min;
    private Vector2 _max;
    private bool _wasEmpty = true;

    /// <summary>Vertices the channels above were built for, which the mesh holds in step with its vertices.</summary>
    private int _builtVertices;

    /// <summary>This pass added whole quads with their own channels (<see cref="AddRange"/>), so those are already current.</summary>
    private bool _channelsFresh;

    public override Texture mainTexture =>
        m_Material != null && m_Material.mainTexture != null ? m_Material.mainTexture : s_WhiteTexture;

    public void Clear()
    {
        _runs.Clear();
        _vertexCount = 0;
        _channelsFresh = false;
    }

    /// <summary>
    /// A range of glyphs in one colour, placed in the batch's upright frame and clipped to the quads that still fit.
    /// </summary>
    public void Add(in Typeset glyphs, int first, int count, Color32 color, Vector2 center, float inverseScale,
        Vector2 localMin, Vector2 localMax)
    {
        var clipped = Mathf.Min(count, MaxVertices - _vertexCount);
        if (clipped <= 0)
        {
            return;
        }

        _runs.Add((glyphs, color, first, clipped));
        var start = _vertexCount;
        var end = start + clipped;
        EnsurePositions(end);

        var src = glyphs.Positions;
        var dst = _positions;
        var cx = center.x;
        var cy = center.y;
        for (var i = 0; i < clipped; i++)
        {
            var point = src[first + i];
            dst[start + i] = new Vector3((cx + point.x) * inverseScale, (cy + point.y) * inverseScale, point.z * inverseScale);
        }

        if (clipped == count)
        {
            var min = new Vector2((cx + localMin.x) * inverseScale, (cy + localMin.y) * inverseScale);
            var max = new Vector2((cx + localMax.x) * inverseScale, (cy + localMax.y) * inverseScale);
            IncludeBounds(start == 0, min, max);
        }
        else
        {
            var firstPos = dst[start];
            var min = new Vector2(firstPos.x, firstPos.y);
            var max = min;
            for (var i = start + 1; i < end; i++)
            {
                var pos = dst[i];
                if (pos.x < min.x) min.x = pos.x;
                if (pos.y < min.y) min.y = pos.y;
                if (pos.x > max.x) max.x = pos.x;
                if (pos.y > max.y) max.y = pos.y;
            }

            IncludeBounds(start == 0, min, max);
        }

        _vertexCount = end;
    }

    /// <summary>Whole quads already made, <paramref name="count"/> vertices from <paramref name="first"/>, lying within <paramref name="min"/> and <paramref name="max"/>.</summary>
    public void AddRange(List<UIVertex> source, int first, int count, Vector2 min, Vector2 max)
    {
        var clipped = Mathf.Min(count, MaxVertices - _vertexCount);
        if (clipped <= 0)
        {
            return;
        }

        var start = _vertexCount;
        var end = start + clipped;
        EnsurePositions(end);
        EnsureChannels(end);
        IncludeBounds(start == 0, min, max);

        _channelsFresh = true;
        var positions = _positions;
        var colors = _colors;
        var uv0 = _uv0;
        var uv1 = _uv1;
        var normals = _normals;
        var tangents = _tangents;
        for (var i = 0; i < clipped; i++)
        {
            var vertex = source[first + i];
            var dst = start + i;
            positions[dst] = vertex.position;
            colors[dst] = vertex.color;
            uv0[dst] = vertex.uv0;
            uv1[dst] = vertex.uv1;
            normals[dst] = vertex.normal;
            tangents[dst] = vertex.tangent;
        }

        _vertexCount = end;
    }

    /// <summary>Fits the rect around the vertices without shifting them, and queues the mesh rebuild. Skips the rebuild when empty and still empty.</summary>
    public void Apply()
    {
        var empty = _vertexCount == 0;
        if (empty && _wasEmpty)
        {
            return;
        }

        _wasEmpty = empty;
        if (!empty)
        {
            FitRectAtOrigin(_min, _max);
        }

        SetVerticesDirty();
    }

    /// <summary>
    /// The mesh handed to the canvas, filled straight from these arrays with the channels TextMeshPro fills for its own
    /// text: <see cref="VertexHelper"/> would also write and upload two texture coordinates the SDF shader never reads.
    /// Channels the pass didn't change stay on the mesh, so it isn't cleared for a pass that only moved text.
    /// </summary>
    protected override void UpdateGeometry()
    {
        var start = ModTimings.Start();
        if (_mesh == null)
        {
            _mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            _mesh.MarkDynamic();
        }

        if (_vertexCount == 0)
        {
            _mesh.Clear();
            _built.Clear();
            _builtVertices = 0;
            canvasRenderer.SetMesh(_mesh);
            ModTimings.Stop(ModSection.MeshRebuilds, start);
            return;
        }

        if (!_channelsFresh && Changed())
        {
            BuildChannels();
            _channelsFresh = true;
        }

        if (_channelsFresh)
        {
            _mesh.Clear();
        }

        _mesh.SetVertices(_positions, 0, _vertexCount);
        if (_channelsFresh)
        {
            _mesh.SetColors(_colors, 0, _vertexCount);
            _mesh.SetUVs(0, _uv0, 0, _vertexCount);
            _mesh.SetUVs(1, _uv1, 0, _vertexCount);
            _mesh.SetNormals(_normals, 0, _vertexCount);
            _mesh.SetTangents(_tangents, 0, _vertexCount);
            var indexCount = (_vertexCount / 4) * 6;
            _mesh.SetTriangles(EnsureQuadIndices(indexCount), 0, indexCount, 0, false);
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

    /// <summary>Unused: <see cref="UpdateGeometry"/> builds the mesh without a <see cref="VertexHelper"/>.</summary>
    protected override void OnPopulateMesh(VertexHelper vh) => vh.Clear();

    private void IncludeBounds(bool first, Vector2 min, Vector2 max)
    {
        if (first)
        {
            _min = min;
            _max = max;
        }
        else
        {
            if (min.x < _min.x) _min.x = min.x;
            if (min.y < _min.y) _min.y = min.y;
            if (max.x > _max.x) _max.x = max.x;
            if (max.y > _max.y) _max.y = max.y;
        }
    }

    private void EnsurePositions(int required)
    {
        if (required <= _positions.Length)
        {
            return;
        }

        var size = Mathf.Max(required, _positions.Length == 0 ? 256 : _positions.Length * 2);
        Array.Resize(ref _positions, size);
    }

    private void EnsureChannels(int required)
    {
        if (required <= _colors.Length)
        {
            return;
        }

        var size = Mathf.Max(required, _colors.Length == 0 ? 256 : _colors.Length * 2);
        Array.Resize(ref _colors, size);
        Array.Resize(ref _uv0, size);
        Array.Resize(ref _uv1, size);
        Array.Resize(ref _normals, size);
        Array.Resize(ref _tangents, size);
    }

    private static ushort[] EnsureQuadIndices(int required)
    {
        if (required <= _quadIndices.Length)
        {
            return _quadIndices;
        }

        var quads = Math.Max((required + 5) / 6, _quadIndices.Length == 0 ? 64 : (_quadIndices.Length / 6) * 2);
        var grown = new ushort[quads * 6];
        var oldQuads = _quadIndices.Length / 6;
        if (oldQuads > 0)
        {
            Array.Copy(_quadIndices, grown, oldQuads * 6);
        }

        for (var q = oldQuads; q < quads; q++)
        {
            var v = (ushort)(q * 4);
            var i = q * 6;
            grown[i] = v;
            grown[i + 1] = (ushort)(v + 1);
            grown[i + 2] = (ushort)(v + 2);
            grown[i + 3] = (ushort)(v + 2);
            grown[i + 4] = (ushort)(v + 3);
            grown[i + 5] = v;
        }

        _quadIndices = grown;
        return grown;
    }

    /// <summary>Whether this pass's runs are the texts the mesh's colours, normals, tangents and texture coordinates hold.</summary>
    private bool Changed()
    {
        if (_vertexCount == 0 || _built.Count != _runs.Count || _builtVertices != _vertexCount)
        {
            return true; // an emptied batch clears its channels, since none belong to a mesh of no vertices
        }

        for (var i = 0; i < _runs.Count; i++)
        {
            var run = _runs[i];
            var built = _built[i];
            if (!run.Typeset.Same(built.Typeset) || !Same(run.Color, built.Color) || run.First != built.First || run.Count != built.Count)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The channels the mesh keeps between passes, from the quads this pass added.</summary>
    private void BuildChannels()
    {
        EnsureChannels(_vertexCount);
        _built.Clear();
        var offset = 0;
        for (var r = 0; r < _runs.Count; r++)
        {
            var run = _runs[r];
            var glyphs = run.Typeset;
            var count = run.Count;
            Array.Fill(_colors, run.Color, offset, count);
            Array.Copy(glyphs.Uvs0, run.First, _uv0, offset, count);
            Array.Copy(glyphs.Uvs1, run.First, _uv1, offset, count);
            Array.Copy(glyphs.Normals, run.First, _normals, offset, count);
            Array.Copy(glyphs.Tangents, run.First, _tangents, offset, count);
            offset += count;
        }

        _built.AddRange(_runs);
        _builtVertices = _vertexCount;
    }

    private static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

    /// <summary>
    /// One text's glyphs as typeset, in the text's own frame, corner by corner with each channel as the typesetter's
    /// mesh holds it, and the version that tells a new typeset from the one before.
    /// </summary>
    internal readonly struct Typeset
    {
        public readonly Vector3[] Positions;
        public readonly Vector3[] Normals;
        public readonly Vector4[] Tangents;
        public readonly Vector4[] Uvs0;
        public readonly Vector2[] Uvs1;
        public readonly int Corners;
        public readonly int Version;

        public Typeset(Vector3[] positions, Vector3[] normals, Vector4[] tangents, Vector4[] uvs0, Vector2[] uvs1, int corners, int version)
        {
            Positions = positions;
            Normals = normals;
            Tangents = tangents;
            Uvs0 = uvs0;
            Uvs1 = uvs1;
            Corners = corners;
            Version = version;
        }

        public bool Same(in Typeset other) =>
            ReferenceEquals(Positions, other.Positions) && Version == other.Version;
    }
}
