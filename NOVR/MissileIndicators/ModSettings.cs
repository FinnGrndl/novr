using BepInEx.Configuration;
using UnityEngine;

namespace NOVR.MissileIndicators;

/// <summary>
/// Settings of the missile indicators, adapted from NO Missile Indicators 0.2.1 (MIT, baanish; see
/// LICENSE-NoMissileIndicators.txt). They live in NOVR's own config under "Missile Indicators".
/// </summary>
internal sealed class ModSettings
{
    private const string Section = "Missile Indicators";

    public ModSettings(ConfigFile config)
    {
        Enabled = config.Bind(Section, "Enabled", true,
            "Marks every incoming missile the game's missile warning knows about, so you can find it in time. Toggle in game with the 'Toggle Missile Indicators' control (bindable to a HOTAS button in the game's controls settings) or its keyboard shortcut.");
        Style = config.Bind(Section, "Style", IndicatorStyle.Arrows,
            "Arrows: a flashing arrow toward each missile outside the view, on the same ring as the HUD's target arrow. ProjectWingman: a 3D plate on a sphere around you toward every warned missile, red on the side facing the missile and yellow behind. Cycle in game with the 'Cycle Missile Indicator Style' control.");
        RingSize = config.Bind(Section, "RingSize", 30,
            new ConfigDescription("Flat screen: radius of the arrow ring around the screen centre, or of the ProjectWingman sphere, in percent of the screen height. In VR the arrows use the HUD target arrow's ring, and the sphere uses this size on the VR HUD.",
                new AcceptableValueRange<int>(10, 200)));
        AllowInPvp = config.Bind(Section, "AllowInPvp", false,
            "Also show the indicators in player-versus-player games, where another human player isn't on your faction. There they may be a competitive advantage, so only turn this on when the other players know and agree.");
        MissileArrowColor = config.Bind(Section, "Color", new Color(1f, 0.25f, 0.2f, 1f),
            "Colour the arrows flash from, and of the side of a ProjectWingman plate facing the missile.");
        FlashColor = config.Bind(Section, "FlashColor", Color.yellow,
            "Colour the arrows flash to, and of the back of a ProjectWingman plate.");
        ToggleShortcut = config.Bind(Section, "ToggleShortcut", new KeyboardShortcut(KeyCode.None),
            "Optional keyboard shortcut that switches the indicators on and off (the game control 'Toggle Missile Indicators' does the same and can be bound to a HOTAS button).");
        CycleStyleShortcut = config.Bind(Section, "CycleStyleShortcut", new KeyboardShortcut(KeyCode.None),
            "Optional keyboard shortcut that switches between Arrows and ProjectWingman (same as the game control 'Cycle Missile Indicator Style').");
    }

    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<IndicatorStyle> Style { get; }
    public ConfigEntry<int> RingSize { get; }
    public ConfigEntry<bool> AllowInPvp { get; }
    public ConfigEntry<Color> MissileArrowColor { get; }
    public ConfigEntry<Color> FlashColor { get; }
    public ConfigEntry<KeyboardShortcut> ToggleShortcut { get; }
    public ConfigEntry<KeyboardShortcut> CycleStyleShortcut { get; }

    /// <summary>The original had a separate "show arrows" switch; in NOVR Enabled covers it.</summary>
    public ConfigEntry<bool> ShowMissileArrows => Enabled;
}

/// <summary>How each missile is shown: the game's own arrow, or Project Wingman's 3D plate.</summary>
internal enum IndicatorStyle
{
    Arrows,
    ProjectWingman,
}
