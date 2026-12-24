using System;
using NoMapOverhaul.Runways;

namespace NoMapOverhaul.MapTools.Track;

/// <summary>
/// A track on one aircraft: a ring round its icon and its data block beside it on a leader. The drawing itself is the
/// aircraft and the colour, so a teammate receives which aircraft is tracked and nothing more. The block is a cache
/// each player's <see cref="TrackTool"/> rebuilds from what their own game shows about the aircraft.
/// </summary>
public sealed class TrackMark : MapShape
{
    public TrackMark(MapPoint at, ShapeColor color)
        : base(color)
    {
        At = at;
    }

    /// <summary>The tracked aircraft, always anchored.</summary>
    public MapPoint At { get; }

    internal bool IsAutomatic { get; set; }

    /// <summary>The data block's text, or empty until it's first built or while the aircraft can't be read.</summary>
    public string Text { get; private set; } = string.Empty;

    /// <summary>When <see cref="Text"/> was last built, in the track source's seconds.</summary>
    public float RefreshedAt { get; private set; } = float.NegativeInfinity;

    /// <summary>The altitude at the last refresh, which the next one compares with for the climb trend.</summary>
    public float Altitude { get; private set; } = float.NaN;

    /// <summary>The units <see cref="Text"/> is in, so a change of unit setting rebuilds it at once.</summary>
    public DistanceUnit Units { get; private set; }

    public TrackTrend Trend { get; private set; }

    /// <summary>In ATC mode, the pilot's runway pick is off the end in use, so the track draws in the off-norm colour.</summary>
    public bool OffNorm { get; private set; }

    /// <summary>In ATC mode, the glide path scale beside the block while the pilot is on the circuit or final, else null.</summary>
    public GlideScale? Glide { get; private set; }

    private ShapeColor Shown => OffNorm ? AtcView.OffNormColor : Color;

    /// <summary>The block for the 3D view while formation info shows on the aircraft, built with <see cref="Text"/> the first time it is read after a refresh.</summary>
    public string TextBesideFormation
    {
        get
        {
            BuildBesideFormation();
            return _textBesideFormation!;
        }
    }

    /// <summary>The emergency line of <see cref="TextBesideFormation"/>, drawn in a colour of its own, or null for no emergency.</summary>
    public LineAccent? AccentBesideFormation
    {
        get
        {
            BuildBesideFormation();
            return _accentBesideFormation;
        }
    }

    private AircraftReading _reading;
    private string? _reference;
    private string? _textBesideFormation;
    private LineAccent? _accentBesideFormation;

    /// <summary>The buffer the block's text is written into, kept so a block that comes out the same costs no string.</summary>
    private char[] _chars = Array.Empty<char>();

    /// <summary>The emergency line of <see cref="Text"/>, drawn in a colour of its own, or null for no emergency.</summary>
    public LineAccent? Accent { get; private set; }

    /// <summary>Builds the block beside the formation and its accent together, so a frame that asks for both builds them once.</summary>
    private void BuildBesideFormation()
    {
        if (_textBesideFormation is not null)
        {
            return;
        }

        _textBesideFormation = Text.Length == 0 ? string.Empty : TrackBlock.Format(_reading, Trend, _reference, Units, besideFormation: true);
        _accentBesideFormation = LineAccent.Find(_textBesideFormation, EmergencyRules.BlockLine(_emergency), EmergencyRules.LineColor(_emergency));
    }

    private Emergency _emergency;

    private int _revision;

    public override int Revision => _revision;

    public override MapShape WithColor(ShapeColor color) => new TrackMark(At, color)
    {
        Text = Text, _reading = _reading, _reference = _reference, RefreshedAt = RefreshedAt, Altitude = Altitude, Units = Units, Trend = Trend,
        OffNorm = OffNorm, Glide = Glide, Accent = Accent, _emergency = _emergency,
    };

    /// <summary>
    /// Rebuilds the data block from a fresh reading. The trend compares the altitude with the last refresh's, so it
    /// reads level on the first refresh and after a refresh too soon to judge.
    /// </summary>
    /// <param name="reference">The block's third line, or null for none.</param>
    /// <param name="offNorm">The pilot's runway pick is off the end in use.</param>
    /// <param name="glideDeviation">Meters above the glide path while the pilot is on the circuit or final, else null.</param>
    /// <param name="emergency">The emergency the pilot sent, whose line draws in the emergency colour.</param>
    public void Refresh(in AircraftReading reading, float now, DistanceUnit units, string? reference, bool offNorm = false, float? glideDeviation = null,
        Emergency emergency = Emergency.None)
    {
        var elapsed = now - RefreshedAt;
        if (!float.IsNaN(Altitude) && elapsed >= TrackBlock.MinTrendSeconds)
        {
            Trend = TrackBlock.TrendOf((reading.Position.Y - Altitude) / elapsed);
        }

        Altitude = reading.Position.Y;
        RefreshedAt = now;
        Units = units;
        _reading = reading;
        _reference = reference;
        _textBesideFormation = null;
        var length = TrackBlock.Write(ref _chars, reading, Trend, reference, units);
        var text = Text;
        if (!_chars.AsSpan(0, length).SequenceEqual(text))
        {
            text = new string(_chars, 0, length);
            Accent = LineAccent.Find(text, EmergencyRules.BlockLine(emergency), EmergencyRules.LineColor(emergency));
        }

        _emergency = emergency;
        GlideScale? glide = glideDeviation is { } deviation ? GlidePath.Scale(deviation, units) : null;
        if (glide is { } scale && Glide is { } shown && scale.Text == shown.Text)
        {
            glide = new GlideScale(scale.Caret, shown.Text);
        }

        if (text != Text || offNorm != OffNorm || !Nullable.Equals(glide, Glide))
        {
            Text = text;
            OffNorm = offNorm;
            Glide = glide;
            _revision++;
        }
    }

    /// <summary>Moves an automatic track to another drawing channel, keeping its trend, and redraws it there.</summary>
    internal void MoveTo(string channel)
    {
        _revision += Channel == channel ? 0 : 1;
        Channel = channel;
    }

    /// <summary>Hides the block until the aircraft can be read again, which starts its trend afresh.</summary>
    public void Lose()
    {
        _revision += Text.Length > 0 ? 1 : 0;
        Text = string.Empty;
        _textBesideFormation = null;
        Accent = null;
        _emergency = Emergency.None;
        RefreshedAt = float.NegativeInfinity;
        Altitude = float.NaN;
        Trend = TrackTrend.Level;
    }

    /// <summary>
    /// The ring and the block, or nothing while there's no block. A block means the aircraft was read this second, so
    /// the map knows where it is: live, or for an enemy whose fix still holds, where the side last saw it.
    /// </summary>
    public override void Draw(IMapCanvas canvas)
    {
        canvas.TryResolve(At, out var at);
        if (Text.Length == 0)
        {
            return;
        }

        canvas.Circle(at, MapCanvasMetrics.TrackRingRadius * canvas.MetersPerIconUnit, Shown);
        if (OffNorm)
        {
            canvas.Circle(at, MapCanvasMetrics.OffNormRingRadius * canvas.MetersPerIconUnit, AtcView.OffNormColor);
        }

        canvas.Label(LabelAnchor.Track(at), Text, Shown, Glide, Accent);
    }

    /// <summary>The block again in the 3D view, under the aircraft's own HUD marker.</summary>
    public void AddWorldLabel(IMapView view, IWorldLabels labels, bool besideFormation)
    {
        if (Text.Length > 0)
        {
            view.TryResolveWorld(At, out var position);
            labels.AddBelow(position, besideFormation ? TextBesideFormation : Text, Shown, besideFormation ? AccentBesideFormation : Accent);
        }
    }
}
