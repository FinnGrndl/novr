using TMPro;
using UnityEngine;

namespace NoMapOverhaul.Drawing;

/// <summary>
/// Map text in the HUD label's font with a one-unit dark rim, so small, faint text stays readable over bright map
/// linework. The rim is a <see cref="TextRim"/>, the face's glyphs copied in rings around it in one mesh, so a label
/// is two graphics rather than nine. TMP's own SDF outline can't do it: the HUD font's atlas leaves too little padding
/// around each glyph, so an outline wide enough to see draws every glyph's quad as a box, and a narrower one eats into
/// the thin font. The container is scaled by the inverse map scale rather than resizing the text, so zooming
/// regenerates no meshes.
/// </summary>
internal sealed class OutlinedText
{
    /// <summary>How far the text's world scale may drift before the rim is copied again for the face's new SDF scale.</summary>
    private const float RebakeScaleChange = 0.01f;

    private readonly TextRim _rim;
    private readonly TextMeshProUGUI _face;
    private Vector2 _offset;
    private bool _rimmed = true;
    private string? _bakedText;
    private float _bakedSize;
    private Color _bakedRim;
    private float _bakedRimWidth;
    private Object? _bakedFont;
    private float _bakedScale;

    /// <summary>The vertex data the font's SDF shader reads past position, colour and UV: the glyphs' SDF scale is in TexCoord1.</summary>
    private const AdditionalCanvasShaderChannels TextChannels =
        AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

    /// <summary>Children draw after their parent, so the rim and the face are siblings under an empty container, face last.</summary>
    public OutlinedText(string name, Transform parent, Vector2 pivot, TextAlignmentOptions alignment)
    {
        // TextMeshPro asks its own canvas for these as it draws, but the rim is a plain graphic, and a canvas without them
        // strips TexCoord1 from its mesh: with no SDF scale, the shader draws each glyph's whole quad as a faint box.
        if (parent.GetComponentInParent<Canvas>() is { } canvas)
        {
            canvas.additionalShaderChannels |= TextChannels;
            if (canvas.rootCanvas != null)
            {
                canvas.rootCanvas.additionalShaderChannels |= TextChannels;
            }
        }

        Rect = NewRect(name, parent);
        _rim = NewRect("Rim", Rect).gameObject.AddComponent<TextRim>();
        _rim.raycastTarget = false;
        _face = NewRect("Text", Rect).gameObject.AddComponent<TextMeshProUGUI>();
        _face.richText = false;
        _face.rectTransform.pivot = pivot;
        _face.raycastTarget = false;
        _face.textWrappingMode = TextWrappingModes.NoWrap;
        _face.overflowMode = TextOverflowModes.Overflow;
        _face.alignment = alignment;
    }

    public RectTransform Rect { get; }

    public bool Visible
    {
        set
        {
            if (Rect.gameObject.activeSelf != value)
            {
                Rect.gameObject.SetActive(value);
            }
        }
    }

    /// <summary>Off for text on a plate of its own, which needs no rim.</summary>
    public bool Rimmed
    {
        set
        {
            _rimmed = value;
            if (_rim.enabled != value)
            {
                _rim.enabled = value;
                _bakedText = null; // a rim switched off stops following the face
            }
        }
    }

    /// <summary>
    /// TextMeshPro has woken and can typeset. It wakes with its object, so a label made under an inactive parent, such
    /// as a hidden minimap, has nothing to measure or copy until the parent shows.
    /// </summary>
    public bool Ready => _face.textInfo != null;

    /// <summary>The text's natural size in the container's units, zero until <see cref="Ready"/>. TextMeshPro caches it until the text or style changes.</summary>
    public Vector2 PreferredSize => Ready ? new Vector2(_face.preferredWidth, _face.preferredHeight) : Vector2.zero;

    /// <summary>
    /// Every TMP setter here returns early on an unchanged value, so calling this each refresh is cheap. Set the
    /// container's scale first: the rim is copied from the face again when the text, its style, or its world scale changed.
    /// </summary>
    /// <param name="rimWidth">The rim's width in the container's units; 0 draws none.</param>
    public void Set(string text, float size, Color color, Color rim, TextMeshProUGUI? hudStyle, float rimWidth = 1f)
    {
        if (hudStyle != null && _face.font != hudStyle.font)
        {
            _face.font = hudStyle.font;
            _face.fontSharedMaterial = hudStyle.fontSharedMaterial;
            _face.fontStyle = hudStyle.fontStyle;
        }

        _face.text = text;
        _face.fontSize = size;
        _face.color = color;
        if (!_rimmed)
        {
            return;
        }

        var scale = _face.rectTransform.lossyScale.y;
        if (text == _bakedText && size == _bakedSize && rim == _bakedRim && rimWidth == _bakedRimWidth && ReferenceEquals(_face.font, _bakedFont) &&
            Mathf.Abs(scale - _bakedScale) <= RebakeScaleChange * Mathf.Abs(_bakedScale))
        {
            return;
        }

        if (!TextTypesetting.TypesetNow(_face))
        {
            // TextMeshPro generates nothing before its Awake, which waits for an inactive parent, or without a canvas; the next call tries again.
            _bakedText = null;
            return;
        }

        _rim.Bake(_face, rim, rimWidth);
        _bakedText = text.Length == 0 || _face.textInfo.characterCount > 0 ? text : null;
        _bakedSize = size;
        _bakedRim = rim;
        _bakedRimWidth = rimWidth;
        _bakedFont = _face.font;
        _bakedScale = scale;
    }

    /// <summary>
    /// Which point of the text sits <paramref name="offset"/> from <see cref="Rect"/>'s position, for a label that must
    /// clear what it names. The offset is in the container's own units and frame, so it stays upright with the text
    /// when the container is turned upright on a rotating map. Cheap when unchanged.
    /// </summary>
    public void Align(Vector2 pivot, TextAlignmentOptions alignment, Vector2 offset)
    {
        var relayout = _face.alignment != alignment || _face.rectTransform.pivot != pivot;
        if (!relayout && _offset == offset)
        {
            return;
        }

        _offset = offset;
        _face.rectTransform.pivot = pivot;
        _face.rectTransform.localPosition = offset;
        _face.alignment = alignment;
        _rim.rectTransform.localPosition = offset;
        if (relayout && _rimmed && _bakedText != null)
        {
            if (TextTypesetting.TypesetNow(_face))
            {
                _rim.Bake(_face, _bakedRim, _bakedRimWidth);
            }
            else
            {
                _bakedText = null;
            }
        }
    }

    public void Destroy() => Object.Destroy(Rect.gameObject);

    private static RectTransform NewRect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }
}
