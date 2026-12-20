using BepInEx.Configuration;

namespace NOVR.VrUi.SpecialBehavior;

/// <summary>
/// Pitch ladder settings ported from the FinnGrndl fork. Same section and key names as there, so
/// an existing config keeps its tuned values.
/// </summary>
public static class PitchLadderConfig
{
    public static ConfigEntry<float> LineThickness = null!;
    public static ConfigEntry<float> Width = null!;
    public static ConfigEntry<float> Range = null!;
    public static ConfigEntry<float> HudScale = null!;
    public static ConfigEntry<float> HmdDeclutterScale = null!;

    public static void Bind(ConfigFile config)
    {
        HudScale = config.Bind(
            "General",
            "VR HUD Scale",
            0.8f,
            new ConfigDescription(
                "Angular size of the whole VR flight HUD, including the head-locked HMD and the cockpit HUD (ported from the FinnGrndl fork). Smaller brings the HUD elements closer to the view center. Values from 0.25 to 1.5 are supported.",
                new AcceptableValueRange<float>(0.25f, 1.5f)));

        HmdDeclutterScale = config.Bind(
            "General",
            "HMD Declutter Scale",
            0.6f,
            new ConfigDescription(
                "Scales the game's HMD hide radius (Settings > HMD bearing angle) around the main HUD in VR. Smaller makes the helmet readouts take over sooner when you look away from the main HUD; 1.0 is the game's own value. Values from 0.2 to 1.5 are supported.",
                new AcceptableValueRange<float>(0.2f, 1.5f)));

        LineThickness = config.Bind(
            "General",
            "HUD Line Thickness",
            1.5f,
            new ConfigDescription(
                "Thickness multiplier for the VR pitch ladder (dashes, tick marks, labels). 1.0 is the game's original line width.",
                new AcceptableValueRange<float>(0.5f, 3.0f)));

        Width = config.Bind(
            "General",
            "Pitch Ladder Width",
            0.9f,
            new ConfigDescription(
                "Fraction of the pitch ladder's original width kept, centered on the view. Values below about 0.5 crop the ladder lines toward the center into short bars and remove the pitch numbers; 1.0 keeps the full original width with numbers.",
                new AcceptableValueRange<float>(0.15f, 1.0f)));

        Range = config.Bind(
            "General",
            "Pitch Ladder Range",
            15f,
            new ConfigDescription(
                "Minimum half-angle in degrees of pitch lines always visible around dead ahead (the HUD center, i.e. the aircraft nose - not the view direction). Tilting your head up or down reveals additional pitch lines in that direction, up to 90 degrees; looking sideways adds none. Lines stay horizon-referenced.",
                new AcceptableValueRange<float>(5f, 90f)));
    }
}
