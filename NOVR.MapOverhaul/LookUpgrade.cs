namespace NoMapOverhaul;

/// <summary>
/// New default looks. 0.6.0: black runways with white numbers and a black outline, airbase names and landing zones
/// shown, the HUD callout naming the airbase, and runway numbers as ATC calls them. 0.7.0: the approach line, traffic
/// pattern and way in at 70% instead of 40%. A player's settings file holds every
/// setting, so a new default reaches only new installs. Each release's first start therefore moves each of its
/// settings still at its old default to the new one, once, and leaves alone any a player changed. A settings file
/// marked with a release has had that release's changes and every earlier one's, so a value set back to an old default
/// later stays. Values are compared as BepInEx writes them.
/// </summary>
internal static class LookUpgrade
{
    /// <summary>The latest release with changes; a settings file marked with it has had them all.</summary>
    public const string Release = "0.7.0";

    /// <summary>Each changed setting: the release that changed it, the old defaults it replaces from every build that shipped one, and the new.</summary>
    internal static readonly (string Release, string Section, string Key, string[] OldDefaults, string NewDefault)[] Changes =
    {
        ("0.6.0", SettingSections.MapRunways, "RunwayColor", new[] { "00D900D9" }, "000000FF"),
        ("0.6.0", SettingSections.MapRunways, "RunwayLabelColor", new[] { "99FF99FF" }, "FFFFFFFF"),
        ("0.6.0", SettingSections.MapRunways, "NumbersOnRunwayFrom", new[] { "1" }, "0.75"),
        ("0.6.0", SettingSections.MapRunways, "PaintedNumbers", new[] { "true" }, "false"),
        ("0.6.0", SettingSections.MapRunways, "RunwayLabelSize", new[] { "8" }, "10"),
        ("0.6.0", SettingSections.MapAirbaseNames, "ShowNames", new[] { "false" }, "true"),
        ("0.6.0", SettingSections.MapAirbaseNames, "Color", new[] { "99FF99BF" }, "BFFFBFFF"),
        ("0.6.0", SettingSections.MapAirbaseNames, "Size", new[] { "8", "11" }, "14"),
        ("0.6.0", SettingSections.MapAirbaseBoundary, "ShowBoundary", new[] { "false" }, "true"),
        ("0.6.0", SettingSections.MapOutline, "OutlineColor", new[] { "051405D9" }, "000000FF"),
        ("0.6.0", SettingSections.MapOutline, "TextOutlineWidth", new[] { "1" }, "2"),
        ("0.6.0", SettingSections.MapOutline, "OutlineWidth", new[] { "0.75" }, "1"),
        ("0.6.0", SettingSections.HudRunwayCallout, "IncludeAirbaseName", new[] { "false" }, "true"),
        ("0.7.0", SettingSections.MapApproachLine, "LineColor", new[] { "00D90066" }, "00D900B2"),
    };

    /// <summary>
    /// The new default for a setting saved at one of its old defaults by a release after <paramref name="updatedFor"/>,
    /// the release the settings file is marked with (empty when none), or null to keep what's saved.
    /// </summary>
    public static string? Upgrade(string updatedFor, string section, string key, string saved)
    {
        var done = System.Version.TryParse(updatedFor, out var marked) ? marked : null;
        foreach (var change in Changes)
        {
            if (change.Section != section || change.Key != key || (done is not null && System.Version.Parse(change.Release) <= done))
            {
                continue;
            }

            foreach (var old in change.OldDefaults)
            {
                if (string.Equals(old, saved, System.StringComparison.OrdinalIgnoreCase))
                {
                    return change.NewDefault;
                }
            }

            return null;
        }

        return null;
    }
}
