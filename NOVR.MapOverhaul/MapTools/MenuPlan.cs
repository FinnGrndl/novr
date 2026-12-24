using System;
using System.Collections.Generic;
using System.Numerics;
using NoMapOverhaul.Sharing;

namespace NoMapOverhaul.MapTools;

/// <summary>Measures the width of one line of text set at a font size, both in design pixels.</summary>
internal delegate float MeasureText(string text, float size);

/// <summary>One line of the menu's text, placed by the line's left edge and top in design pixels.</summary>
internal readonly struct PlanLine
{
    public PlanLine(string text, float x, float y, float size, bool dim)
    {
        Text = text;
        X = x;
        Y = y;
        Size = size;
        Dim = dim;
    }

    /// <summary>The line as it is drawn.</summary>
    public string Text { get; }

    /// <summary>The line's left edge, in design pixels from the menu's origin.</summary>
    public float X { get; }

    /// <summary>The line's top edge, in design pixels from the menu's origin.</summary>
    public float Y { get; }

    /// <summary>The font size, in design pixels.</summary>
    public float Size { get; }

    /// <summary>Whether the line is drawn in the dim colour rather than the ordinary text colour.</summary>
    public bool Dim { get; }
}

/// <summary>Where the menu's origin goes: outside the map, or kept a little inside its top-left corner.</summary>
internal readonly struct MenuPlace
{
    public MenuPlace(bool outside, float x, float y)
    {
        Outside = outside;
        X = x;
        Y = y;
    }

    /// <summary>Whether the menu sits outside the map rather than over it.</summary>
    public bool Outside { get; }

    /// <summary>The origin's x, in design pixels from the map's top-left corner.</summary>
    public float X { get; }

    /// <summary>The origin's y, in design pixels from the map's top-left corner.</summary>
    public float Y { get; }
}

/// <summary>How much of the menu is drawn: the Tools button alone, the band beside it, or the body below both.</summary>
internal enum MenuShape
{
    /// <summary>The closed menu, just the Tools button.</summary>
    Head,

    /// <summary>The Tools button with the band that names what is being drawn to.</summary>
    Band,

    /// <summary>The band with the open body of tools and sharing.</summary>
    Open,
}

/// <summary>What the sharing row says about the local drawing's reach.</summary>
internal enum ShareState
{
    /// <summary>Not sharing, or not drawing to a channel.</summary>
    Off,

    /// <summary>Only receiving other players' drawings.</summary>
    ReceiveOnly,

    /// <summary>Drawing to a channel, but not connected yet.</summary>
    Waiting,

    /// <summary>Drawing to a channel and connected.</summary>
    On,
}

/// <summary>The band's text: what is being drawn to, wrapped to the room beside the Tools head.</summary>
internal sealed class BandPlan
{
    public BandPlan(float textX, float nameWidth, IReadOnlyList<PlanLine> name)
    {
        TextX = textX;
        NameWidth = nameWidth;
        Name = name;
    }

    /// <summary>The left edge the band's text starts at, in design pixels.</summary>
    public float TextX { get; }

    /// <summary>The width the name is wrapped to, in design pixels.</summary>
    public float NameWidth { get; }

    /// <summary>The name's lines, at most two.</summary>
    public IReadOnlyList<PlanLine> Name { get; }
}

/// <summary>One player on the PLAYERS roster: the name, the line under it, and the Block or Unblock button.</summary>
internal readonly struct RosterLine
{
    public RosterLine(PlanLine name, PlanLine detail, PixelBox button, bool blocked)
    {
        Name = name;
        Detail = detail;
        Button = button;
        Blocked = blocked;
    }

    public PlanLine Name { get; }

    public PlanLine Detail { get; }

    public PixelBox Button { get; }

    public bool Blocked { get; }
}

/// <summary>The open body's text and boxes, laid out downward from the tool grid to the panel's bottom edge.</summary>
internal sealed class MainPlan
{
    public MainPlan(IReadOnlyList<PlanLine> hint, IReadOnlyList<PixelBox> options, float sharingTop,
        IReadOnlyList<PlanLine> status, float broadcastLabelY, IReadOnlyList<PlanLine> broadcast, float receiveLabelY,
        IReadOnlyList<PlanLine> receive, float atcTop, float bottom, float rosterLabelY, IReadOnlyList<RosterLine> roster,
        IReadOnlyList<PlanLine> rosterNone, string rosterPage, float pagerY)
    {
        RosterLabelY = rosterLabelY;
        Roster = roster;
        RosterNone = rosterNone;
        RosterPage = rosterPage;
        PagerY = pagerY;
        Hint = hint;
        Options = options;
        SharingTop = sharingTop;
        Status = status;
        BroadcastLabelY = broadcastLabelY;
        Broadcast = broadcast;
        ReceiveLabelY = receiveLabelY;
        Receive = receive;
        AtcTop = atcTop;
        Bottom = bottom;
    }

    /// <summary>The tool's hint, wrapped to the inner width.</summary>
    public IReadOnlyList<PlanLine> Hint { get; }

    /// <summary>The tool's buttons, in order, wrapping to further rows where a row runs out.</summary>
    public IReadOnlyList<PixelBox> Options { get; }

    /// <summary>The shared top edge the sharing row and the channel lists flow from, in design pixels.</summary>
    public float SharingTop { get; }

    /// <summary>The sharing status, wrapped to at most three lines.</summary>
    public IReadOnlyList<PlanLine> Status { get; }

    /// <summary>The top edge of the PLAYERS label, or -1 while sharing is off and the menu doesn't list them.</summary>
    public float RosterLabelY { get; }

    /// <summary>The players on the shown page.</summary>
    public IReadOnlyList<RosterLine> Roster { get; }

    /// <summary>"none" when nobody is paired; no lines otherwise.</summary>
    public IReadOnlyList<PlanLine> RosterNone { get; }

    /// <summary>The shown page and the page count, as "1/2", or empty when the roster fits on one page.</summary>
    public string RosterPage { get; }

    /// <summary>The top edge of the page arrows, beside the PLAYERS label.</summary>
    public float PagerY { get; }

    /// <summary>The top edge of the broadcast label.</summary>
    public float BroadcastLabelY { get; }

    /// <summary>The broadcast channel's names, or "none".</summary>
    public IReadOnlyList<PlanLine> Broadcast { get; }

    /// <summary>The top edge of the receive label.</summary>
    public float ReceiveLabelY { get; }

    /// <summary>The receiving channels' names, or "none".</summary>
    public IReadOnlyList<PlanLine> Receive { get; }

    /// <summary>The top edge of the ATC mode row, under the channel lists.</summary>
    public float AtcTop { get; }

    /// <summary>The bottom edge of the panel, below the ATC mode row.</summary>
    public float Bottom { get; }
}

/// <summary>
/// The map tools menu's layout in design pixels from its origin: the column and head edges, the tool, action and swatch
/// cells, the band's name, the open body's flow, where the menu sits, and the panel's outline.
/// </summary>
internal static class MenuPlan
{
    /// <summary>The panel's left edge.</summary>
    public const float X0 = -290f;

    /// <summary>The body's right edge.</summary>
    public const float XR = -82f;

    /// <summary>The Tools head's left edge.</summary>
    public const float HL = -56f;

    /// <summary>The Tools head's right edge.</summary>
    public const float HR = -8f;

    /// <summary>The body's inner left edge.</summary>
    public const float IL = -282f;

    /// <summary>The body's inner right edge.</summary>
    public const float IR = -90f;

    /// <summary>The inner width the body's text wraps to.</summary>
    public const float InnerWidth = 192f;

    /// <summary>The head row's height.</summary>
    public const float BandHeight = 48f;

    /// <summary>The body's bottom edge when it shows the channel editor instead of a tool.</summary>
    public const float ChannelsBottom = 476f;

    /// <summary>The size of a tool name or channel name.</summary>
    public const float NameSize = 13f;

    /// <summary>The size of the sharing status.</summary>
    public const float StatusSize = 11f;
    public const int MaxStatusLines = 3;

    /// <summary>The size of a section label.</summary>
    public const float LabelSize = 10f;

    /// <summary>The panel's left edge when the menu sits inside the map, in design pixels from the map's left edge.</summary>
    public const float InsideLeft = 32f;

    /// <summary>The origin's y when the menu sits inside the map, 38 design pixels down from its top edge.</summary>
    public const float InsideY = 38f;

    /// <summary>The most lines a channel list takes: three names of two lines each.</summary>
    public const int MaxChannelLines = 6;

    /// <summary>A PLAYERS roster row: the name over the line about their channels.</summary>
    public const float RosterRowHeight = 32f;

    /// <summary>The Block and Unblock button, wide enough for Unblock; the name and its line stop short of it.</summary>
    public const float RosterButtonWidth = 56f;

    /// <summary>The gap kept between the panel and the screen's left edge.</summary>
    public const float ScreenGap = 4f;

    /// <summary>The smallest menu scale, which draws the menu at its size before it followed the game's UI.</summary>
    public const float MinScale = 0.75f;

    /// <summary>
    /// The largest menu scale. A full column can run off the bottom of the screen at larger scales.
    /// </summary>
    public const float MaxScale = 1.5f;

    /// <summary>The Menu scale setting held between <see cref="MinScale"/> and <see cref="MaxScale"/>.</summary>
    public static float ClampScale(float scale) => Math.Clamp(scale, MinScale, MaxScale);

    /// <summary>
    /// Wraps text to a width, one line per run of words, breaking a word that is wider than the width at the last
    /// character that fits. Past <paramref name="maxLines"/> the last kept line ends in "..".
    /// </summary>
    public static List<string> Wrap(string text, float size, float width, int maxLines, MeasureText measure) =>
        WrapText(text, size, width, maxLines, measure, false);

    /// <summary>
    /// Wraps a name to a width like <see cref="Wrap"/>, keeping a word together where it can and breaking it after a
    /// hyphen, underscore or dot before breaking it anywhere.
    /// </summary>
    public static List<string> WrapName(string text, float size, float width, int maxLines, MeasureText measure) =>
        WrapText(text, size, width, maxLines, measure, true);

    /// <summary>
    /// Places the menu, drawn at <paramref name="scale"/> times its design size, outside the map when its left edge clears
    /// the screen, otherwise a little inside the map's top-left corner.
    /// </summary>
    public static MenuPlace Place(PixelBox map, float pixelsPerDesign, float scale)
    {
        if (map.X + (X0 * scale - ScreenGap) * pixelsPerDesign >= 0f)
        {
            return new MenuPlace(true, 0f, 0f);
        }

        return new MenuPlace(false, InsideLeft - X0 * scale, InsideY);
    }

    /// <summary>The panel's outline for a shape, clockwise from the head's top-left corner.</summary>
    public static Vector2[] Outline(MenuShape shape, float bottom)
    {
        if (shape == MenuShape.Head)
        {
            return new Vector2[]
            {
                new(HL, 0f), new(HR - 6f, 0f), new(HR, 6f), new(HR, BandHeight), new(HL, BandHeight),
            };
        }

        if (shape == MenuShape.Band)
        {
            return new Vector2[]
            {
                new(X0, 0f), new(HR - 6f, 0f), new(HR, 6f), new(HR, BandHeight), new(X0, BandHeight),
            };
        }

        return new Vector2[]
        {
            new(X0, 0f), new(HR - 6f, 0f), new(HR, 6f), new(HR, BandHeight), new(XR, BandHeight), new(XR, bottom),
            new(X0, bottom),
        };
    }

    /// <summary>The most tools the grid holds: four rows of three.</summary>
    public const int ToolSlots = 12;

    /// <summary>
    /// The tool grid's rows for <paramref name="shownTools"/> tools, one to four: just enough rows, so hiding tools pulls
    /// the rest of the column up and a fourth row appears only for a tenth tool. Cells past the last tool show as empty.
    /// </summary>
    public static int ToolRows(int shownTools) => Math.Clamp((shownTools + 2) / 3, 1, ToolSlots / 3);

    /// <summary>The bottom edge of a tool grid of <paramref name="toolRows"/> rows, which the rest of the column hangs from.</summary>
    public static float ToolsBottom(int toolRows) => 54f + 34f * toolRows;

    /// <summary>A tool cell's box, numbered left to right in rows of three.</summary>
    public static PixelBox ToolCell(int index) =>
        new(IL + 64f * (index % 3), 54f + 34f * (index / 3), 64f, 34f);

    /// <summary>An action cell's box under a tool grid of <paramref name="toolRows"/> rows: Undo, Redo, then Clear.</summary>
    public static PixelBox ActionCell(int index, int toolRows) => new(IL + 64f * index, ToolsBottom(toolRows) + 8f, 64f, 32f);

    /// <summary>A swatch cell's box: the built-in colours in row 0, the custom ones in row 1.</summary>
    public static PixelBox SwatchCell(int row, int index, int toolRows) =>
        new(IL + 22f * index, ToolsBottom(toolRows) + 50f + 22f * row, 22f, 22f);

    /// <summary>The top edge of the picked tool's name, under the swatches.</summary>
    public static float ToolNameY(int toolRows) => ToolsBottom(toolRows) + 106f;

    /// <summary>
    /// The tools the menu shows, by index in rail order, filling the grid's cells from the first with no gaps. Hiding is
    /// a menu choice only: a hidden tool's drawings stay on the map and are shared as before. With every tool hidden the
    /// first stays, so the Tools button always opens on a tool.
    /// </summary>
    public static int[] ShownTools(IReadOnlyList<bool> shown)
    {
        var tools = new List<int>(shown.Count);
        for (var i = 0; i < shown.Count && tools.Count < ToolSlots; i++)
        {
            if (shown[i])
            {
                tools.Add(i);
            }
        }

        return tools.Count > 0 ? tools.ToArray() : new[] { 0 };
    }

    /// <summary>The tool the Tools button opens on: <paramref name="last"/> while it's shown, else the first shown tool.</summary>
    public static int OpeningTool(IReadOnlyList<int> shown, int last)
    {
        for (var i = 0; i < shown.Count; i++)
        {
            if (shown[i] == last)
            {
                return last;
            }
        }

        return shown[0];
    }

    /// <summary>
    /// The first shown tool whose key is down, or -1. Only shown tools are asked, so a hidden tool's key does nothing and a
    /// key it shares with a shown tool picks the shown one. A click-only tool's <paramref name="keyDown"/> is always false.
    /// </summary>
    public static int KeyedTool(IReadOnlyList<int> shown, Func<int, bool> keyDown)
    {
        for (var i = 0; i < shown.Count; i++)
        {
            if (keyDown(shown[i]))
            {
                return shown[i];
            }
        }

        return -1;
    }

    /// <summary>
    /// The band's text, starting past the armed tool's icon, with the name wrapped to the room before the step buttons or
    /// the sharing label.
    /// </summary>
    public static BandPlan Band(bool toolArmed, bool steps, string drawTo, MeasureText measure)
    {
        var textX = toolArmed ? IL + 36f : IL;
        var nameWidth = (steps ? HL - 58f : HL - 10f) - textX;
        var lines = WrapName(drawTo, NameSize, nameWidth, 2, measure);
        var name = new List<PlanLine>(lines.Count);
        for (var n = 0; n < lines.Count; n++)
        {
            name.Add(new PlanLine(lines[n], textX, lines.Count > 1 ? 19f + 13f * n : 23f, NameSize, false));
        }

        return new BandPlan(textX, nameWidth, name);
    }

    /// <summary>
    /// The open body's flow below the swatches: the hint, the tool's buttons, the sharing status,
    /// then the PLAYERS roster's page <paramref name="rosterPage"/> when <paramref name="roster"/> isn't null, then the broadcast and
    /// receive lists, then the ATC mode switch.
    /// </summary>
    public static MainPlan Body(int toolRows, string hint, IReadOnlyList<string> options, string status, IReadOnlyList<string> broadcast,
        IReadOnlyList<string> receive, MeasureText measure, IReadOnlyList<RosterRow>? roster = null, int rosterPage = 0)
    {
        var hintTop = ToolNameY(toolRows) + 20f;
        var hintLines = Wrap(hint, NameSize, InnerWidth, 5, measure);
        var planHint = new List<PlanLine>(hintLines.Count);
        for (var n = 0; n < hintLines.Count; n++)
        {
            planHint.Add(new PlanLine(hintLines[n], IL, hintTop + 17f * n, NameSize, false));
        }

        var y = hintLines.Count == 0 ? hintTop : hintTop + 17f * hintLines.Count + 6f;

        var optionBoxes = new List<PixelBox>(options.Count);
        var x = IL;
        foreach (var label in options)
        {
            var width = Math.Max(32f, measure(label, NameSize) + 16f);
            if (x > IL && x + width > IR)
            {
                x = IL;
                y += 32f;
            }

            optionBoxes.Add(new PixelBox(x, y, width, 28f));
            x += width + 6f;
        }

        if (options.Count > 0)
        {
            y += 28f + 8f;
        }

        var sharingTop = y;

        var statusLines = Wrap(status, StatusSize, InnerWidth, MaxStatusLines, measure);
        var planStatus = new List<PlanLine>(statusLines.Count);
        for (var n = 0; n < statusLines.Count; n++)
        {
            planStatus.Add(new PlanLine(statusLines[n], IL, sharingTop + 50f + 14f * n, StatusSize, false));
        }

        y = sharingTop + 50f + 14f * statusLines.Count + 6f;

        var rosterLabelY = -1f;
        var rosterLines = new List<RosterLine>();
        var rosterNone = new List<PlanLine>();
        var pageText = string.Empty;
        var pagerY = 0f;
        if (roster != null)
        {
            var pages = PlayerRoster.Pages(roster.Count);
            if (pages > 1)
            {
                pageText = (rosterPage + 1) + "/" + pages;
                pagerY = y;
                rosterLabelY = y + 5f;
                y += 24f;
            }
            else
            {
                rosterLabelY = y;
                y += 13f;
            }

            if (roster.Count == 0)
            {
                rosterNone.Add(new PlanLine("none", IL, y, NameSize, false));
                y += 15f;
            }

            for (var i = rosterPage * PlayerRoster.PageSize; i < Math.Min(roster.Count, (rosterPage + 1) * PlayerRoster.PageSize); i++)
            {
                var row = roster[i];
                var width = InnerWidth - RosterButtonWidth - 6f;
                rosterLines.Add(new RosterLine(new PlanLine(OneLine(row.Name, NameSize, width, measure), IL, y + 1f, NameSize, false),
                    new PlanLine(OneLine(row.Detail, LabelSize, width, measure), IL, y + 17f, LabelSize, true),
                    new PixelBox(IR - RosterButtonWidth, y + 5f, RosterButtonWidth, 20f), row.Blocked));
                y += RosterRowHeight;
            }

            y += 6f;
        }

        var broadcastLabelY = y;
        y += 13f;
        var broadcastLines = ChannelLines(broadcast, y, measure);
        y += 15f * broadcastLines.Count + 6f;

        var receiveLabelY = y;
        y += 13f;
        var receiveLines = ChannelLines(receive, y, measure);
        y += 15f * receiveLines.Count + 6f;

        var atcTop = y;
        y += 44f;

        return new MainPlan(planHint, optionBoxes, sharingTop, planStatus, broadcastLabelY, broadcastLines,
            receiveLabelY, receiveLines, atcTop, y + 4f, rosterLabelY, rosterLines, rosterNone, pageText, pagerY);
    }

    public static string WithVersionWarning(string status, int count) =>
        count > 0 ? $"{count} teammate(s) on another mod version. {status}" : status;

    /// <summary>What the sharing row says about the local drawing's reach.</summary>
    /// <summary>
    /// The channel the always-on Draw to indicator names, or empty to hide it: nothing to name while the indicator is off,
    /// sharing is off, or drawings stay local (no broadcast channel, or the channel lists don't parse).
    /// </summary>
    public static string DrawTo(bool shown, bool sharingOn, string drawingChannel) => shown && sharingOn ? drawingChannel : string.Empty;

    public static ShareState Share(bool enabled, bool drawsToChannel, bool receives, bool connected)
    {
        if (!enabled)
        {
            return ShareState.Off;
        }

        if (!drawsToChannel && receives)
        {
            return ShareState.ReceiveOnly;
        }

        return connected ? ShareState.On : ShareState.Waiting;
    }

    private static List<string> WrapText(string text, float size, float width, int maxLines, MeasureText measure, bool name)
    {
        var lines = new List<string>();
        var current = string.Empty;
        foreach (var source in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var word = source;
            while (true)
            {
                var trial = current.Length == 0 ? word : current + " " + word;
                if (measure(trial, size) <= width)
                {
                    current = trial;
                    break;
                }

                if (current.Length > 0)
                {
                    lines.Add(current);
                    current = string.Empty;
                    continue;
                }

                var (piece, tail) = name ? SplitPiece(word, size, width, measure) : SplitFitting(word, size, width, measure);
                if (piece.Length == 0)
                {
                    piece = word.Substring(0, 1);
                    tail = word.Substring(1);
                }

                lines.Add(piece);
                if (tail.Length == 0)
                {
                    break;
                }

                word = tail;
            }
        }

        if (current.Length > 0)
        {
            lines.Add(current);
        }

        if (lines.Count <= maxLines)
        {
            return lines;
        }

        lines.RemoveRange(maxLines, lines.Count - maxLines);
        var last = lines[maxLines - 1];
        while (last.Length > 0 && measure(last + "..", size) > width)
        {
            last = last.Substring(0, last.Length - 1);
        }

        lines[maxLines - 1] = last + "..";
        return lines;
    }

    /// <summary>The longest start of a word that fits, and the rest of it.</summary>
    private static (string Piece, string Tail) SplitFitting(string word, float size, float width, MeasureText measure)
    {
        var n = word.Length;
        while (n > 1 && measure(word.Substring(0, n), size) > width)
        {
            n--;
        }

        return (word.Substring(0, n), word.Substring(n));
    }

    /// <summary>
    /// The longest start of a name that fits, cut after the last hyphen, underscore or dot inside it where there is one,
    /// and the rest of the name.
    /// </summary>
    private static (string Piece, string Tail) SplitPiece(string word, float size, float width, MeasureText measure)
    {
        var n = word.Length;
        while (n > 1 && measure(word.Substring(0, n), size) > width)
        {
            n--;
        }

        for (var i = n; i > 0; i--)
        {
            var c = word[i - 1];
            if (c == '-' || c == '_' || c == '.')
            {
                return (word.Substring(0, i), word.Substring(i));
            }
        }

        return (word.Substring(0, n), word.Substring(n));
    }

    /// <summary>
    /// A channel block's lines from its first line's top edge: "none", or one per wrapped name with a count of the rest
    /// past three names, <see cref="MaxChannelLines"/> at most.
    /// </summary>
    /// <summary>Text cut to one line of a width, ending in ".." when it doesn't fit.</summary>
    private static string OneLine(string text, float size, float width, MeasureText measure)
    {
        var lines = Wrap(text, size, width, 1, measure);
        return lines.Count == 0 ? string.Empty : lines[0];
    }

    private static List<PlanLine> ChannelLines(IReadOnlyList<string> names, float top, MeasureText measure)
    {
        var lines = new List<PlanLine>();
        if (names.Count == 0)
        {
            lines.Add(new PlanLine("none", IL, top, NameSize, false));
            return lines;
        }

        var shown = names.Count > 3 ? 2 : names.Count;
        for (var i = 0; i < shown; i++)
        {
            foreach (var line in WrapName(names[i], NameSize, InnerWidth, 2, measure))
            {
                lines.Add(new PlanLine(line, IL, top + 15f * lines.Count, NameSize, false));
            }
        }

        if (names.Count > shown)
        {
            lines.Add(new PlanLine($"+{names.Count - shown} more", IL, top + 15f * lines.Count, StatusSize, true));
        }

        return lines;
    }
}
