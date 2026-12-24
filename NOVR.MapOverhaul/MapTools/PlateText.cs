using System.Collections.Generic;
using NoMapOverhaul.Drawing;
using TMPro;
using UnityEngine;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// The text of every map label on a plate: waypoint numbers, bearings, and radii. One hidden TextMeshPro typesets each
/// label's text when it changes, and the glyphs it makes are copied into one <see cref="GlyphBatch"/> per font
/// material, rebuilt whenever the labels are placed. So a hundred labels are one graphic rather than a hundred: Unity
/// culls every graphic under the map's mask on every frame and updates every TextMeshPro, whether anything changed or
/// not. The typesetter sits at the labels' own scale, since TextMeshPro bakes the text's world scale into each glyph
/// for its SDF edge. Notes are typeset here too, and drawn with their rims by <see cref="NoteText"/>, over this text.
/// </summary>
internal sealed class PlateText
{
    private const AdditionalCanvasShaderChannels TextChannels =
        AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

    /// <summary>
    /// Every fallback font material a typeset has handed out, each holding one reference in TextMeshPro's count. The
    /// typesetter's sub-meshes count only the materials of its last text, and TextMeshPro destroys a fallback material
    /// nothing counts, while labels typeset earlier still draw with it. Never released, and shared by every layer the
    /// scenes make: there's one per fallback font.
    /// </summary>
    private static readonly HashSet<Material> Pinned = new();

    private readonly RectTransform _root;
    private readonly RectTransform _scale;
    private readonly TypesetterText _typesetter;
    private readonly List<GlyphBatch> _batches = new();

    /// <summary>The material <see cref="Batch"/> found last, since a label's glyphs nearly all come from the one font.</summary>
    private Material? _lastMaterial;
    private GlyphBatch? _lastBatch;

    /// <param name="labels">The label canvas; the batches go at its end, so put them after the plates.</param>
    public PlateText(RectTransform labels)
    {
        // TextMeshPro asks its canvas for these as it draws, and this one never draws. The glyphs' SDF scale is in TexCoord1.
        var canvas = labels.GetComponent<Canvas>();
        canvas.additionalShaderChannels |= TextChannels;
        if (canvas.rootCanvas != null)
        {
            canvas.rootCanvas.additionalShaderChannels |= TextChannels;
        }
        _root = NewRect("PlateText", labels);
        _scale = NewRect("Typesetter", labels);
        _typesetter = NewRect("Text", _scale).gameObject.AddComponent<TypesetterText>();
        _typesetter.enabled = false; // typesets with ignoreActiveState, never drawn, never culled
        _typesetter.raycastTarget = false;
        _typesetter.richText = false; // a note's typed tags stay as typed, as its own text did
        _typesetter.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        _typesetter.textWrappingMode = TextWrappingModes.NoWrap;
        _typesetter.overflowMode = TextOverflowModes.Overflow;
        _typesetter.alignment = TextAlignmentOptions.Center;
    }

    /// <summary>A typeset made nothing although TextMeshPro was awake: it found no canvas.</summary>
    private bool _skipped;

    /// <summary>
    /// TextMeshPro has woken and can typeset. It wakes with its object, so under a map made inactive, such as a hidden
    /// minimap, every typeset makes nothing until the map shows. After it skipped a typeset for want of a canvas, it can
    /// typeset again once it finds one.
    /// </summary>
    public bool Awake => _typesetter.textInfo != null && (!_skipped || _typesetter.GetComponentInParent<Canvas>() != null);

    /// <summary>
    /// Whether TextMeshPro found a canvas again since it skipped a typeset, so the labels it skipped can be typeset. Answers
    /// yes once per skip.
    /// </summary>
    public bool CanvasReturned()
    {
        if (!_skipped || !Awake)
        {
            return false;
        }

        _skipped = false;
        return true;
    }

    /// <summary>A label's text at the labels' scale of <paramref name="inverseScale"/>, in world units, for telling when it needs typesetting again.</summary>
    public float WorldScale(float inverseScale)
    {
        SetScale(inverseScale);
        return _typesetter.rectTransform.lossyScale.y;
    }

    /// <summary>
    /// Typesets <paramref name="text"/> as the label's text would be, centred on its middle, into
    /// <paramref name="glyphs"/>, and returns its natural size in the text's units.
    /// </summary>
    public Vector2 Typeset(string text, float size, TextMeshProUGUI? hudStyle, float inverseScale, Glyphs glyphs,
        bool includeNoteMetadata = true)
    {
        SetScale(inverseScale);
        if (hudStyle != null && _typesetter.font != hudStyle.font)
        {
            _typesetter.font = hudStyle.font;
            _typesetter.fontSharedMaterial = hudStyle.fontSharedMaterial;
            _typesetter.fontStyle = hudStyle.fontStyle;
        }

        _typesetter.text = NoteFont.Filter(text, _typesetter.font);
        _typesetter.fontSize = size;
        var typeset = TextTypesetting.TypesetNow(_typesetter);
        glyphs.Corners = 0;
        if (glyphs.Materials.Count > 0) glyphs.Materials.Clear();
        glyphs.Font = _typesetter.font;
        if (glyphs.MaterialIndices.Count > 0) glyphs.MaterialIndices.Clear();
        if (glyphs.Sprites.Count > 0) glyphs.Sprites.Clear();
        var ranges = glyphs.Ranges;
        ranges.Clear();
        glyphs.Version++;
        var info = _typesetter.textInfo;
        glyphs.Ready = typeset;
        if (!typeset)
        {
            // Not awake yet, or under a map gone inactive. No glyphs, so the label tries again next draw.
            _skipped |= info != null;
            return Vector2.zero;
        }

        var characters = info.characterInfo;
        var runMesh = -1;
        var runFirst = 0;
        var runCorners = 0;
        var visibleCorners = 0;
        for (var i = 0; i < info.characterCount; i++)
        {
            var character = characters[i];
            if (!character.isVisible)
            {
                continue;
            }

            // One mesh keeps consecutive glyphs together in its own vertices, so a run of them copies as it lies.
            if (runMesh != character.materialReferenceIndex || character.vertexIndex != runFirst + runCorners)
            {
                glyphs.Append(info, runMesh, runFirst, runCorners);
                runMesh = character.materialReferenceIndex;
                runFirst = character.vertexIndex;
                runCorners = 0;
            }

            runCorners += 4;
            var material = info.meshInfo[character.materialReferenceIndex].material;
            if (character.materialReferenceIndex > 0 && Pinned.Add(material))
            {
                TMP_MaterialManager.AddFallbackMaterialReference(material); // does nothing for a material that isn't a fallback
            }

            var last = ranges.Count - 1;
            var range = last >= 0 ? ranges[last] : default;
            if (last >= 0 && ReferenceEquals(range.Material, material) && range.Line == character.lineNumber)
            {
                ranges[last] = range.WithCount(range.Count + 4);
            }
            else
            {
                ranges.Add(new GlyphRange(material, character.lineNumber, visibleCorners, 4));
            }

            visibleCorners += 4;
            if (includeNoteMetadata)
            {
                glyphs.Materials.Add(material);
                glyphs.MaterialIndices.Add(character.materialReferenceIndex);
                glyphs.Sprites.Add(character.elementType == TMP_TextElementType.Sprite);
            }
        }

        glyphs.Append(info, runMesh, runFirst, runCorners);
        glyphs.ComputeRangeBounds();

        return _typesetter.MeasurePreferred();
    }

    public void Clear()
    {
        foreach (var batch in _batches)
        {
            batch.Clear();
        }
    }

    /// <summary>
    /// Adds a label's glyphs with their middle at <paramref name="center"/>, in the upright frame's icon units.
    /// <see cref="Apply"/> turns the root into the map's frame once for every batch.
    /// </summary>
    public void Add(Glyphs glyphs, Color32 color, int accentLine, Color32 accentColor, Vector2 center, float inverseScale)
    {
        var typeset = glyphs.Quads;
        var ranges = glyphs.Ranges;
        for (var i = 0; i < ranges.Count; i++)
        {
            var range = ranges[i];
            Batch(range.Material).Add(typeset, range.First, range.Count, range.Line == accentLine ? accentColor : color,
                center, inverseScale, range.Min, range.Max);
        }
    }

    public void Apply(Quaternion toMap)
    {
        if (!_root.localRotation.Equals(toMap)) // exact: != treats a turn under about 0.16 degrees as none
        {
            _root.localRotation = toMap;
        }

        foreach (var batch in _batches)
        {
            batch.Apply();
        }
    }

    private void SetScale(float inverseScale)
    {
        var scale = Vector3.one * inverseScale;
        if (_scale.localScale != scale)
        {
            _scale.localScale = scale;
        }
    }

    /// <summary>The batch for a font material: nearly always the HUD font's own, plus one per fallback font a label uses.</summary>
    private GlyphBatch Batch(Material material)
    {
        if (ReferenceEquals(material, _lastMaterial))
        {
            return _lastBatch!;
        }

        foreach (var batch in _batches)
        {
            if (ReferenceEquals(batch.material, material))
            {
                _lastMaterial = material;
                _lastBatch = batch;
                return batch;
            }
        }

        var created = NewRect("Glyphs", _root).gameObject.AddComponent<GlyphBatch>();
        created.raycastTarget = false;
        created.material = material;
        _batches.Add(created);
        _lastMaterial = material;
        _lastBatch = created;
        return created;
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    /// <summary>
    /// Exposes a single-pass preferred size read right after <see cref="TextTypesetting.TypesetNow"/>. TMP's
    /// <see cref="TMP_Text.preferredWidth"/> and <see cref="TMP_Text.preferredHeight"/> each re-parse the input string
    /// and run <see cref="TMP_Text.CalculatePreferredValues"/> independently even though word wrapping and auto-sizing
    /// are both off here and the text info was just built.
    /// </summary>
    private sealed class TypesetterText : TextMeshProUGUI
    {
        public Vector2 MeasurePreferred()
        {
            if (TMP_Settings.instance == null)
            {
                return Vector2.zero;
            }

            if (!m_isPreferredWidthDirty && !m_isPreferredHeightDirty)
            {
                return new Vector2(m_preferredWidth, m_preferredHeight);
            }

            var size = m_fontSize;
            m_minFontSize = m_fontSizeMin;
            m_maxFontSize = m_fontSizeMax;
            m_charWidthAdjDelta = 0f;
            m_IsAutoSizePointSizeSet = false;
            m_AutoSizeIterationCount = 0;
            var preferred = CalculatePreferredValues(ref size, k_LargePositiveVector2,
                isTextAutoSizingEnabled: false, textWrapMode: TextWrappingModes.NoWrap);
            m_preferredWidth = preferred.x;
            m_preferredHeight = preferred.y;
            m_isPreferredWidthDirty = false;
            m_isPreferredHeightDirty = false;
            return preferred;
        }
    }

    /// <summary>One label's typeset text: four vertices per glyph, and each glyph's font material.</summary>
    public sealed class Glyphs
    {
        private Vector3[] _positions = System.Array.Empty<Vector3>();
        private Vector3[] _normals = System.Array.Empty<Vector3>();
        private Vector4[] _tangents = System.Array.Empty<Vector4>();
        private Vector4[] _uvs0 = System.Array.Empty<Vector4>();
        private Vector2[] _uvs1 = System.Array.Empty<Vector2>();

        /// <summary>Corners the typeset wrote, four per visible glyph.</summary>
        internal int Corners { get; set; }

        /// <summary>These glyphs as a batch adds them, readable while <see cref="Corners"/> stays put.</summary>
        public GlyphBatch.Typeset Quads => new(_positions, _normals, _tangents, _uvs0, _uvs1, Corners, Version);

        /// <summary>
        /// Appends <paramref name="corners"/> corners from <paramref name="first"/> in <paramref name="mesh"/>'s vertices.
        /// Each channel lies together in the typesetter's mesh, so a run of corners is one copy.
        /// </summary>
        internal void Append(TMP_TextInfo info, int mesh, int first, int corners)
        {
            if (corners == 0)
            {
                return;
            }

            var end = Corners + corners;
            if (end > _positions.Length)
            {
                var room = Mathf.Max(end, _positions.Length * 2);
                System.Array.Resize(ref _positions, room);
                System.Array.Resize(ref _normals, room);
                System.Array.Resize(ref _tangents, room);
                System.Array.Resize(ref _uvs0, room);
                System.Array.Resize(ref _uvs1, room);
            }

            var meshInfo = info.meshInfo[mesh];
            System.Array.Copy(meshInfo.vertices, first, _positions, Corners, corners);
            System.Array.Copy(meshInfo.normals, first, _normals, Corners, corners);
            System.Array.Copy(meshInfo.tangents, first, _tangents, Corners, corners);
            System.Array.Copy(meshInfo.uvs0, first, _uvs0, Corners, corners);
            System.Array.Copy(meshInfo.uvs2, first, _uvs1, Corners, corners);
            Corners = end;
        }

        /// <summary>Precomputes local 2D bounds for each glyph range once at typeset time, avoiding per-vertex min/max in every placement pass.</summary>
        internal void ComputeRangeBounds()
        {
            var positions = _positions;
            for (var r = 0; r < Ranges.Count; r++)
            {
                var range = Ranges[r];
                var first = range.First;
                var end = first + range.Count;
                var p0 = positions[first];
                var minX = p0.x;
                var minY = p0.y;
                var maxX = p0.x;
                var maxY = p0.y;
                for (var i = first + 1; i < end; i++)
                {
                    var p = positions[i];
                    if (p.x < minX) minX = p.x;
                    if (p.y < minY) minY = p.y;
                    if (p.x > maxX) maxX = p.x;
                    if (p.y > maxY) maxY = p.y;
                }

                Ranges[r] = range.WithBounds(new Vector2(minX, minY), new Vector2(maxX, maxY));
            }
        }

        public List<Material> Materials { get; } = new();

        /// <summary>The HUD font the glyphs at material index 0 come from, for their rim's material (<see cref="Drawing.TextRimMaterial"/>).</summary>
        public TMP_FontAsset? Font { get; set; }

        /// <summary>Each glyph's place among the text's materials: 0 for the HUD font, then one per fallback font it used.</summary>
        public List<int> MaterialIndices { get; } = new();

        /// <summary>Each glyph is a sprite, such as an emoji from TextMeshPro's default sprite asset, which isn't tinted the text's colour.</summary>
        public List<bool> Sprites { get; } = new();

        /// <summary>Each glyph's line in its text, 0 for the first, for colouring one line apart from the rest.</summary>
        public List<GlyphRange> Ranges { get; } = new();

        /// <summary>Counts typesets, so a copy of these glyphs can tell it's stale.</summary>
        public int Version { get; set; }

        /// <summary>
        /// The typesetter had woken by the last typeset. Before that it makes nothing, so a label made under an
        /// inactive map, such as a hidden minimap, is typeset again on its next draw.
        /// </summary>
        public bool Ready { get; set; }
    }

    internal readonly struct GlyphRange
    {
        public readonly Material Material;
        public readonly int Line;
        public readonly int First;
        public readonly int Count;
        public readonly Vector2 Min;
        public readonly Vector2 Max;

        public GlyphRange(Material material, int line, int first, int count)
            : this(material, line, first, count, Vector2.zero, Vector2.zero)
        {
        }

        private GlyphRange(Material material, int line, int first, int count, Vector2 min, Vector2 max)
        {
            Material = material;
            Line = line;
            First = first;
            Count = count;
            Min = min;
            Max = max;
        }

        public GlyphRange WithCount(int count) => new(Material, Line, First, count, Min, Max);

        public GlyphRange WithBounds(Vector2 min, Vector2 max) => new(Material, Line, First, Count, min, max);
    }
}
