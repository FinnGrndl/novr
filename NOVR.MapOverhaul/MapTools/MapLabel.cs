using NoMapOverhaul.Drawing;
using NoMapOverhaul.Runways;
using TMPro;
using UnityEngine;
using FlatVector = System.Numerics.Vector2;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// One map label: the text, its plate for anything but a note, and a leader when the layout moved it off its
/// arrowhead. A shape's draw sets what it says (<see cref="Set"/>); the layer's placement pass then says where, and
/// adds it to the layer's meshes. The layout works in the frame the labels stand upright in, the screen's, which the
/// heading-up minimap turns against the map's, so a bearing's label sits past its arrowhead as it shows on screen. No
/// label is an object of its own: every label adds its plate and leader to the layer's one mesh of plates
/// (<see cref="AddPlate"/>) and its text, turned upright, to the layer's <see cref="PlateText"/>, or for a note with its
/// rim to the layer's <see cref="NoteText"/> (<see cref="AddText"/>).
/// </summary>
internal sealed class MapLabel
{
    /// <summary>The design's plate: #050E07 at 78%.</summary>
    private const float PlateRimOpacity = 0.55f;
    private const float LeaderOpacity = 0.7f;

    /// <summary>1 px and 1.5 px at 1440p, in icon units.</summary>
    private const float PlateRimWidth = 0.75f;

    private const float LeaderWidth = 1.125f;

    /// <summary>The glide path scale's sizes in ems: the plate's gap to its line, its tick lengths, and its caret and label.</summary>
    private const float GlideGap = 0.8f;

    private const float GlideTick = 0.25f;
    private const float GlideCentreTick = 0.45f;
    private const float GlideCaretGap = 0.3f;
    private const float GlideCaretWidth = 0.5f;
    private const float GlideLabelGap = 0.2f;

    /// <summary>How far the text's world scale may drift before it's typeset again for the glyphs' new SDF scale.</summary>
    internal const float RetypesetScaleChange = 0.01f;

    /// <summary>The design's plate: #050E07 at 78%, the rail's ground.</summary>
    private static readonly Color PlateColor = new(5f / 255f, 14f / 255f, 7f / 255f, 0.78f);

    private readonly PlateText _plateText;
    private readonly NoteText _noteText;
    private readonly PlateText.Glyphs _glyphs = new();
    private readonly PlateText.Glyphs _glideGlyphs = new();

    /// <summary>Made the first time this label is a note, so it covers the notes made before it.</summary>
    private NoteText.Note? _note;

    /// <summary>In the map's frame, in icon units, as the shape drew it. <see cref="Placement"/> gets it in the upright frame.</summary>
    private LabelAnchor _anchor;
    private string? _measuredText;
    private float _measuredSize = -1f;
    private Object? _measuredFont;
    private bool _measuredPlated;
    private float _typesetScale;
    private Vector2 _textSize;
    private FlatVector _plateHalf;
    private Color32 _color;
    private Color32 _rim;
    private int _accentLine = -1;
    private Color32 _accentColor;
    private bool _plated;
    private string? _glideText;
    private Vector2 _glideSize;
    private float _caret;

    public MapLabel(PlateText plateText, NoteText noteText)
    {
        _plateText = plateText;
        _noteText = noteText;
    }

    /// <summary>What the layout reads and writes, in icon units, in the upright frame (see <see cref="TurnUpright"/>).</summary>
    public PlacedLabel Placement { get; } = new();

    /// <summary>
    /// The label's text and look, and its anchor in icon units. Measures and typesets the text only when it changes, or
    /// when <paramref name="scale"/>, the text's world scale, has moved far enough for its glyphs' SDF edge to blur.
    /// Says whether its text or size changed, so the labels need laying out again, or only where it hangs or its colour,
    /// so it keeps its slot and only its plate and text move.
    /// </summary>
    public LabelChange Set(LabelAnchor anchor, string text, float size, Color32 color, int accentLine, Color32 accentColor, Color32 rim,
        TextMeshProUGUI? hudStyle, float inverseScale, float scale, GlideScale? glide = null)
    {
        _plated = !LabelLayout.IsNote(anchor.Kind);
        var font = hudStyle != null ? hudStyle.font : null;
        var changed = !ReferenceEquals(text, _measuredText) || size != _measuredSize || !ReferenceEquals(font, _measuredFont) ||
                      _plated != _measuredPlated;
        var caret = glide?.Caret ?? 0f;
        var moved = !anchor.Equals(_anchor) || !Same(color, _color) || !Same(rim, _rim) || caret != _caret || accentLine != _accentLine ||
                    !Same(accentColor, _accentColor);
        if (!_plated)
        {
            _note ??= _noteText.NewNote();
        }

        if (changed || Mathf.Abs(scale - _typesetScale) > RetypesetScaleChange * Mathf.Abs(_typesetScale))
        {
            _textSize = _plateText.Typeset(text, size, hudStyle, inverseScale, _glyphs, includeNoteMetadata: !_plated);
            _typesetScale = scale;
            // TextMeshPro generates nothing before its Awake, which waits for an inactive parent; the next call tries again.
            _measuredText = text.Length == 0 || _glyphs.Ready ? text : null;
            changed = true;
            _glideText = null;
        }

        var glideText = _plated ? glide?.Text : null;
        if (!ReferenceEquals(glideText, _glideText))
        {
            _glideSize = glideText == null
                ? Vector2.zero
                : _plateText.Typeset(glideText, size, hudStyle, inverseScale, _glideGlyphs, includeNoteMetadata: false);
            _glideText = glideText == null || _glideGlyphs.Ready ? glideText : null;
            changed = true;
        }

        _measuredSize = size;
        _measuredFont = font;
        _measuredPlated = _plated;
        _color = color;
        _rim = rim;
        _accentLine = accentLine;
        _accentColor = accentColor;
        _anchor = anchor;
        _caret = caret;
        Placement.Text = text;
        _plateHalf = LabelLayout.HalfSize(anchor.Kind, new FlatVector(_textSize.x, _textSize.y), size);
        Placement.HalfSize = new FlatVector(_plateHalf.X + GlideWidth * 0.5f,
            _glideText == null ? _plateHalf.Y : Mathf.Max(_plateHalf.Y, GlideReach + _glideSize.y * 0.5f));
        return changed ? LabelChange.Changed : moved ? LabelChange.Moved : LabelChange.None;
    }

    /// <summary>Hands the layout the anchor turned by the angle with this cosine and sine, from the map's frame into the upright one.</summary>
    public void TurnUpright(float cos, float sin) => Placement.Anchor = _anchor.Turned(cos, sin);

    /// <summary>
    /// Adds this label's leader and plate, the leader first since it ends under the plate, in the label canvas's space,
    /// the map's frame. <paramref name="across"/> and <paramref name="up"/> are the upright frame's basis vectors in it.
    /// </summary>
    public void AddPlate(FeatheredRectBatch plates, Vector2 across, Vector2 up, float inverseScale)
    {
        if (!_plated && !Placement.Leader)
        {
            return;
        }

        Vector2 At(FlatVector point) => (across * point.X + up * point.Y) * inverseScale;

        if (Placement.Leader)
        {
            var leaderTo = Placement.LeaderTo;
            var leaderFrom = Placement.LeaderFrom;
            if (_glideText != null)
            {
                leaderTo = LabelBox.Around(PlateCenter, _plateHalf).Nearest(Placement.Anchor.Point);
                var toward = leaderTo - Placement.Anchor.Point;
                var length = toward.Length();
                var start = Placement.Anchor.Kind == LabelKind.Track ? MapCanvasMetrics.TrackRingRadius : LabelLayout.LeaderStart;
                leaderFrom = length > start ? Placement.Anchor.Point + toward * (start / length) : Placement.Anchor.Point;
            }

            plates.AddLine(At(leaderFrom), At(leaderTo), LeaderWidth * 0.5f * inverseScale, Faded(_color, LeaderOpacity),
                EdgeProfile.AntiAliasWidth * inverseScale);
        }

        if (_plated)
        {
            plates.Add(At(PlateCenter), across, ToUnity(_plateHalf) * inverseScale, PlateColor, PlateRimWidth * inverseScale,
                Faded(_color, PlateRimOpacity), EdgeProfile.AntiAliasWidth * inverseScale);
        }

        if (_glideText != null)
        {
            // The scale: a line with end caps and quarter ticks, a centre tick, and a triangle caret at the deviation.
            var feather = EdgeProfile.AntiAliasWidth * inverseScale;
            var x = GlideLineX;
            var mid = PlateCenter.Y;
            var reach = GlideReach;
            var em = _measuredSize;
            var halfWidth = LeaderWidth * 0.5f * inverseScale;
            var lineColor = Faded(_color, LeaderOpacity);
            plates.AddLine(At(new FlatVector(x, mid - reach)), At(new FlatVector(x, mid + reach)), halfWidth, lineColor, feather);
            var tick = GlideTick * em;
            plates.AddLine(At(new FlatVector(x - tick, mid + reach)), At(new FlatVector(x + tick, mid + reach)), halfWidth, lineColor, feather);
            plates.AddLine(At(new FlatVector(x - tick, mid + reach * 0.5f)), At(new FlatVector(x + tick, mid + reach * 0.5f)), halfWidth, lineColor, feather);
            plates.AddLine(At(new FlatVector(x - tick, mid - reach * 0.5f)), At(new FlatVector(x + tick, mid - reach * 0.5f)), halfWidth, lineColor, feather);
            plates.AddLine(At(new FlatVector(x - tick, mid - reach)), At(new FlatVector(x + tick, mid - reach)), halfWidth, lineColor, feather);

            var centreTick = GlideCentreTick * em;
            plates.AddLine(At(new FlatVector(x - centreTick, mid)), At(new FlatVector(x + centreTick, mid)), halfWidth, lineColor, feather);
            var caretY = mid + _caret * reach;
            var tip = x + GlideCaretGap * em;
            var baseX = tip + GlideCaretWidth * em;
            var halfHeight = 0.3f * em;
            var stripHalf = halfHeight / 6f * 1.15f * inverseScale;
            for (var k = 0; k < 6; k++)
            {
                var dy = -halfHeight + (k + 0.5f) * (2f * halfHeight / 6f);
                var width = GlideCaretWidth * em * (1f - Mathf.Abs(dy) / halfHeight);
                plates.AddLine(At(new FlatVector(baseX - width, caretY + dy)), At(new FlatVector(baseX, caretY + dy)), stripHalf, _color, feather);
            }
        }
    }

    /// <summary>How far the scale reaches right of the plate: none without one.</summary>
    private float GlideWidth => _glideText == null ? 0f : (GlideGap + GlideCaretGap + GlideCaretWidth + GlideLabelGap) * _measuredSize + _glideSize.x;

    /// <summary>The plate's centre, in the upright frame: the layout centre less half the scale's reach.</summary>
    private FlatVector PlateCenter => Placement.Center - new FlatVector(GlideWidth * 0.5f, 0f);

    /// <summary>The scale's line, in the upright frame: a gap right of the plate's right edge.</summary>
    private float GlideLineX => PlateCenter.X + _plateHalf.X + GlideGap * _measuredSize;

    /// <summary>Half the line's height: as tall as the block's text lines.</summary>
    private float GlideReach => _textSize.y * 0.5f;

    /// <summary>
    /// Adds the label's text, centred where the layout put it: a plated label's to the layer's text mesh, a note's
    /// to the layer's notes. Both roots turn the upright frame into the map's once per placement pass.
    /// </summary>
    public void AddText(float inverseScale)
    {
        if (_plated)
        {
            _plateText.Add(_glyphs, _color, _accentLine, _accentColor, ToUnity(PlateCenter), inverseScale);
            if (_glideText != null)
            {
                var label = new Vector2(GlideLineX + (GlideCaretGap + GlideCaretWidth + GlideLabelGap) * _measuredSize + _glideSize.x * 0.5f,
                    PlateCenter.Y + _caret * GlideReach);
                _plateText.Add(_glideGlyphs, _color, -1, _color, label, inverseScale);
            }
        }
        else
        {
            _noteText.Add(_note!, _glyphs, _color, _rim, ToUnity(Placement.Center));
        }
    }

    private static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

    private static Color32 Faded(Color32 color, float opacity) => new(color.r, color.g, color.b, (byte)(color.a * opacity));

    private static Vector2 ToUnity(FlatVector vector) => new(vector.X, vector.Y);
}

/// <summary>What a label's latest draw changed: nothing, only where it hangs or its colour, or its text or size.</summary>
internal enum LabelChange
{
    None,
    Moved,
    Changed,
}
