namespace NoMapOverhaul.MapTools;

/// <summary>
/// One line of a label's text in a colour of its own, such as a track's emergency line. Labels carry no rich text, so
/// the line is named by its own text and the drawing colours that line's glyphs.
/// </summary>
public readonly struct LineAccent
{
    public LineAccent(int line, ShapeColor color)
    {
        Line = line;
        Color = color;
    }

    /// <summary>The line's index in the text, 0 for its first line.</summary>
    public int Line { get; }

    public ShapeColor Color { get; }

    /// <summary>
    /// The last line of <paramref name="text"/>, split on line breaks, whose text is exactly <paramref name="line"/>,
    /// in <paramref name="color"/>. Null without a line or colour, or when no line matches.
    /// </summary>
    public static LineAccent? Find(string text, string? line, ShapeColor? color)
    {
        if (line == null || color == null)
        {
            return null;
        }

        var lines = text.Split('\n');
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            if (lines[i] == line)
            {
                return new LineAccent(i, color.Value);
            }
        }

        return null;
    }
}
