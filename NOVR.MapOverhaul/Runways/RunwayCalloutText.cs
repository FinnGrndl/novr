using NoMapOverhaul.MapTools;

namespace NoMapOverhaul.Runways;

/// <summary>
/// The HUD callout's text: "AGRPL RWY 32" for the nearest runway, and for an end targeted with the Runway tool the
/// aircraft's distance to its threshold after it, "AGRPL RWY 32 4.2nm", in the approach line's unit. Built again only
/// when the shown text would change, since it's asked for every frame.
/// </summary>
public sealed class RunwayCalloutText
{
    private string? _callout;
    private long _distanceKey = -1;
    private string _text = string.Empty;

    /// <param name="callout">The end's callout from <see cref="RunwayNames.Callout"/>, the same string until the end or its name changes.</param>
    /// <param name="meters">From the aircraft to the targeted end's threshold, or null to show no distance.</param>
    public string Text(string callout, float? meters, DistanceUnit unit)
    {
        var distanceKey = meters is { } distance ? NavFormat.DistanceKey(distance, unit) : -1;
        if (!ReferenceEquals(callout, _callout) || distanceKey != _distanceKey)
        {
            _callout = callout;
            _distanceKey = distanceKey;
            _text = meters is { } shown ? callout + " " + NavFormat.Distance(shown, unit) : callout;
        }

        return _text;
    }
}
