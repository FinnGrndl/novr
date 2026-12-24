using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace NOVR.MissileIndicators;

/// <summary>
/// NOVR's built-in missile indicators, adapted from NO Missile Indicators 0.2.1 by baanish (MIT, see
/// LICENSE-NoMissileIndicators.txt): an arrow on the HUD toward every incoming missile outside the view, or Project
/// Wingman style plates, for the missiles the game's own missile warning knows about. Works on a flat screen and on
/// NOVR's VR HUD. Two game controls, bindable to HOTAS buttons in the game's controls settings, switch them on and off
/// and change the style. Nothing in the game is patched; it reads the CombatHUD and missile warning every frame.
/// </summary>
internal sealed class MissileIndicators : MonoBehaviour
{
    public const string ToggleAction = "Toggle Missile Indicators";
    public const string CycleStyleAction = "Cycle Missile Indicator Style";

    /// <summary>The standalone mod; when it is installed NOVR leaves the indicators to it rather than drawing two per missile.</summary>
    private const string StandaloneGuid = "com.baanish.nuclearoption.missileindicators";

    private static ModSettings? _settings;
    private static ManualLogSource? _log;

    private IncomingMissileArrows _arrows = null!;
    private PvpGate _pvpGate = null!;
    private bool _standalone;

    public static void Bind(ConfigFile config, ManualLogSource? log)
    {
        _settings = new ModSettings(config);
        _log = log ?? BepInEx.Logging.Logger.CreateLogSource("NOVR.MissileIndicators");
    }

    public static void RegisterGameActions()
    {
        GameInputActions.Register(ToggleAction);
        GameInputActions.Register(CycleStyleAction);
    }

    private void Awake()
    {
        _settings ??= new ModSettings(new ConfigFile(System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "deltawing.novr.missileindicators.cfg"), true));
        _log ??= BepInEx.Logging.Logger.CreateLogSource("NOVR.MissileIndicators");
        _arrows = new IncomingMissileArrows(_settings);
        _pvpGate = new PvpGate(_settings, _log);
        _standalone = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(StandaloneGuid);
        if (_standalone)
        {
            _log.LogWarning("The standalone NO Missile Indicators mod is installed; NOVR's built-in missile indicators stay off.");
        }

        if (!IncomingMissileArrows.ArrowFieldFound)
        {
            _log.LogWarning("CombatHUD.targetArrow is missing in this game version: no missile indicators.");
        }
    }

    private void Update()
    {
        if (_standalone || _settings == null)
        {
            return;
        }

        if (_settings.ToggleShortcut.Value.IsDown() || GameInputActions.Pressed(ToggleAction))
        {
            _settings.Enabled.Value = !_settings.Enabled.Value;
            Message(_settings.Enabled.Value ? "Missile indicators on" : "Missile indicators off");
        }

        if (_settings.CycleStyleShortcut.Value.IsDown() || GameInputActions.Pressed(CycleStyleAction))
        {
            _settings.Style.Value = _settings.Style.Value == IndicatorStyle.Arrows ? IndicatorStyle.ProjectWingman : IndicatorStyle.Arrows;
            Message(_settings.Style.Value == IndicatorStyle.Arrows ? "Missile indicators: arrows" : "Missile indicators: Project Wingman");
        }
    }

    /// <summary>Per frame, after the camera and HUD have moved.</summary>
    private void LateUpdate()
    {
        if (_standalone || _settings == null || !enabled)
        {
            return;
        }

        try
        {
            if (!_settings.Enabled.Value || _pvpGate.HidesArrows())
            {
                _arrows.Reset();
                return;
            }

            _arrows.Render();
        }
        catch (System.Exception exception)
        {
            _log?.LogError($"Missile indicators disabled after an error; the game is unaffected. {exception}");
            enabled = false;
            try
            {
                _arrows.Reset();
            }
            catch (System.Exception cleanup)
            {
                _log?.LogError($"Couldn't undo everything after that error. {cleanup}");
            }
        }
    }

    private void OnDestroy() => _arrows?.Reset();

    private static void Message(string text)
    {
        try
        {
            GameplayUI.i?.GameMessage(text);
        }
        catch
        {
            // The message feed only exists in flight scenes.
        }
    }
}
