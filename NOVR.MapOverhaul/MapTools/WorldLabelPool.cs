using System.Collections.Generic;
using NoMapOverhaul.Diagnostics;
using NoMapOverhaul.Drawing;
using NuclearOption.UIStyleSystem;
using TMPro;
using NoMapOverhaul.Vr;
using UnityEngine;
using NumericsVector3 = System.Numerics.Vector3;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// Labels pinned to points in the 3D view, which tools request each frame. Each label is a copy of the HUD runway
/// callout, itself a copy of the game's own airbase label, so it shares the HUD canvas, font, and visibility: it hides
/// with the HUD and while the map is open. Placed through the camera like the callout, and hidden when the point is
/// behind it. Rings go to a <see cref="WorldRingPool"/> under the same parent.
/// </summary>
internal sealed class WorldLabelPool : IWorldLabels
{
    /// <summary>Enough for every tool's labels at once; requests past it are dropped rather than growing the HUD.</summary>
    private const int MaxLabels = 32;

    /// <summary>How far past the screen's edge a short label's point may be and still show some of its text. A long one gets up to half its width more.</summary>
    private const float OffScreenPixels = 200f;

    /// <summary>Screen points closer than this count as the same point, so their labels stack instead of overlapping.</summary>
    private const float SamePointPixels = 4f;

    /// <summary>Line height as a share of the font size, for stacking labels on one point.</summary>
    private const float LineSpacing = 1.15f;

    /// <summary>
    /// The extra vertex data TextMeshPro's shader reads (the SDF scale is in TexCoord1); a canvas passes on only what it
    /// asks for, and the labels' own canvas must ask for it as the HUD's does.
    /// </summary>
    private const AdditionalCanvasShaderChannels TextChannels =
        AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

    private readonly List<TextMeshProUGUI> _labels = new();

    /// <summary>
    /// The labels' container, the last child of the HUD label's parent so the labels draw over the game's HUD, with a
    /// canvas of its own: a label moved or retyped re-batches the labels alone, not the game's whole HUD.
    /// </summary>
    private RectTransform? _layer;

    /// <summary>
    /// Each placed label's point this frame and the stack it joined, by the index of the stack's first label, and each
    /// stack's lowest edge by that index. Labels on one point, such as a bearing and a note on the same unit, stack
    /// downward in the order tools add them, so the bearing stays on top. A label near any label in a stack joins it.
    /// </summary>
    private readonly Vector2[] _points = new Vector2[MaxLabels];
    private readonly int[] _stacks = new int[MaxLabels];
    private readonly float[] _stackBottoms = new float[MaxLabels];

    /// <summary>
    /// What each slot's label already shows, so a frame that asks for the same text, size and colour only moves it
    /// rather than retyping it. The accent is kept with the content it colours.
    /// </summary>
    private readonly ShownLabel[] _shown = new ShownLabel[MaxLabels];
    private readonly WorldRingPool _rings;
    private TextMeshProUGUI? _source;
    private Camera? _camera;
    private Vector3 _scale;
    private int _fontSize;
    private int _screenWidth;
    private int _screenHeight;
    private int _used;

    public WorldLabelPool(ModSettings settings) => _rings = new WorldRingPool(settings);

    /// <summary>
    /// Starts a frame's requests. A new HUD means a new source label, and leaving the mission destroys the old HUD with
    /// our layer in it.
    /// </summary>
    public void Begin(TextMeshProUGUI? source)
    {
        if (!ReferenceEquals(source, _source) || (_layer is not null && _layer == null))
        {
            Reset();
            _source = source;
        }

        var camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        _camera = _source != null && camera != null && _source.transform.parent.gameObject.activeInHierarchy ? camera : null;
        if (_camera != null)
        {
            _fontSize = (int)PlayerSettings.overlayTextSize;
            _scale = HudScreen.Vr ? Vector3.one * HudScreen.PixelScale(_source!.transform, camera!) : _source!.transform.lossyScale;
            _screenWidth = Screen.width;
            _screenHeight = Screen.height;
        }

        _used = 0;
        var rings = ModTimings.Start();
        _rings.Begin(_source != null ? _source.transform.parent : null, _camera);
        ModTimings.Stop(ModSection.WorldRings, rings);
    }

    public void Add(NumericsVector3 position, string text, ShapeColor color) => Place(position, text, color, accent: null, below: false);

    public void AddBelow(NumericsVector3 position, string text, ShapeColor color, LineAccent? accent = null) =>
        Place(position, text, color, accent, below: true);

    private void Place(NumericsVector3 position, string text, ShapeColor color, LineAccent? accent, bool below)
    {
        if (_camera == null || _used >= MaxLabels)
        {
            return;
        }

        // Behind the camera, or far enough off screen that none of the text shows. The text is centred on the point, so
        // a long note reaches half its width past it: at most an em per character, in pixels at the HUD canvas's scale.
        var screen = HudScreen.WorldToScreen(_camera, new GlobalPosition(position.X, position.Y, position.Z).ToLocalPosition());
        var margin = OffScreenPixels + 0.5f * text.Length * _fontSize * _scale.x;
        if (screen.z <= 0f || screen.x < -margin || screen.x > _screenWidth + margin ||
            screen.y < -margin || screen.y > _screenHeight + margin)
        {
            return;
        }

        var slot = _used;
        var label = Label(slot);
        var shown = _shown[slot];
        var fresh = shown.Source is null;
        var regenerated = false;
        if (fresh || shown.Source != text || !ReferenceEquals(shown.Font, label.font))
        {
            shown.Source = text;
            shown.Font = label.font;
            shown.Lines = LineCount(text);
            var filtered = NoteFont.Filter(text, label.font);
            regenerated = shown.Text != filtered;
            shown.Text = filtered;
            if (regenerated)
            {
                label.text = filtered;
            }
        }

        if (fresh || shown.FontSize != _fontSize)
        {
            shown.FontSize = _fontSize;
            label.fontSize = _fontSize;
            regenerated = true;
        }

        if (fresh || shown.Color != color)
        {
            shown.Color = color;
            label.color = color.ToColor32();
            regenerated = true;
        }

        var lineHeight = _fontSize * LineSpacing * _scale.y;
        var height = shown.Lines * lineHeight;
        var point = new Vector2(screen.x, screen.y);
        var centerY = below ? screen.y - lineHeight - 0.5f * height : screen.y;
        var stack = slot;
        for (var i = 0; i < slot; i++)
        {
            if ((_points[i] - point).sqrMagnitude < SamePointPixels * SamePointPixels)
            {
                stack = _stacks[i];
                centerY = Mathf.Min(_stackBottoms[stack] - 0.5f * height, centerY);
                break;
            }
        }

        _points[slot] = point;
        _stacks[slot] = stack;
        _stackBottoms[stack] = centerY - 0.5f * height;
        if (fresh)
        {
            shown.AccentLine = -1;
        }

        _shown[slot] = shown;
        _used = slot + 1;
        HudScreen.Place(label.transform, _camera, new Vector2(screen.x, centerY));
        if (!label.enabled)
        {
            label.enabled = true;
        }

        Accent(label, slot, accent, regenerated);
    }

    /// <summary>
    /// Records the accent a slot's label shows, and regenerates the label when its text, size and colour did not change:
    /// those regenerate it anyway, and <see cref="PaintAccent"/> colours the new mesh as it is generated.
    /// </summary>
    private void Accent(TextMeshProUGUI label, int slot, LineAccent? accent, bool regenerated)
    {
        var shown = _shown[slot];
        var line = accent?.Line ?? -1;
        var color = accent?.Color ?? default;
        if (shown.AccentLine == line && shown.AccentColor == color)
        {
            return;
        }

        shown.AccentLine = line;
        shown.AccentColor = color;
        _shown[slot] = shown;
        if (!regenerated)
        {
            label.ForceMeshUpdate();
        }
    }

    /// <summary>
    /// Colours one line of a label's text in its accent, on every typeset: a label regenerated or shown again would
    /// otherwise put every glyph back in the label's own colour.
    /// </summary>
    private void PaintAccent(TextMeshProUGUI label, TMP_TextInfo info, int slot)
    {
        var shown = _shown[slot];
        if (shown.Source is null || shown.AccentLine < 0)
        {
            return;
        }

        var accentColor = shown.AccentColor.ToColor32();
        accentColor.a = ((Color32)label.color).a;
        for (var i = 0; i < info.characterCount; i++)
        {
            var character = info.characterInfo[i];
            if (!character.isVisible || character.lineNumber != shown.AccentLine)
            {
                continue;
            }

            var mesh = info.meshInfo[character.materialReferenceIndex];
            for (var corner = 0; corner < 4; corner++)
            {
                mesh.colors32[character.vertexIndex + corner] = accentColor;
            }
        }
    }

    public bool TryRing(NumericsVector3 center, float radius, ShapeColor color, object owner)
    {
        var rings = ModTimings.Start();
        var shown = _rings.TryAdd(center, radius, color, owner);
        ModTimings.Stop(ModSection.WorldRings, rings);
        return shown;
    }

    /// <summary>Hides the labels and rings no tool asked for this frame.</summary>
    public void End()
    {
        for (var i = _used; i < _labels.Count; i++)
        {
            if (_labels[i].enabled)
            {
                _labels[i].enabled = false;
            }
        }

        var rings = ModTimings.Start();
        _rings.End();
        ModTimings.Stop(ModSection.WorldRings, rings);
    }

    public void Reset()
    {
        if (_layer != null)
        {
            Object.Destroy(_layer.gameObject);
        }

        _layer = null;
        _labels.Clear();
        System.Array.Clear(_shown, 0, _shown.Length);
        _rings.Reset();
        _source = null;
        _camera = null;
        _used = 0;
    }

    private RectTransform Layer()
    {
        if (_layer == null)
        {
            var parent = _source!.transform.parent;
            _layer = new GameObject("BaanishWorldLabels", typeof(RectTransform)).GetComponent<RectTransform>();
            _layer.SetParent(parent, false);
            _layer.SetAsLastSibling();
            var canvas = _layer.gameObject.AddComponent<Canvas>();
            var hud = parent.GetComponentInParent<Canvas>();
            canvas.additionalShaderChannels = (hud != null ? hud.additionalShaderChannels : 0) | TextChannels;
        }

        return _layer;
    }

    private static int LineCount(string text)
    {
        var lines = 1;
        foreach (var character in text)
        {
            if (character == '\n')
            {
                lines++;
            }
        }

        return lines;
    }

    private TextMeshProUGUI Label(int index)
    {
        if (index < _labels.Count)
        {
            return _labels[index];
        }

        var label = Object.Instantiate(_source!, Layer());
        Object.Destroy(label.GetComponent<TextStyleApplier>());
        label.name = "BaanishWorldLabel";
        label.richText = false;
        label.raycastTarget = false;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        var slot = _labels.Count;
        label.OnPreRenderText += info => PaintAccent(label, info, slot);
        _labels.Add(label);
        return label;
    }

    /// <summary>
    /// What a slot's label last showed: the text it was asked for, the text it was given after filtering, the font
    /// that filtering used, its line count, size and colour, and the accent line and colour painted into its mesh.
    /// </summary>
    private struct ShownLabel
    {
        public string? Source;
        public string? Text;
        public TMP_FontAsset? Font;
        public int Lines;
        public int FontSize;
        public ShapeColor Color;

        /// <summary>The accented line's index, or -1 for no accent.</summary>
        public int AccentLine;

        public ShapeColor AccentColor;
    }
}
