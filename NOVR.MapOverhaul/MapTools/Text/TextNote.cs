using NoMapOverhaul.MapTools.BearingRange;

namespace NoMapOverhaul.MapTools.Text;

/// <summary>A note's text size, picked with the Text tool's buttons. M is the TextSize setting, and every note was M before sizes.</summary>
public enum NoteSize : byte
{
    S,
    M,
    L,
    XL,
}

/// <summary>
/// A typed note, centred on a fixed point or beside a unit's icon. A note on a unit follows the unit as its icon does,
/// and a lost unit leaves it where the unit was last known, saying so. A fixed note keeps the ground height under it,
/// so the 3D view can pin it to the terrain.
/// </summary>
public sealed class TextNote : MapShape
{
    /// <param name="elevation">Ground height under a fixed note, for its 3D label. A note on a unit uses the unit's altitude.</param>
    public TextNote(MapPoint at, float elevation, string text, ShapeColor color, NoteSize size = NoteSize.M)
        : base(color)
    {
        At = at;
        Elevation = elevation;
        Text = text;
        Size = size;
        LostText = text + MeasureLabel.LostLine;
    }

    public MapPoint At { get; }

    public float Elevation { get; }

    public string Text { get; }

    public NoteSize Size { get; }

    /// <summary>The text with the lost line under it, built once, since a note on a unit draws ten times a second.</summary>
    public string LostText { get; }

    public override MapShape WithColor(ShapeColor color) => new TextNote(At, Elevation, Text, color, Size);

    /// <summary>
    /// A size's text as a multiple of the TextSize setting. S stays at 8 icon units, about 8 pixels at 1080p, with the
    /// default TextSize of 10, the smallest the HUD font reads well at. XL is twice M, as big as a note gets before a
    /// full 64 characters runs across a good part of the map. Map text keeps its size on screen at any zoom.
    /// </summary>
    public static float TextScale(NoteSize size) => size switch
    {
        NoteSize.S => 0.8f,
        NoteSize.L => 1.4f,
        NoteSize.XL => 2f,
        _ => 1f,
    };

    /// <summary>The note's map label, shared with the tool's preview while typing: centred on a fixed point, or beside a unit's icon.</summary>
    public static void DrawLabel(IMapCanvas canvas, MapPoint at, string text, string lostText, ShapeColor color, NoteSize size)
    {
        var scale = TextScale(size);
        if (!at.IsAnchored)
        {
            canvas.Label(LabelAnchor.Note(at.Position), text, color, textScale: scale);
            return;
        }

        var found = canvas.TryResolve(at, out var unit);
        canvas.Label(LabelAnchor.UnitNote(unit), found ? text : lostText, color, textScale: scale);
    }

    public override void Draw(IMapCanvas canvas) => DrawLabel(canvas, At, Text, LostText, Color, Size);

    /// <summary>The note again in the 3D view: on its unit at the altitude its side knows, or on the ground under a fixed point.</summary>
    public void AddWorldLabel(IMapToolContext context, IWorldLabels labels)
    {
        var found = BearingRangeShape.TryResolveEnd(context, At, Elevation, out var position);
        labels.Add(position, found ? Text : LostText, Color);
    }
}
