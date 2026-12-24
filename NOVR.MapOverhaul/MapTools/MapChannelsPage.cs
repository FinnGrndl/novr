using System.Collections.Generic;
using NoMapOverhaul.Drawing;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// The channel editor page of the map tools menu: broadcast and receive lists, the sharing toggle, and Apply or Cancel.
/// Callbacks edit drafts or flag an apply; the host owns configuration and drawing state.
/// </summary>
internal sealed class MapChannelsPage
{
    private const float PageWidth = 208f;
    private const float PageHeight = MenuPlan.ChannelsBottom - MenuPlan.BandHeight;
    private static readonly Color Green = Rgb(0x41FF52, 1f);
    private static readonly Color Hud = Rgb(0x2BE127, 0.9f);
    private static readonly Color Ink = Rgb(0x03140A, 1f);
    private static readonly Color Hint = Rgb(0xC8F5CD, 1f);
    private static readonly Color Warning = Rgb(0xFFB23E, 1f);
    private static readonly Color FieldGround = Rgb(0x03140A, 0.9f);
    private readonly RectTransform _root;
    private readonly List<TextMeshProUGUI> _texts = new();
    private readonly TextMeshProUGUI _status;
    private readonly TextMeshProUGUI _pilotInfo;
    private readonly TMP_InputField _name;
    private readonly PanelButton _sharing;
    private readonly PanelButton _broadcastTab;
    private readonly PanelButton _receiveTab;
    private readonly RectTransform _palette;
    private readonly RectTransform _selection;
    private readonly List<(TextMeshProUGUI Name, Image Chip, PanelButton Remove)> _rows = new();
    private readonly List<string> _broadcast = new();
    private readonly List<string> _receive = new();
    private List<string> Names => _receiving ? _receive : _broadcast;
    private bool _receiving;
    private ShapeColor _color;
    private TMP_Text? _fontSource;
    private string _error = string.Empty;
    private string _shownStatus = string.Empty;
    private Color _shownStatusColor;
    private bool _apply;
    private bool _inkDirty = true;

    public MapChannelsPage(RectTransform parent)
    {
        _root = NewRect("ChannelsPage", parent);
        _root.anchorMin = _root.anchorMax = _root.pivot = new Vector2(0f, 1f);
        _root.anchoredPosition = Vector2.zero;
        _root.sizeDelta = new Vector2(PageWidth, PageHeight);

        var title = NewText(_root, "CHANNELS", 13f, Green);
        Box(title.rectTransform, 8f, 8f, 192f, 17f);

        _broadcastTab = NewButton(_root, "BroadcastTab", "Broadcast", true, () => ShowList(false));
        _receiveTab = NewButton(_root, "ReceiveTab", "Receive only", false, () => ShowList(true));
        Box(_broadcastTab.Rect, 8f, 36f, 92f, 24f);
        Box(_receiveTab.Rect, 108f, 36f, 92f, 24f);
        _name = NewInput(_root, "ChannelName", "Channel name");
        Box(_name.GetComponent<RectTransform>(), 8f, 66f, 132f, 26f);
        var add = NewButton(_root, "AddChannel", "Add", false, AddChannel);
        Box(add.Rect, 146f, 66f, 54f, 26f);
        _palette = NewRect("Palette", _root);
        Box(_palette, 8f, 96f, 192f, 24f);
        _selection = NewPlate("Selection", _palette);
        _selection.GetComponent<FeatheredRect>().SetEdges(1f, Color.white, 1f);
        for (var i = 0; i < ShapeColor.Palette.Count; i++)
        {
            var index = i;
            var chip = NewRect("ChannelColor" + i, _palette).gameObject.AddComponent<Image>();
            Box(chip.rectTransform, 7f + i * 32f, 3f, 18f, 18f);
            chip.color = ShapeColor.Palette[i].ToColor32();
            var button = chip.gameObject.AddComponent<Button>();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => Pick(index));
        }
        for (var i = 0; i < DrawingChannels.MaxChannels; i++)
        {
            var row = i;
            var y = 126f + 21f * i;
            var chip = NewRect("ChannelChip", _root).gameObject.AddComponent<Image>();
            Box(chip.rectTransform, 8f, y + 4f, 11f, 11f);
            var name = NewText(_root, string.Empty, 12f, Hint);
            Box(name.rectTransform, 24f, y, 116f, 19f);
            var remove = NewButton(_root, "RemoveChannel" + i, "Remove", false, () =>
            {
                Names.RemoveAt(row);
                ShowList(_receiving);
            });
            remove.Label.fontSize = 11f;
            Box(remove.Rect, 144f, y, 56f, 19f);
            _rows.Add((name, chip, remove));
        }

        _sharing = NewButton(_root, "Sharing", "Sharing: Off", false, () =>
        {
            DraftEnabled = !DraftEnabled;
            ShowSharing();
        });
        Box(_sharing.Rect, 92f, 6f, 108f, 24f);

        _status = NewText(_root, string.Empty, 11f, Hint);
        _status.textWrappingMode = TextWrappingModes.Normal;
        _status.alignment = TextAlignmentOptions.TopLeft;
        Box(_status.rectTransform, 8f, 338f, 192f, 44f);

        _pilotInfo = NewText(_root,
            "With sharing on, emergencies go to every paired teammate and runway picks to teammates in ATC mode, even with no channels.",
            11f, Hint);
        _pilotInfo.textWrappingMode = TextWrappingModes.Normal;
        _pilotInfo.alignment = TextAlignmentOptions.TopLeft;
        Box(_pilotInfo.rectTransform, 8f, 254f, 192f, 80f);

        var apply = NewButton(_root, "Apply", "Apply", true, () =>
        {
            if (_name.text.Trim().Length > 0) ShowError("Click Add or clear the name before applying.");
            else _apply = true;
        });
        Box(apply.Rect, 8f, 384f, 92f, 28f);
        var cancel = NewButton(_root, "Cancel", "Cancel", false, Close);
        Box(cancel.Rect, 108f, 384f, 92f, 28f);

        SetActive(_root.gameObject, false);
    }

    /// <summary>Whether the editor is showing its fields.</summary>
    public bool Open { get; private set; }

    public string DraftBroadcast => string.Join(",", _broadcast);
    public string DraftReceive => string.Join(",", _receive);
    public string DraftColors { get; private set; } = string.Empty;

    /// <summary>Whether the sharing toggle is on in the draft.</summary>
    public bool DraftEnabled { get; private set; }

    /// <summary>True once after Apply was clicked, then false, so the host can configure the drafts.</summary>
    public bool TakeApply()
    {
        var apply = _apply;
        _apply = false;
        return apply;
    }

    public void OpenDraft(DrawingChannels broadcast, DrawingChannels receive, bool enabled, string colors, ShapeColor color)
    {
        _broadcast.Clear();
        _broadcast.AddRange(broadcast.Names);
        _receive.Clear();
        _receive.AddRange(receive.Names);
        DraftColors = colors;
        DraftEnabled = enabled;
        ShowSharing();
        _color = color;
        SetActive(_selection.gameObject, false);
        for (var i = 0; i < ShapeColor.Palette.Count; i++)
        {
            if (ShapeColor.Palette[i] == color) Pick(i);
        }
        _name.SetTextWithoutNotify(string.Empty);
        ShowList(false);
        Open = true;
        SetActive(_root.gameObject, true);
        _name.ActivateInputField();
    }

    private void Pick(int index)
    {
        _color = ShapeColor.Palette[index];
        Box(_selection, 4f + index * 32f, 0f, 24f, 24f);
        SetActive(_selection.gameObject, true);
    }

    private void AddChannel()
    {
        var name = _name.text.Trim(' ').ToLowerInvariant();
        if (!DrawingChannels.IsCanonicalName(name)) ShowError("Use 1 to 32 letters, digits, spaces, dots, underscores or hyphens.");
        else if (Names.Contains(name)) ShowError("Already in this list.");
        else if (Names.Count == DrawingChannels.MaxChannels) ShowError("List at most 10 channels.");
        else
        {
            Names.Add(name);
            if (!_receiving) DraftColors = ChannelColors.With(DraftColors, name, _color, _broadcast);
            _name.SetTextWithoutNotify(string.Empty);
            ShowList(_receiving);
        }
    }

    private void ShowList(bool receiving)
    {
        _receiving = receiving;
        _error = string.Empty;
        _broadcastTab.Show(!receiving);
        _receiveTab.Show(receiving);
        SetActive(_palette.gameObject, !receiving);
        SetActive(_pilotInfo.gameObject, Names.Count <= 6);
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var visible = i < Names.Count;
            SetActive(row.Remove.Rect.gameObject, visible);
            SetActive(row.Chip.gameObject, visible && !receiving);
            row.Name.text = visible ? Names[i] : string.Empty;
            if (visible && !receiving && ChannelColors.TryFind(DraftColors, Names[i], out var color))
                row.Chip.color = color.ToColor32();
        }
        _inkDirty = true;
    }

    /// <summary>Hides the page and drops the pending apply and any error.</summary>
    public void Close()
    {
        _name.DeactivateInputField();
        _error = string.Empty;
        _apply = false;
        Open = false;
        SetActive(_root.gameObject, false);
    }

    /// <summary>Shows an error in place of the status line until the list changes.</summary>
    public void ShowError(string error)
    {
        _error = error;
        ShowStatus(error, Warning);
    }

    public void Render(string status, TMP_Text? hudStyle)
    {
        if (hudStyle != null && !ReferenceEquals(hudStyle, _fontSource))
        {
            _fontSource = hudStyle;
            foreach (var text in _texts)
            {
                text.font = hudStyle.font;
                text.fontSharedMaterial = hudStyle.fontSharedMaterial;
                text.fontStyle = hudStyle.fontStyle;
            }

            _name.fontAsset = hudStyle.font;
            _inkDirty = true;
        }

        if (_error.Length > 0) ShowStatus(_error, Warning);
        else ShowStatus(status, Hint);
        if (Open && _inkDirty && _fontSource != null)
        {
            _inkDirty = false;
            foreach (var text in _texts)
            {
                InkText.Sync(text, Ink, _fontSource);
            }
        }
    }

    private void ShowStatus(string text, Color color)
    {
        if (_shownStatus != text)
        {
            _shownStatus = text;
            _status.text = text;
        }

        if (_shownStatusColor != color)
        {
            _shownStatusColor = color;
            _status.color = color;
        }
    }

    private void ShowSharing()
    {
        _sharing.Label.text = DraftEnabled ? "Sharing: On" : "Sharing: Off";
        _sharing.Show(DraftEnabled);
        _inkDirty = true;
    }

    private TMP_InputField NewInput(Transform parent, string name, string placeholder)
    {
        var rect = NewRect(name, parent);
        var plate = rect.gameObject.AddComponent<FeatheredRect>();
        plate.color = FieldGround;
        plate.SetEdges(1f, Green, 1f);
        var input = rect.gameObject.AddComponent<TMP_InputField>();
        input.targetGraphic = plate;
        input.transition = Selectable.Transition.None;
        input.navigation = new Navigation { mode = Navigation.Mode.None };
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.characterLimit = DrawingChannels.MaxNameLength;
        input.onValidateInput = (_, _, character) => character >= 'A' && character <= 'Z'
            ? (char)(character + ('a' - 'A')) : character;
        input.richText = false;
        input.customCaretColor = true;
        input.caretColor = Green;
        input.selectionColor = Rgb(0x2BE127, 0.35f);
        var viewport = NewRect("Viewport", rect);
        Stretch(viewport);
        viewport.offsetMin = new Vector2(6f, 4f);
        viewport.offsetMax = new Vector2(-6f, -4f);
        viewport.gameObject.AddComponent<RectMask2D>();
        var text = NewText(viewport, string.Empty, 13f, Hint);
        Stretch(text.rectTransform);
        text.overflowMode = TextOverflowModes.Overflow;
        var hint = NewText(viewport, placeholder, 13f, Hint);
        Stretch(hint.rectTransform);
        input.textViewport = viewport;
        input.textComponent = text;
        input.placeholder = hint;
        return input;
    }

    private PanelButton NewButton(Transform parent, string name, string text, bool filled,
        UnityEngine.Events.UnityAction onClick)
    {
        var rect = NewPlate(name, parent);
        var fill = NewRect("Fill", rect).gameObject.AddComponent<Image>();
        Stretch(fill.rectTransform);
        fill.raycastTarget = false;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = fill;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(onClick);
        var label = NewText(rect, text, 13f, filled ? Ink : Green);
        Stretch(label.rectTransform);
        label.margin = new Vector4(5f, 0f, 5f, 0f);
        label.alignment = TextAlignmentOptions.Center;
        var control = new PanelButton(rect, button, label, fill);
        control.Show(filled);
        return control;
    }

    private TextMeshProUGUI NewText(Transform parent, string text, float size, Color color)
    {
        var label = NewRect("Text", parent).gameObject.AddComponent<TextMeshProUGUI>();
        label.raycastTarget = false;
        label.richText = false;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.fontSize = size;
        label.color = color;
        label.text = text;
        _texts.Add(label);
        return label;
    }

    private static RectTransform NewPlate(string name, Transform parent)
    {
        var rect = NewRect(name, parent);
        var plate = rect.gameObject.AddComponent<FeatheredRect>();
        plate.color = Color.clear;
        plate.SetEdges(0f, Color.clear, 1f);
        return rect;
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static void Box(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static void SetActive(GameObject target, bool active)
    {
        if (target.activeSelf != active) target.SetActive(active);
    }

    private static Color Rgb(int hex, float alpha) =>
        new(((hex >> 16) & 255) / 255f, ((hex >> 8) & 255) / 255f, (hex & 255) / 255f, alpha);

    /// <summary>
    /// A page button in one of two looks: filled with the HUD green and dark text, or outlined in green with a green
    /// label. A filled button brightens on hover and press; an outlined one gains a faint green fill on hover.
    /// </summary>
    private sealed class PanelButton
    {
        public PanelButton(RectTransform rect, Button button, TextMeshProUGUI label, Image fill)
        {
            Rect = rect;
            Button = button;
            Label = label;
            Fill = fill;
        }

        public RectTransform Rect { get; }
        public TextMeshProUGUI Label { get; }
        private Button Button { get; }
        private Image Fill { get; }

        public void Show(bool filled)
        {
            Fill.color = filled ? Hud : Rgb(0x41FF52, 0.12f);
            Button.colors = new ColorBlock
            {
                normalColor = filled ? new Color(0.85f, 0.85f, 0.85f, 1f) : new Color(1f, 1f, 1f, 0f),
                highlightedColor = Color.white,
                pressedColor = Color.white,
                selectedColor = filled ? new Color(0.85f, 0.85f, 0.85f, 1f) : Color.clear,
                disabledColor = Color.clear,
                colorMultiplier = 1f,
                fadeDuration = 0.05f,
            };
            Rect.GetComponent<FeatheredRect>().SetEdges(1f, filled ? Color.clear : Green, 1f);
            Label.color = filled ? Ink : Green;
        }
    }
}
