using System.Collections.Generic;
using NoMapOverhaul.Drawing;
using BepInEx.Configuration;
using TMPro;
using NoMapOverhaul.Vr;
using UnityEngine;
using UnityEngine.UI;
using NoMapOverhaul.Sharing;
using static NoMapOverhaul.MapTools.MenuPlan;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// What a click in the menu asked for. Tool, Option, Swatch, and the custom swatch commands carry an index; a custom
/// swatch's is its slot, where the slot just past the custom colours opens the colour picker. StepChannel carries the
/// number of channels to step by, negative for back, and StepPlayers the pages of the PLAYERS roster. BlockPlayer carries
/// the row on the shown page.
/// </summary>
internal enum MenuCommand
{
    None,
    Toggle,
    Tool,
    Option,
    Swatch,
    CustomSwatch,
    RemoveCustomSwatch,
    Undo,
    Redo,
    Clear,
    StepChannel,
    ToggleSharing,
    EditChannels,
    ToggleAtc,
    StepPlayers,
    BlockPlayer,
}

/// <summary>
/// The map tools' menu on the full map, in the game's MFD green on dark. Closed, it is the Tools button alone, just left
/// of the map's top-left corner. Open, a band beside the button names the channel being drawn to, with two arrows (and the
/// mouse wheel over the band) that step through the broadcast channels, and says how sharing stands. Below the band hangs
/// one column: the tool grid with its keys, Undo, Redo and Clear, the colour swatches (the built-in six and a + in the
/// first row, the player's own in the second, see <see cref="MapColorPanel"/>), the picked tool's name, hint and options,
/// then sharing: its switch, the Channels button, the status, and the broadcast and receive lists. Channels swaps the
/// column for the channel editor (<see cref="MapChannelsPage"/>). A warning turns the tool's name and hint amber. While
/// the menu is closed, <c>band</c> shows the band alone, so the channel being drawn to is seen.
/// <see cref="MenuPlan"/> holds the layout in design pixels from the menu's origin, which are map canvas units. The map
/// canvas, like the game's HUD, is a 1920x1080 reference scaled to the screen's height, so the menu and its text scale
/// with the game's UI. Text is in the HUD label's font.
/// Where the screen has room left of the map the menu stands there, on the map's parent canvas, since the map's
/// <c>RectMask2D</c> would clip it; otherwise it sits a little inside the map's corner, on the map's own canvas. It hides
/// whenever the map isn't the full map. Under the menu lies the <see cref="MapPointerCatcher"/> that covers the map while
/// a tool is active. Clicks only record a <see cref="MenuCommand"/>; the host applies it in the plugin's guarded update,
/// so nothing the menu starts can throw inside Unity's event system.
/// </summary>
internal sealed class MapToolMenu
{
    private const float SwatchChip = 14f;
    private const float SwatchRing = 20f;
    private const float PanelMargin = 8f;
    private const float AuthorSize = 15f;
    private const float Feather = 1f;
    private const float DimOpacity = 0.6f;
    private const float DisabledOpacity = 0.35f;
    private const int MaxOptions = 6;
    private const string FullStatus = "Drawing limit reached: erase or undo to draw more.";

    private static readonly Color Ground = Rgb(0x050E07, 0.78f);
    private static readonly Color Rim = Rgb(0x2BE127, 0.32f);
    private static readonly Color Green = Rgb(0x41FF52, 1f);
    private static readonly Color Dim = Rgb(0x41FF52, DimOpacity);
    private static readonly Color HudGreen = Rgb(0x2BE127, 1f);
    private static readonly Color Ink = Rgb(0x03140A, 1f);
    private static readonly Color HintColor = Rgb(0xC8F5CD, 1f);
    private static readonly Color WarnColor = Rgb(0xFFB23E, 1f);
    private static readonly Color RingColor = Rgb(0xE8FFE8, 1f);

    /// <summary>A cell's fill is the HUD green, faded by the button: clear at rest, a wash under the pointer.</summary>
    private static readonly ColorBlock CellLook = Look(0f, 0.16f, 0.32f);

    /// <summary>A picked cell's fill stays solid.</summary>
    private static readonly ColorBlock PickedLook = Look(0.9f, 0.9f, 0.9f);

    private readonly ModSettings _settings;
    private readonly MeasureText _measureText;
    private readonly List<Cell> _toolCells = new();
    private readonly List<OptionButton> _options = new();
    private readonly List<string> _optionTexts = new();
    private readonly List<(TextMeshProUGUI Text, FontStyles Extra)> _texts = new();
    private readonly List<GameObject> _customSwatches = new();
    private readonly List<Image> _customChips = new();
    private readonly List<RectTransform> _areas = new(3);
    private readonly Vector3[] _corners = new Vector3[4];
    private RectTransform? _root;
    private RectTransform? _outside;
    private RectTransform _panel = null!;
    private PolygonGraphic _bandFill = null!;
    private Image _bodyFill = null!;
    private StrokeGraphic _rim = null!;
    private StrokeGraphic _dividers = null!;
    private Cell _head = null!;
    private Image _headLine = null!;
    private GameObject _band = null!;
    private MenuHover _bandHover = null!;
    private MenuHover _panelHover = null!;
    private Image _bandTool = null!;
    private StrokeGraphic _bandIcon = null!;
    private StrokeGraphic _warnIcon = null!;
    private TextMeshProUGUI _drawToLabel = null!;
    private TextMeshProUGUI _posText = null!;
    private TextMeshProUGUI _shareText = null!;
    private Image _atcBadge = null!;
    private StepButton _previous = null!;
    private StepButton _next = null!;
    private TextMeshProUGUI[] _nameLines = null!;
    private GameObject _main = null!;
    private Cell _undo = null!;
    private Cell _redo = null!;
    private Cell _clear = null!;
    private GameObject _plus = null!;
    private StrokeGraphic _swatchRing = null!;
    private TextMeshProUGUI _toolName = null!;
    private TextMeshProUGUI _counter = null!;
    private TextMeshProUGUI[] _hintLines = null!;
    private TextMeshProUGUI _sharingLabel = null!;
    private OptionButton _sharingSwitch = null!;
    private OptionButton _channelsButton = null!;
    private TextMeshProUGUI _atcLabel = null!;
    private OptionButton _atcSwitch = null!;
    private TextMeshProUGUI[] _statusLines = null!;
    private TextMeshProUGUI _rosterLabel = null!;
    private TextMeshProUGUI[] _rosterNone = null!;
    private TextMeshProUGUI[] _rosterNames = null!;
    private TextMeshProUGUI[] _rosterDetails = null!;
    private OptionButton[] _rosterButtons = null!;
    private TextMeshProUGUI _rosterPageText = null!;
    private StepButton _rosterPrevious = null!;
    private StepButton _rosterNext = null!;
    private TextMeshProUGUI _broadcastLabel = null!;
    private TextMeshProUGUI[] _broadcastLines = null!;
    private TextMeshProUGUI _receiveLabel = null!;
    private TextMeshProUGUI[] _receiveLines = null!;
    private TextMeshProUGUI _measure = null!;
    private OutlinedText _authorLabel = null!;
    private string? _shownAuthor;
    private TextMeshProUGUI? _authorFont;
    private Vector2 _authorSize;
    private Vector2 _authorAt;
    private readonly List<PixelBox> _authorObstacles = new();
    private PixelBox _mapBox;

    /// <summary>The tool grid's rows for the tools the menu was built for.</summary>
    private int _toolRows;
    private float _pixelsPerDesign;
    private PixelBox[] _hud = System.Array.Empty<PixelBox>();
    private TextMeshProUGUI? _fontSource;
    private (MenuCommand Command, int Index) _command;
    private MenuPlace _place;

    /// <summary>The map's screen rectangle and the screen size the menu was last placed for.</summary>
    private (Rect Map, int Width, int Height, float Scale)? _placedFor;

    /// <summary>What the last layout showed; a difference in any of them lays the menu out again.</summary>
    private int _shape = -1;
    private bool _page;
    private int _shownTool = -2;
    private string _hint = string.Empty;
    private bool _warning;
    private int _pickedOption;
    private string _count = string.Empty;
    private string _status = string.Empty;
    private string _drawTo = string.Empty;
    private IReadOnlyList<string>? _broadcastNames;
    private IReadOnlyList<string>? _receiveNames;
    private IReadOnlyList<RosterRow>? _roster;
    private int _rosterPage;
    private bool _rosterPaged;
    private string _pos = string.Empty;
    private int _share = -1;
    private bool _atc;
    private bool _sharingOn;
    private bool _atcOn;
    private bool _dirty;
    private bool _inkDirty = true;

    /// <summary>Frames left to lay out again after a build or a font change, while TextMeshPro wakes and measures.</summary>
    private int _settle;
    private int _shownSwatch = -2;
    private IReadOnlyList<ShapeColor>? _shownCustom;
    private int _colorPanelVersion;

    public MapToolMenu(ModSettings settings)
    {
        _settings = settings;
        _measureText = (text, size) => _measure.GetPreferredValues(text).x * (size / NameSize);
    }

    public MapPointerCatcher? Catcher { get; private set; }

    /// <summary>The channel editor that replaces the column, or null before the menu is built.</summary>
    public MapChannelsPage? Channels { get; private set; }

    public MapColorPanel? ColorPanel { get; private set; }

    /// <summary>The parts of the menu over the map, which drawn labels keep clear of.</summary>
    public IReadOnlyList<RectTransform> Areas => _areas;

    /// <summary>Goes up whenever an area moves, resizes, shows or hides.</summary>
    public int LayoutVersion { get; private set; }

    /// <summary>The command recorded since the last call, and forgets it.</summary>
    public (MenuCommand Command, int Index) TakeCommand()
    {
        var command = _command;
        _command = default;
        return command;
    }

    /// <summary>
    /// Builds the menu, hidden, on a map whose mission is loading, so the first full map opens without the stall of
    /// making it. A menu reset later is built by the next <see cref="Render"/>.
    /// </summary>
    public void Prepare(DynamicMap map, IReadOnlyList<MapTool> tools, IReadOnlyList<RailIcon> icons, IReadOnlyList<int> shown)
    {
        EnsureBuilt(map, tools, icons, shown);
        Hide();
    }

    /// <summary>
    /// Shows the menu on the full map: open with the tool at <paramref name="activeTool"/>, or closed for -1, when
    /// <paramref name="band"/> shows the band alone. The grid holds the <paramref name="shown"/> tools, which the menu is
    /// built for: reset it when they change. A null key is a click-only tool's.
    /// </summary>
    public void Render(DynamicMap map, IReadOnlyList<MapTool> tools, IReadOnlyList<RailIcon> icons, IReadOnlyList<int> shown,
        IReadOnlyList<MapKey?> keys, int activeTool, ShapeStore store, ShapeColor color, IReadOnlyList<ShapeColor> customColors,
        TextMeshProUGUI? hudStyle, string sharingStatus, DrawingChannels broadcast, DrawingChannels receive, ShareState share, bool atc, bool atcOn, bool band,
        IReadOnlyList<RosterRow>? roster, int rosterPage)
    {
        EnsureBuilt(map, tools, icons, shown);
        PlaceMenu(map);
        var open = activeTool >= 0;
        SetActive(_root!.gameObject, true);
        SetActive(_outside!.gameObject, true);
        SetActive(Catcher!.gameObject, open);
        var sharingOn = _settings.MapSharingEnabled.Value;
        Channels!.Render(sharingStatus, hudStyle);
        if (!open)
        {
            ColorPanel!.Close();
            if (Channels.Open)
            {
                Channels.Close();
            }
        }

        ColorPanel!.Render(hudStyle);
        if (_colorPanelVersion != ColorPanel.LayoutVersion)
        {
            _colorPanelVersion = ColorPanel.LayoutVersion;
            LayoutVersion++;
        }

        if (!ReferenceEquals(hudStyle, _fontSource) && hudStyle != null)
        {
            _fontSource = hudStyle;
            foreach (var (text, extra) in _texts)
            {
                text.font = hudStyle.font;
                text.fontSharedMaterial = hudStyle.fontSharedMaterial;
                text.fontStyle = hudStyle.fontStyle | extra;
            }

            _settle = 2;
            _inkDirty = true;
        }

        var hint = string.Empty;
        var warning = false;
        if (open)
        {
            var tool = tools[activeTool];
            hint = tool.Status;
            warning = tool.Warning;
            if (hint.Length == 0 && store.IsFull)
            {
                hint = FullStatus;
                warning = true;
            }

            var labels = tool.Options;
            var count = Mathf.Min(labels.Count, MaxOptions);
            var same = count == _optionTexts.Count;
            for (var i = 0; same && i < count; i++)
            {
                same = ReferenceEquals(labels[i], _optionTexts[i]);
            }

            if (!same)
            {
                _optionTexts.Clear();
                for (var i = 0; i < count; i++)
                {
                    _optionTexts.Add(labels[i]);
                }

                _dirty = true;
            }

            _dirty |= Set(ref _pickedOption, tool.PickedOption) | Set(ref _count, tool.Counter);
        }

        var drawTo = store.DrawingChannel.Length == 0 ? "Local" : store.DrawingChannel;
        if (Set(ref _drawTo, drawTo) | Set(ref _broadcastNames, broadcast.Names))
        {
            var index = -1;
            for (var i = 0; i < broadcast.Names.Count && index < 0; i++)
            {
                if (broadcast.Names[i] == store.DrawingChannel)
                {
                    index = i;
                }
            }

            _pos = index >= 0 && broadcast.Names.Count > 1 ? (index + 1) + "/" + broadcast.Names.Count : string.Empty;
            _dirty = true;
        }

        var shape = open ? MenuShape.Open : band ? MenuShape.Band : MenuShape.Head;
        _dirty |= Set(ref _shape, (int)shape) | Set(ref _page, open && Channels.Open) | Set(ref _shownTool, activeTool) | Set(ref _hint, hint) |
            Set(ref _warning, warning) | Set(ref _status, sharingStatus) | Set(ref _receiveNames, receive.Names) | Set(ref _share, (int)share) |
            Set(ref _atc, atc) | Set(ref _atcOn, atcOn) | Set(ref _sharingOn, sharingOn) | Set(ref _roster, roster) |
            Set(ref _rosterPage, rosterPage);
        if (_settle > 0)
        {
            _settle--;
            _dirty = true;
        }

        if (_dirty)
        {
            _dirty = false;
            _inkDirty = true;
            Layout(shape, open ? tools[activeTool].Name : string.Empty, open ? icons[activeTool] : RailIcon.Tools);
            if (open)
            {
                for (var i = 0; i < _toolCells.Count; i++)
                {
                    _toolCells[i].SetKey(keys[shown[i]] is { } key ? MapKeyBindings.Text(key) : string.Empty);
                }

                _undo.SetKey(MapKeyBindings.Text(MapKey.Undo));
                _redo.SetKey(MapKeyBindings.Text(MapKey.Redo));
            }
        }

        _inkDirty |= _head.Show(picked: false, interactable: true);
        if (shape != MenuShape.Head && _pos.Length > 0)
        {
            _previous.Show();
            _next.Show();
            var wheel = Input.mouseScrollDelta.y;
            if (wheel != 0f && _bandHover.Hovered)
            {
                Record(MenuCommand.StepChannel, wheel > 0f ? -1 : 1);
            }
        }

        if (!open || _page)
        {
            SyncInkText();
            return;
        }

        if (_rosterPaged)
        {
            _rosterPrevious.Show();
            _rosterNext.Show();
        }

        for (var i = 0; i < _toolCells.Count; i++)
        {
            _inkDirty |= _toolCells[i].Show(shown[i] == activeTool, interactable: true);
        }

        _inkDirty |= _undo.Show(false, store.CanUndo);
        _inkDirty |= _redo.Show(false, store.CanRedo);
        _inkDirty |= _clear.Show(false, store.Shapes.Count > 0);
        ShowCustomSwatches(customColors);
        ShowSwatch(IndexOf(color, customColors));
        SyncInkText();
    }

    private void SyncInkText()
    {
        if (!_inkDirty || _fontSource == null)
        {
            return;
        }

        _inkDirty = false;
        foreach (var (text, _) in _texts)
        {
            InkText.Sync(text, Ink, _fontSource);
        }
    }

    /// <summary>Hides the menu and forgets a pending click, when the map is no longer the full map.</summary>
    public void Hide()
    {
        if (Channels is { Open: true })
        {
            Channels.Close();
        }

        ColorPanel?.Close();
        _command = default;
        _placedFor = null;
        if (_root != null)
        {
            SetActive(_root.gameObject, false);
        }

        if (_outside != null)
        {
            SetActive(_outside.gameObject, false);
        }
    }

    /// <summary>Destroys the menu, so the next render builds it again.</summary>
    public void Reset()
    {
        Channels = null;
        ColorPanel = null;
        if (_root != null)
        {
            Object.Destroy(_root.gameObject);
        }

        if (_outside != null)
        {
            Object.Destroy(_outside.gameObject);
        }

        _root = null;
        _outside = null;
        Catcher = null;
        _toolCells.Clear();
        _options.Clear();
        _optionTexts.Clear();
        _texts.Clear();
        _customSwatches.Clear();
        _customChips.Clear();
        _areas.Clear();
        _colorPanelVersion = 0;
        _placedFor = null;
        _inkDirty = true;
        _fontSource = null;
        _command = default;
        _shape = -1;
        _shownTool = -2;
        _shownSwatch = -2;
        _shownCustom = null;
        _shownAuthor = null;
        _broadcastNames = null;
        _receiveNames = null;
        LayoutVersion++;
    }

    /// <summary>Whether the pointer is over the Tools button.</summary>
    public bool HeadHovered => _root != null && _head.Hover.Hovered;

    /// <summary>Whether the pointer is over any part of the menu but the colour picker, which records its own presses.</summary>
    public bool Hovered => _root != null && _panelHover.Hovered;

    /// <summary>The pointer is on a band whose channel the wheel steps, so the wheel isn't the map's to zoom with.</summary>
    public bool WheelSteps => _root != null && _pos.Length > 0 && _bandHover.Hovered;

    /// <summary>
    /// Shows who drew the teammate's drawing under the cursor, beside the cursor and clear of the menu and the game's HUD,
    /// or hides the label for an empty name.
    /// </summary>
    public void ShowAuthor(string author, TextMeshProUGUI? hudStyle)
    {
        if (author.Length == 0 || _placedFor == null)
        {
            _authorLabel.Visible = false;
            return;
        }

        _authorLabel.Visible = true;
        if (!ReferenceEquals(author, _shownAuthor) || !ReferenceEquals(hudStyle, _authorFont))
        {
            _authorLabel.Set(author, AuthorSize * MenuPlan.ClampScale(_settings.MapToolMenuScale.Value), HintColor, _settings.OutlineColor.Value, hudStyle);
            _authorSize = _authorLabel.PreferredSize;
            _shownAuthor = _authorLabel.Ready ? author : null; // TextMeshPro sizes nothing before it wakes; try again next frame
            _authorFont = hudStyle;
        }

        _authorObstacles.Clear();
        _authorObstacles.AddRange(_hud);
        for (var i = 0; i < _areas.Count; i++)
        {
            var area = _areas[i];
            if (area != null && area.gameObject.activeInHierarchy)
            {
                area.GetWorldCorners(_corners);
                Vector2 low = MapScreen.ToScreen(_corners[0]), high = MapScreen.ToScreen(_corners[2]);
                _authorObstacles.Add(new PixelBox(low.x, MapScreen.Height - high.y, high.x - low.x, high.y - low.y));
            }
        }

        Vector2 mouse = MapScreen.Mouse;
        var (x, y) = MenuLayout.AuthorLabel(_mapBox, _pixelsPerDesign, mouse.x, MapScreen.Height - mouse.y, _authorSize.x, _authorSize.y,
            _authorObstacles);
        var at = P(x, y);
        if (at != _authorAt)
        {
            _authorAt = at;
            _authorLabel.Rect.anchoredPosition = at;
        }
    }

    /// <summary>Lays out everything that depends on what the menu shows: its outline, the band and the column's flow.</summary>
    private void Layout(MenuShape shape, string toolName, RailIcon toolIcon)
    {
        var band = shape != MenuShape.Head;
        var open = shape == MenuShape.Open;
        var main = open && !_page;
        var plan = main
            ? Body(_toolRows, _hint, _optionTexts, _status, _broadcastNames!, _receiveNames!, _measureText, _roster, _rosterPage)
            : null;
        var bottom = plan != null ? plan.Bottom : open ? ChannelsBottom : BandHeight;
        SetActive(_band, band);
        SetActive(_bodyFill.gameObject, open);
        SetActive(_main, main);
        SetActive(_headLine.gameObject, open);

        var left = band ? X0 : HL;
        var width = HR - left;
        Box(_bandFill.rectTransform, left, 0f, width, BandHeight);
        _bandFill.SetPoints(P(0f, 0f), P(width - 6f, 0f), P(width, 6f), P(width, BandHeight), P(0f, BandHeight));
        Box(_bodyFill.rectTransform, X0, BandHeight, XR - X0, bottom - BandHeight);
        _rim.Clear();
        foreach (var point in Outline(shape, bottom))
        {
            _rim.AddPoint(P(point.X, point.Y));
        }

        _rim.EndStroke(true, 0.5f, Rim, 0f, Rim, Feather);
        _rim.Apply();

        _dividers.Clear();
        if (band)
        {
            _dividers.AddPoint(P(HL, 6f));
            _dividers.AddPoint(P(HL, 42f));
            EndLine(_dividers, Rim);
        }

        if (open)
        {
            AddDivider(BandHeight);
        }

        if (plan != null)
        {
            AddDivider(ToolsBottom(_toolRows) + 4f);
            AddDivider(ToolsBottom(_toolRows) + 44f);
            AddDivider(ToolNameY(_toolRows) - 6f);
            AddDivider(plan.SharingTop);
        }

        _dividers.Apply();
        if (band)
        {
            LayoutBand(toolIcon);
        }

        if (plan != null)
        {
            LayoutMain(plan, toolName);
        }

        LayoutVersion++;
    }

    private void AddDivider(float y)
    {
        _dividers.AddPoint(P(IL, y));
        _dividers.AddPoint(P(IR, y));
        EndLine(_dividers, Rim);
    }

    /// <summary>The band: the armed tool's icon, Draw to with the channel's place in the list, the sharing state, the step buttons.</summary>
    private void LayoutBand(RailIcon toolIcon)
    {
        var armed = _shownTool >= 0;
        var steps = _pos.Length > 0;
        SetActive(_bandTool.gameObject, armed);
        SetActive(_warnIcon.gameObject, armed && _warning);
        if (armed)
        {
            RailIcons.Draw(_bandIcon, toolIcon, P(16f, 16f), 22f / 24f, Feather, Ink);
            if (_warning)
            {
                RailIcons.DrawWarning(_warnIcon, P(IL + 32f, 2f), 0.75f, Feather, WarnColor, Ground);
            }
        }

        var plan = Band(armed, steps, _drawTo, _measureText);
        var labelWidth = _measureText(_drawToLabel.text, LabelSize);
        PlaceLine(_drawToLabel, plan.TextX, 8f, labelWidth, LabelSize);
        SetActive(_posText.gameObject, steps);
        _posText.text = _pos;
        PlaceLine(_posText, plan.TextX + labelWidth + 8f, 8f, 40f, LabelSize);

        var share = (ShareState)_share;
        _shareText.text = share == ShareState.On ? "SHARING ON" : share == ShareState.Waiting ? "WAITING"
            : share == ShareState.ReceiveOnly ? "RECEIVE ONLY" : "SHARING OFF";
        _shareText.color = share == ShareState.On ? Green : share == ShareState.Off ? Dim : HintColor;
        var shareWidth = _measureText(_shareText.text, LabelSize);
        PlaceLine(_shareText, HL - 10f - shareWidth, 8f, shareWidth, LabelSize);
        SetActive(_atcBadge.gameObject, _atc);
        if (_atc)
        {
            var atcWidth = _measureText("ATC", LabelSize) + 6f;
            Box(_atcBadge.rectTransform, HL - 10f - shareWidth - 8f - atcWidth, 7f, atcWidth, LabelSize + 6f);
        }

        SetActive(_previous.Rect.gameObject, steps);
        SetActive(_next.Rect.gameObject, steps);
        ShowLines(_nameLines, plan.Name, HintColor);
    }

    /// <summary>The column below the swatches: the tool's name, hint and options, then sharing and the channel lists.</summary>
    private void LayoutMain(MainPlan plan, string toolName)
    {
        _toolName.text = toolName;
        _toolName.color = _warning ? WarnColor : Green;
        _counter.text = _count;
        ShowLines(_hintLines, plan.Hint, _warning ? WarnColor : HintColor);
        for (var i = 0; i < _options.Count; i++)
        {
            var shown = i < plan.Options.Count;
            SetActive(_options[i].Rect.gameObject, shown);
            if (shown)
            {
                var box = plan.Options[i];
                _options[i].Label.text = _optionTexts[i];
                Box(_options[i].Rect, box.X, box.Y, box.Width, box.Height);
                _options[i].Show(i == _pickedOption, box.Width, box.Height);
            }
        }

        var top = plan.SharingTop;
        PlaceLine(_sharingLabel, IL, top + 6f, InnerWidth, LabelSize);
        Box(_sharingSwitch.Rect, IL, top + 20f, 64f, 24f);
        _sharingSwitch.Label.text = _sharingOn ? "On" : "Off";
        _sharingSwitch.Show(_sharingOn, 64f, 24f);
        Box(_channelsButton.Rect, IR - 76f, top + 20f, 76f, 24f);
        _channelsButton.Show(false, 76f, 24f);
        ShowLines(_statusLines, plan.Status, HintColor);
        LayoutRoster(plan);
        _broadcastLabel.text = "BROADCAST  " + _broadcastNames!.Count;
        PlaceLine(_broadcastLabel, IL, plan.BroadcastLabelY, InnerWidth, LabelSize);
        ShowLines(_broadcastLines, plan.Broadcast, HintColor);
        _receiveLabel.text = "RECEIVE ONLY  " + _receiveNames!.Count;
        PlaceLine(_receiveLabel, IL, plan.ReceiveLabelY, InnerWidth, LabelSize);
        ShowLines(_receiveLines, plan.Receive, HintColor);
        PlaceLine(_atcLabel, IL, plan.AtcTop + 6f, InnerWidth, LabelSize);
        Box(_atcSwitch.Rect, IL, plan.AtcTop + 20f, 64f, 24f);
        _atcSwitch.Label.text = _atcOn ? "On" : "Off";
        _atcSwitch.Show(_atcOn, 64f, 24f);
    }

    /// <summary>The PLAYERS roster under the sharing status: the label with the page arrows, then a row per player with Block or Unblock.</summary>
    private void LayoutRoster(MainPlan plan)
    {
        var shown = plan.RosterLabelY >= 0f;
        SetActive(_rosterLabel.gameObject, shown);
        if (shown)
        {
            _rosterLabel.text = "PLAYERS  " + _roster!.Count;
            PlaceLine(_rosterLabel, IL, plan.RosterLabelY, InnerWidth, LabelSize);
        }

        _rosterPaged = plan.RosterPage.Length > 0;
        SetActive(_rosterPageText.gameObject, _rosterPaged);
        SetActive(_rosterPrevious.Rect.gameObject, _rosterPaged);
        SetActive(_rosterNext.Rect.gameObject, _rosterPaged);
        if (_rosterPaged)
        {
            Box(_rosterPrevious.Rect, IR - 84f, plan.PagerY, 20f, 20f);
            Box(_rosterNext.Rect, IR - 20f, plan.PagerY, 20f, 20f);
            _rosterPageText.text = plan.RosterPage;
            PlaceLine(_rosterPageText, IR - 64f, plan.PagerY + 3f, 44f, LabelSize);
        }

        ShowLines(_rosterNone, plan.RosterNone, HintColor);
        var textWidth = InnerWidth - RosterButtonWidth - 6f;
        for (var i = 0; i < _rosterButtons.Length; i++)
        {
            var row = i < plan.Roster.Count;
            SetActive(_rosterNames[i].gameObject, row);
            SetActive(_rosterDetails[i].gameObject, row);
            SetActive(_rosterButtons[i].Rect.gameObject, row);
            if (!row)
            {
                continue;
            }

            var line = plan.Roster[i];
            _rosterNames[i].text = line.Name.Text;
            _rosterNames[i].color = line.Blocked ? Fade(HintColor, 0.45f) : HintColor;
            PlaceLine(_rosterNames[i], line.Name.X, line.Name.Y, textWidth, line.Name.Size);
            _rosterDetails[i].text = line.Detail.Text;
            _rosterDetails[i].color = line.Blocked ? WarnColor : Dim;
            PlaceLine(_rosterDetails[i], line.Detail.X, line.Detail.Y, textWidth, line.Detail.Size);
            var box = line.Button;
            _rosterButtons[i].Label.text = line.Blocked ? "Unblock" : "Block";
            Box(_rosterButtons[i].Rect, box.X, box.Y, box.Width, box.Height);
            _rosterButtons[i].Show(false, box.Width, box.Height, line.Blocked ? WarnColor : Green);
        }
    }

    /// <summary>Shows the planned lines in a pool of texts and hides the pool's rest.</summary>
    private static void ShowLines(TextMeshProUGUI[] pool, IReadOnlyList<PlanLine> lines, Color color)
    {
        for (var i = 0; i < pool.Length; i++)
        {
            var shown = i < lines.Count;
            SetActive(pool[i].gameObject, shown);
            if (shown)
            {
                var line = lines[i];
                pool[i].text = line.Text;
                pool[i].fontSize = line.Size;
                pool[i].color = line.Dim ? Dim : color;
                PlaceLine(pool[i], line.X, line.Y, InnerWidth, line.Size);
            }
        }
    }

    /// <summary>The player's own colours fill the second row; the + stays while a slot is free.</summary>
    private void ShowCustomSwatches(IReadOnlyList<ShapeColor> colors)
    {
        if (ReferenceEquals(colors, _shownCustom))
        {
            return;
        }

        _shownCustom = colors;
        SetActive(_plus, colors.Count < _customSwatches.Count);
        for (var i = 0; i < _customSwatches.Count; i++)
        {
            SetActive(_customSwatches[i], i < colors.Count);
            if (i < colors.Count)
            {
                _customChips[i].color = colors[i].ToColor32();
            }
        }
    }

    /// <summary>Rings the swatch being drawn with, counting the built-in ones then the custom ones, or none for -1.</summary>
    private void ShowSwatch(int index)
    {
        if (index == _shownSwatch)
        {
            return;
        }

        _shownSwatch = index;
        SetActive(_swatchRing.gameObject, index >= 0);
        if (index >= 0)
        {
            var presets = ShapeColor.Palette.Count;
            var cell = index < presets ? SwatchCell(0, index, _toolRows) : SwatchCell(1, index - presets, _toolRows);
            var inset = (cell.Width - SwatchRing) * 0.5f;
            DrawBox(_swatchRing, cell.X + inset, cell.Y + inset, SwatchRing, SwatchRing, RingColor);
        }
    }

    /// <summary>
    /// Puts the menu left of the map or inside its corner, for the map's rectangle on this screen, and works out how far
    /// down the column may reach.
    /// </summary>
    private void PlaceMenu(DynamicMap map)
    {
        var mapRect = (RectTransform)map.transform;
        mapRect.GetWorldCorners(_corners);
        Vector2 low = MapScreen.ToScreen(_corners[0]), high = MapScreen.ToScreen(_corners[2]);
        (Rect Map, int Width, int Height, float Scale) key = (Rect.MinMaxRect(low.x, low.y, high.x, high.y), (int)MapScreen.Width,
            (int)MapScreen.Height, MenuPlan.ClampScale(_settings.MapToolMenuScale.Value));
        if (_placedFor == key)
        {
            return;
        }

        _placedFor = key;
        var outside = _outside!;
        if (outside.parent != mapRect.parent)
        {
            outside.SetParent(mapRect.parent, false);
        }

        outside.anchorMin = mapRect.anchorMin;
        outside.anchorMax = mapRect.anchorMax;
        outside.pivot = mapRect.pivot;
        outside.sizeDelta = mapRect.sizeDelta;
        outside.anchoredPosition = mapRect.anchoredPosition;
        outside.localRotation = mapRect.localRotation;
        outside.localScale = mapRect.localScale;

        var scale = MapScreen.Scale(mapRect);
        _mapBox = new PixelBox(key.Map.xMin, key.Height - key.Map.yMax, key.Map.width, key.Map.height);
        _pixelsPerDesign = scale;
        _hud = MenuLayout.GameHud(key.Width, key.Height, scale);
        _place = Place(_mapBox, _pixelsPerDesign, key.Scale);
        _panel.SetParent(_place.Outside ? outside : _root, false);
        _panel.localScale = new Vector3(key.Scale, key.Scale, 1f);
        _panel.SetAsLastSibling();
        _authorLabel.Rect.SetAsLastSibling();
        _shownAuthor = null; // the rim is baked at the canvas's scale
        Box(_panel, _place.X, _place.Y, 0f, 0f);
        ColorPanel!.Place(_place.Outside ? PanelMargin : _place.X, _place.Outside ? PanelMargin : _place.Y, key.Scale);
        _areas.Clear();
        _areas.Add(ColorPanel.Area);
        if (!_place.Outside)
        {
            _areas.Add(_bandFill.rectTransform);
            _areas.Add(_bodyFill.rectTransform);
        }

        _dirty = true;
    }

    private void EnsureBuilt(DynamicMap map, IReadOnlyList<MapTool> tools, IReadOnlyList<RailIcon> icons, IReadOnlyList<int> shown)
    {
        if (_root != null && _root.parent == map.transform && _outside != null)
        {
            if (_root.GetSiblingIndex() != _root.parent.childCount - 1)
            {
                _root.SetAsLastSibling();
            }

            if (_outside.parent != null && _outside.GetSiblingIndex() != _outside.parent.childCount - 1)
            {
                _outside.SetAsLastSibling();
            }

            return;
        }

        Reset();
        // Built outside the map and moved onto it below: TextMeshPro sets a text up only once its parents are active, and
        // while a mission loads the map isn't, which would leave that work to the first time each part shows.
        _root = Stretch(NewRect("BaanishMapTools", null));
        _outside = NewRect("BaanishMapToolsOutside", map.transform.parent);

        var catcher = Stretch(NewRect("PointerCatcher", _root));
        catcher.gameObject.AddComponent<Image>().color = Color.clear;
        catcher.GetComponent<CanvasRenderer>().cullTransparentMesh = true; // takes clicks, draws nothing over the map
        Catcher = catcher.gameObject.AddComponent<MapPointerCatcher>();

        _panel = NewRect("Menu", _root);
        _panelHover = _panel.gameObject.AddComponent<MenuHover>();
        _bodyFill = NewGraphic<Image>("BodyGround", _panel, raycast: true);
        _bodyFill.color = Ground;

        var band = NewRect("Band", _panel);
        Box(band, 0f, 0f, 0f, 0f);
        _bandHover = band.gameObject.AddComponent<MenuHover>();
        _bandFill = NewGraphic<PolygonGraphic>("BandGround", band, raycast: true);
        _bandFill.color = Ground;
        _rim = NewGraphic<StrokeGraphic>("Rim", _panel, raycast: false);
        _dividers = NewGraphic<StrokeGraphic>("Dividers", _panel, raycast: false);
        _measure = NewText(_panel, string.Empty, NameSize, FontStyles.Normal, TextAlignmentOptions.Left);
        _measure.color = Color.clear;

        _head = NewCell(_panel, "Tools", RailIcon.Tools, new PixelBox(HL, 0f, HR - HL, BandHeight), 18f, 19f, 3f, 3f, hasKey: false,
            () => Record(MenuCommand.Toggle, 0));
        var headLabel = NewText(_head.Rect, "TOOLS", LabelSize, FontStyles.Bold, TextAlignmentOptions.Center);
        headLabel.color = Green;
        PlaceLine(headLabel, 0f, 30f, HR - HL, LabelSize);
        _headLine = NewGraphic<Image>("OpenLine", _panel, raycast: false);
        _headLine.color = Green;
        Box(_headLine.rectTransform, HL + 6f, 44f, HR - HL - 12f, 2f);

        var bandParts = NewRect("Parts", band);
        Box(bandParts, 0f, 0f, 0f, 0f);
        _band = bandParts.gameObject;
        BuildBand(bandParts);

        var main = NewRect("Main", _panel);
        Box(main, 0f, 0f, 0f, 0f);
        _main = main.gameObject;
        BuildMain(main, tools, icons, shown);

        var page = NewRect("Channels", _panel);
        Box(page, X0, BandHeight, 0f, 0f);
        Channels = new MapChannelsPage(page);
        ColorPanel = new MapColorPanel(_root);
        _root.SetParent(map.transform, false);
        _authorLabel = new OutlinedText("AuthorLabel", _root, new Vector2(0f, 1f), TextAlignmentOptions.TopLeft);
        Box(_authorLabel.Rect, 0f, 0f, 0f, 0f);
        _authorAt = Vector2.zero;
        _authorLabel.Visible = false;
        _settle = 2;
    }

    private void BuildBand(RectTransform band)
    {
        _bandTool = NewGraphic<Image>("Tool", band, raycast: false);
        _bandTool.color = Fade(HudGreen, 0.9f);
        Box(_bandTool.rectTransform, IL, 8f, 32f, 32f);
        _bandIcon = NewGraphic<StrokeGraphic>("Icon", _bandTool.rectTransform, raycast: false);
        _warnIcon = NewGraphic<StrokeGraphic>("WarnIcon", band, raycast: false);
        _drawToLabel = NewText(band, "DRAW TO", LabelSize, FontStyles.Normal, TextAlignmentOptions.Left);
        _drawToLabel.color = Dim;
        _posText = NewText(band, string.Empty, LabelSize, FontStyles.Normal, TextAlignmentOptions.Left);
        _shareText = NewText(band, string.Empty, LabelSize, FontStyles.Normal, TextAlignmentOptions.Left);
        _atcBadge = NewGraphic<Image>("Atc", band, raycast: false);
        _atcBadge.color = Fade(HudGreen, 0.9f);
        var atc = NewText(_atcBadge.rectTransform, "ATC", LabelSize, FontStyles.Normal, TextAlignmentOptions.Center);
        atc.color = Ink;
        Stretch(atc.rectTransform);
        _previous = NewStep(band, "Previous", MenuCommand.StepChannel, -1);
        Box(_previous.Rect, HL - 52f, 22f, 20f, 20f);
        _next = NewStep(band, "Next", MenuCommand.StepChannel, 1);
        Box(_next.Rect, HL - 30f, 22f, 20f, 20f);
        _nameLines = NewLines(band, 2);
    }

    private void BuildMain(RectTransform main, IReadOnlyList<MapTool> tools, IReadOnlyList<RailIcon> icons, IReadOnlyList<int> shown)
    {
        _toolRows = ToolRows(shown.Count);
        for (var slot = 0; slot < _toolRows * 3; slot++)
        {
            var box = ToolCell(slot);
            if (slot < shown.Count)
            {
                var index = shown[slot];
                _toolCells.Add(NewCell(main, tools[index].Name, icons[index], box, box.Height * 0.5f, 24f, 3f, 2f, hasKey: true,
                    () => Record(MenuCommand.Tool, index)));
            }
            else
            {
                var empty = NewText(main, "...", NameSize, FontStyles.Normal, TextAlignmentOptions.Center);
                empty.color = Fade(Green, DisabledOpacity);
                PlaceLine(empty, box.X, box.Y + (box.Height - NameSize - 4f) * 0.5f, box.Width, NameSize);
            }
        }

        _undo = NewAction(main, "Undo", RailIcon.Undo, 0, hasKey: true, MenuCommand.Undo);
        _redo = NewAction(main, "Redo", RailIcon.Redo, 1, hasKey: true, MenuCommand.Redo);
        _clear = NewAction(main, "Clear", RailIcon.Clear, 2, hasKey: false, MenuCommand.Clear);

        for (var i = 0; i < ShapeColor.Palette.Count; i++)
        {
            var index = i;
            NewSwatch(main, "Swatch", SwatchCell(0, i, _toolRows), () => Record(MenuCommand.Swatch, index)).color = ShapeColor.Palette[i].ToColor32();
        }

        // The + stands after the built-in colours and opens the picker for the first free slot.
        var plusCell = SwatchCell(0, ShapeColor.Palette.Count, _toolRows);
        var plus = NewGraphic<PolygonGraphic>("Add", main, raycast: true);
        Box(plus.rectTransform, plusCell.X, plusCell.Y, plusCell.Width, plusCell.Height);
        var plusButton = plus.gameObject.AddComponent<Button>();
        plusButton.transition = Selectable.Transition.None;
        plusButton.navigation = new Navigation { mode = Navigation.Mode.None };
        plusButton.onClick.AddListener(() => Record(MenuCommand.CustomSwatch, _shownCustom?.Count ?? 0));
        var cross = NewGraphic<StrokeGraphic>("Cross", plus.rectTransform, raycast: false);
        var middle = plusCell.Width * 0.5f;
        cross.AddPoint(P(middle - 5f, middle));
        cross.AddPoint(P(middle + 5f, middle));
        cross.EndStroke(false, 0.75f, Green, 0f, Green, Feather);
        cross.AddPoint(P(middle, middle - 5f));
        cross.AddPoint(P(middle, middle + 5f));
        cross.EndStroke(false, 0.75f, Green, 0f, Green, Feather);
        cross.Apply();
        _plus = plus.gameObject;

        for (var i = 0; i < CustomColors.Max; i++)
        {
            var index = i;
            var chip = NewSwatch(main, "CustomSwatch", SwatchCell(1, i, _toolRows), () => Record(MenuCommand.CustomSwatch, index));
            var cell = chip.transform.parent.gameObject;
            cell.AddComponent<MenuRightClick>().Clicked = () => Record(MenuCommand.RemoveCustomSwatch, index);
            _customSwatches.Add(cell);
            _customChips.Add(chip);
        }

        _swatchRing = NewGraphic<StrokeGraphic>("SwatchRing", main, raycast: false);

        _toolName = NewText(main, string.Empty, NameSize, FontStyles.UpperCase, TextAlignmentOptions.Left);
        PlaceLine(_toolName, IL, ToolNameY(_toolRows), InnerWidth, NameSize);
        _counter = NewText(main, string.Empty, NameSize, FontStyles.Normal, TextAlignmentOptions.Right);
        _counter.color = Dim;
        PlaceLine(_counter, IL, ToolNameY(_toolRows), InnerWidth, NameSize);
        _hintLines = NewLines(main, 5);
        for (var i = 0; i < MaxOptions; i++)
        {
            var index = i;
            _options.Add(NewButton(main, "Option", string.Empty, () => Record(MenuCommand.Option, index)));
        }

        _sharingLabel = NewText(main, "SHARING", LabelSize, FontStyles.Normal, TextAlignmentOptions.Left);
        _sharingLabel.color = Dim;
        _sharingSwitch = NewButton(main, "Sharing", "Off", () => Record(MenuCommand.ToggleSharing, 0));
        _channelsButton = NewButton(main, "EditChannels", "Channels", () => Record(MenuCommand.EditChannels, 0));
        _statusLines = NewLines(main, MaxStatusLines);
        _rosterLabel = NewText(main, string.Empty, LabelSize, FontStyles.Normal, TextAlignmentOptions.Left);
        _rosterLabel.color = Dim;
        _rosterNone = NewLines(main, 1);
        _rosterPageText = NewText(main, string.Empty, LabelSize, FontStyles.Normal, TextAlignmentOptions.Center);
        _rosterPageText.color = Green;
        _rosterPrevious = NewStep(main, "PlayersPrevious", MenuCommand.StepPlayers, -1);
        _rosterNext = NewStep(main, "PlayersNext", MenuCommand.StepPlayers, 1);
        _rosterNames = new TextMeshProUGUI[PlayerRoster.PageSize];
        _rosterDetails = new TextMeshProUGUI[PlayerRoster.PageSize];
        _rosterButtons = new OptionButton[PlayerRoster.PageSize];
        for (var i = 0; i < PlayerRoster.PageSize; i++)
        {
            var index = i;
            _rosterNames[i] = NewText(main, string.Empty, NameSize, FontStyles.Normal, TextAlignmentOptions.Left);
            _rosterDetails[i] = NewText(main, string.Empty, LabelSize, FontStyles.Normal, TextAlignmentOptions.Left);
            foreach (var text in new[] { _rosterNames[i], _rosterDetails[i] })
            {
                text.richText = false; // a player's name shows as written
                text.overflowMode = TextOverflowModes.Ellipsis;
            }

            _rosterButtons[i] = NewButton(main, "Block", "Block", () => Record(MenuCommand.BlockPlayer, index));
            _rosterButtons[i].Label.fontSize = LabelSize;
        }

        _broadcastLabel = NewText(main, string.Empty, LabelSize, FontStyles.Normal, TextAlignmentOptions.Left);
        _broadcastLabel.color = Dim;
        _broadcastLines = NewLines(main, MaxChannelLines);
        _receiveLabel = NewText(main, string.Empty, LabelSize, FontStyles.Normal, TextAlignmentOptions.Left);
        _receiveLabel.color = Dim;
        _receiveLines = NewLines(main, MaxChannelLines);
        _atcLabel = NewText(main, "ATC MODE", LabelSize, FontStyles.Normal, TextAlignmentOptions.Left);
        _atcLabel.color = Dim;
        _atcSwitch = NewButton(main, "AtcMode", "Off", () => Record(MenuCommand.ToggleAtc, 0));
    }

    private Cell NewAction(Transform parent, string name, RailIcon icon, int index, bool hasKey, MenuCommand command)
    {
        var box = ActionCell(index, _toolRows);
        return NewCell(parent, name, icon, box, box.Height * 0.5f, 22f, 3f, 2f, hasKey, () => Record(command, 0));
    }

    /// <summary>
    /// A cell: an invisible hit area the size of its box, a fill inset from it that the button fades, a line icon
    /// <paramref name="iconSize"/> design pixels across centred <paramref name="iconY"/> below the box's top, and its key
    /// in the top-left corner.
    /// </summary>
    private Cell NewCell(Transform parent, string name, RailIcon icon, PixelBox box, float iconY, float iconSize, float insetX, float insetY,
        bool hasKey, UnityEngine.Events.UnityAction onClick)
    {
        var hit = NewGraphic<PolygonGraphic>(name, parent, raycast: true);
        var rect = hit.rectTransform;
        Box(rect, box.X, box.Y, box.Width, box.Height);
        var fill = NewGraphic<Image>("Fill", rect, raycast: false);
        fill.color = HudGreen;
        Box(fill.rectTransform, insetX, insetY, box.Width - 2f * insetX, box.Height - 2f * insetY);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = fill;
        button.navigation = new Navigation { mode = Navigation.Mode.None }; // a selected button would take Enter and Space
        button.onClick.AddListener(onClick);
        var strokes = NewGraphic<StrokeGraphic>("Icon", rect, raycast: false);
        TextMeshProUGUI? keyText = null;
        if (hasKey)
        {
            keyText = NewText(rect, string.Empty, LabelSize, FontStyles.Normal, TextAlignmentOptions.Left);
            PlaceLine(keyText, 6f, 3f, box.Width - 6f, LabelSize);
        }

        return new Cell(rect, button, rect.gameObject.AddComponent<MenuHover>(), strokes, icon, P(box.Width * 0.5f, iconY), iconSize / 24f,
            keyText);
    }

    /// <summary>A colour's cell with its chip, which the caller colours.</summary>
    private static Image NewSwatch(Transform parent, string name, PixelBox box, UnityEngine.Events.UnityAction onClick)
    {
        var cell = NewGraphic<PolygonGraphic>(name, parent, raycast: true);
        Box(cell.rectTransform, box.X, box.Y, box.Width, box.Height);
        var button = cell.gameObject.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(onClick);
        var chip = NewGraphic<Image>("Chip", cell.rectTransform, raycast: false);
        Box(chip.rectTransform, (box.Width - SwatchChip) * 0.5f, (box.Height - SwatchChip) * 0.5f, SwatchChip, SwatchChip);
        return chip;
    }

    /// <summary>A text button: outlined, or filled when it shows what is picked.</summary>
    private OptionButton NewButton(Transform parent, string name, string text, UnityEngine.Events.UnityAction onClick)
    {
        var rect = NewRect(name, parent);
        var fill = rect.gameObject.AddComponent<Image>();
        fill.color = HudGreen;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = fill;
        button.navigation = new Navigation { mode = Navigation.Mode.None }; // a selected button would take Enter and Space
        button.onClick.AddListener(onClick);
        var border = NewGraphic<StrokeGraphic>("Border", rect, raycast: false);
        var label = NewText(rect, text, NameSize, FontStyles.Normal, TextAlignmentOptions.Center);
        Stretch(label.rectTransform);
        return new OptionButton(rect, button, border, label);
    }

    /// <summary>A step button, of the band or the PLAYERS roster: a 20 pixel box with a triangle pointing the way it steps.</summary>
    private StepButton NewStep(Transform parent, string name, MenuCommand command, int steps)
    {
        var hit = NewGraphic<PolygonGraphic>(name, parent, raycast: true);
        var rect = hit.rectTransform;
        Box(rect, 0f, 0f, 20f, 20f);
        var button = rect.gameObject.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => Record(command, steps));
        var fill = NewGraphic<Image>("Fill", rect, raycast: false);
        fill.color = Fade(HudGreen, 0.9f);
        Stretch(fill.rectTransform);
        var outline = NewGraphic<StrokeGraphic>("Outline", rect, raycast: false);
        DrawBox(outline, 0f, 0f, 20f, 20f, Rim);
        var triangle = NewGraphic<PolygonGraphic>("Triangle", rect, raycast: false);
        Box(triangle.rectTransform, 0f, 0f, 20f, 20f);
        var tip = 10f + 3.5f * steps;
        var back = 10f - 3.5f * steps;
        triangle.SetPoints(P(back, 5.5f), P(tip, 10f), P(back, 14.5f));
        return new StepButton(rect, rect.gameObject.AddComponent<MenuHover>(), fill, outline, triangle);
    }

    private TextMeshProUGUI[] NewLines(Transform parent, int count)
    {
        var lines = new TextMeshProUGUI[count];
        for (var i = 0; i < count; i++)
        {
            lines[i] = NewText(parent, string.Empty, NameSize, FontStyles.Normal, TextAlignmentOptions.Left);
        }

        return lines;
    }

    private TextMeshProUGUI NewText(Transform parent, string text, float size, FontStyles extra, TextAlignmentOptions alignment)
    {
        var label = NewRect("Text", parent).gameObject.AddComponent<TextMeshProUGUI>();
        label.raycastTarget = false;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.alignment = alignment;
        label.fontSize = size;
        label.fontStyle = extra;
        label.color = HintColor;
        label.text = text;
        _texts.Add((label, extra));
        return label;
    }

    private void Record(MenuCommand command, int index) => _command = (command, index);

    /// <summary>The swatch showing <paramref name="color"/>, counting the built-in ones then the custom ones, or -1.</summary>
    private static int IndexOf(ShapeColor color, IReadOnlyList<ShapeColor> customColors)
    {
        for (var i = 0; i < ShapeColor.Palette.Count; i++)
        {
            if (ShapeColor.Palette[i] == color)
            {
                return i;
            }
        }

        for (var i = 0; i < customColors.Count; i++)
        {
            if (customColors[i] == color)
            {
                return ShapeColor.Palette.Count + i;
            }
        }

        return -1;
    }

    /// <summary>Stores a value and says whether it differed from what was there.</summary>
    private static bool Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        return true;
    }

    /// <summary>A design-pixel point, measured right and down from the parent's top-left corner, in canvas units.</summary>
    private static Vector2 P(float x, float y) => new(x, -y);

    /// <summary>Places a rect by its top-left corner and size, in design pixels.</summary>
    private static void Box(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = P(x, y);
        rect.sizeDelta = new Vector2(width, height);
    }

    /// <summary>Places a line of text by its left edge and top; its box is 4 design pixels taller than its size.</summary>
    private static void PlaceLine(TextMeshProUGUI text, float x, float y, float width, float size) =>
        Box(text.rectTransform, x, y, width, size + 4f);

    /// <summary>A 1 pixel rectangle outline; the points are its centreline.</summary>
    private static void DrawBox(StrokeGraphic graphic, float x, float y, float width, float height, Color color)
    {
        graphic.Clear();
        graphic.AddPoint(P(x, y));
        graphic.AddPoint(P(x + width, y));
        graphic.AddPoint(P(x + width, y + height));
        graphic.AddPoint(P(x, y + height));
        graphic.EndStroke(true, 0.5f, color, 0f, color, Feather);
        graphic.Apply();
    }

    private static void EndLine(StrokeGraphic graphic, Color color) => graphic.EndStroke(false, 0.5f, color, 0f, color, Feather);

    private static T NewGraphic<T>(string name, Transform parent, bool raycast)
        where T : Graphic
    {
        var graphic = NewRect(name, parent).gameObject.AddComponent<T>();
        graphic.raycastTarget = raycast;
        return graphic;
    }

    private static RectTransform NewRect(string name, Transform? parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static RectTransform Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    private static void SetActive(GameObject target, bool active)
    {
        if (target.activeSelf != active)
        {
            target.SetActive(active);
        }
    }

    private static Color Rgb(int hex, float alpha) =>
        new(((hex >> 16) & 255) / 255f, ((hex >> 8) & 255) / 255f, (hex & 255) / 255f, alpha);

    private static Color Fade(Color color, float alpha) => new(color.r, color.g, color.b, alpha);

    /// <summary>A button's tint over its fill, as opacities at rest, under the pointer and pressed.</summary>
    private static ColorBlock Look(float normal, float highlighted, float pressed) => new()
    {
        normalColor = new Color(1f, 1f, 1f, normal),
        highlightedColor = new Color(1f, 1f, 1f, highlighted),
        pressedColor = new Color(1f, 1f, 1f, pressed),
        selectedColor = new Color(1f, 1f, 1f, normal),
        disabledColor = Color.clear,
        colorMultiplier = 1f,
        fadeDuration = 0.05f,
    };

    /// <summary>A cell with a line icon: the Tools button, a tool, or an action.</summary>
    private sealed class Cell
    {
        private readonly Button _button;
        private readonly StrokeGraphic _icon;
        private readonly RailIcon _kind;
        private readonly Vector2 _iconCenter;
        private readonly float _iconScale;
        private readonly TextMeshProUGUI? _key;
        private int _look = -1;

        public Cell(RectTransform rect, Button button, MenuHover hover, StrokeGraphic icon, RailIcon kind, Vector2 iconCenter, float iconScale,
            TextMeshProUGUI? key)
        {
            Rect = rect;
            _button = button;
            Hover = hover;
            _icon = icon;
            _kind = kind;
            _iconCenter = iconCenter;
            _iconScale = iconScale;
            _key = key;
        }

        public RectTransform Rect { get; }

        public MenuHover Hover { get; }

        /// <summary>Shows the key bound to the cell now, which the player can change while the game runs.</summary>
        public void SetKey(string key) => _key!.text = key;

        /// <summary>Draws the cell picked (ink on a solid fill), ready, or switched off and faint. Redraws only on a change.</summary>
        public bool Show(bool picked, bool interactable)
        {
            var look = picked ? 0 : interactable ? 1 : 2;
            if (look == _look)
            {
                return false;
            }

            _look = look;
            _button.interactable = interactable;
            _button.colors = picked ? PickedLook : CellLook;
            var opacity = interactable ? 1f : DisabledOpacity;
            RailIcons.Draw(_icon, _kind, _iconCenter, _iconScale, Feather, picked ? Ink : Fade(Green, opacity));
            if (_key != null)
            {
                _key.color = picked ? Ink : Fade(Green, DimOpacity * opacity);
                return true;
            }

            return false;
        }
    }

    /// <summary>A text button, drawn at the size its layout gave it.</summary>
    private sealed class OptionButton
    {
        private readonly Button _button;
        private readonly StrokeGraphic _border;

        public OptionButton(RectTransform rect, Button button, StrokeGraphic border, TextMeshProUGUI label)
        {
            Rect = rect;
            _button = button;
            _border = border;
            Label = label;
        }

        public RectTransform Rect { get; }

        public TextMeshProUGUI Label { get; }

        public void Show(bool picked, float width, float height) => Show(picked, width, height, Green);

        /// <summary>Like <see cref="Show(bool, float, float)"/>, with the label and border in <paramref name="accent"/> while not picked.</summary>
        public void Show(bool picked, float width, float height, Color accent)
        {
            _button.colors = picked ? PickedLook : CellLook;
            Label.color = picked ? Ink : accent;
            DrawBox(_border, 0f, 0f, width, height, Fade(picked ? Green : accent, picked ? 0.9f : 0.45f));
        }
    }

    /// <summary>A step button, which fills and turns its triangle to ink under the pointer.</summary>
    private sealed class StepButton
    {
        private readonly MenuHover _hover;
        private readonly Image _fill;
        private readonly StrokeGraphic _outline;
        private readonly PolygonGraphic _triangle;
        private int _look = -1;

        public StepButton(RectTransform rect, MenuHover hover, Image fill, StrokeGraphic outline, PolygonGraphic triangle)
        {
            Rect = rect;
            _hover = hover;
            _fill = fill;
            _outline = outline;
            _triangle = triangle;
        }

        public RectTransform Rect { get; }

        public void Show()
        {
            var look = _hover.Hovered ? 1 : 0;
            if (look == _look)
            {
                return;
            }

            _look = look;
            _fill.enabled = look == 1;
            _outline.enabled = look == 0;
            _triangle.color = look == 1 ? Ink : Green;
        }
    }
}
