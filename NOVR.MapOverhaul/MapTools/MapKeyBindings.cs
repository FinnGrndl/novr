using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Rewired;
using Rewired.Data;
using Rewired.Data.Mapping;
using Rewired.Interfaces;
using Rewired.UI.ControlMapper;
using UnityEngine;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// Puts the mod's keys (<see cref="MapKey.All"/>) in a Map Overhaul section of the game's controls menu, and reads them. They
/// join the user data the game's input library (Rewired) builds itself from, just before it does, in a key map of their own.
/// So a default arrives whatever the game has on that key, and the game's own maps never change. Rewired saves this map
/// apart from the others. With the mod gone, nothing reads it.
/// </summary>
internal static class MapKeyBindings
{
    /// <summary>The id of the mod's key map, which the menu shows as a section. Saved in players' controls, so it never changes.</summary>
    private const int Section = 5640;

    private const string SectionName = "Map Overhaul";

    /// <summary>The game's one key layout, its one local player, and an action category its controls menu doesn't list.</summary>
    private const int Layout = 0;
    private const int LocalPlayer = 0;
    private const int UnlistedCategory = 0;

    /// <summary>The most modifiers Rewired keeps with a key.</summary>
    private const int MostModifiers = 3;

    private static readonly Harmony Harmony = new(Plugin.PluginGuid + ".map-keys");

    /// <summary>Whether an IMGUI text field, such as the F1 window's search box, has the keyboard. Unity keeps it internal.</summary>
    private static readonly Func<bool>? ImguiTyping = AccessTools.PropertyGetter(typeof(GUIUtility), "textFieldInput") is { } getter
        ? AccessTools.MethodDelegate<Func<bool>>(getter)
        : null;

    /// <summary>The controls whose keyboard key went down this frame.</summary>
    private static readonly List<int> KeysDown = new();

    private static ManualLogSource? _log;
    private static IReadOnlyList<(MapKey Key, string Value)> _oldKeys = Array.Empty<(MapKey, string)>();
    private static Action? _oldKeysCarried;
    private static bool _added;

    private static bool MenuOpen => GameManager.controlMapper != null && GameManager.controlMapper.isOpen;

    /// <param name="log">Where warnings go.</param>
    /// <param name="oldKeys">The keys the player changed while they were settings of the mod.</param>
    /// <param name="oldKeysCarried">Called once the game's controls hold those.</param>
    public static void Apply(ManualLogSource log, IReadOnlyList<(MapKey Key, string Value)> oldKeys, Action oldKeysCarried)
    {
        _log = log;
        _oldKeys = oldKeys;
        _oldKeysCarried = oldKeysCarried;
        Harmony.Patch(AccessTools.DeclaredMethod(typeof(InputManager_Base), "Awake"),
            prefix: new HarmonyMethod(typeof(MapKeyBindings), nameof(BeforeInputStarts)),
            postfix: new HarmonyMethod(typeof(MapKeyBindings), nameof(AfterInputStarts)));
    }

    public static void Remove() => Harmony.UnpatchSelf();

    /// <summary>
    /// Per frame, before anything asks <see cref="IsDown"/>. The keyboard map stays off in Rewired and is read here instead:
    /// with Shift+3 in a map that's on, Rewired holds back the game's own controls on 3 and on Shift, its default throttle
    /// key, while both are pressed. The game's chat box switches every map on as it closes, so this switches it off again. It's
    /// on while the controls menu is open: Restore Defaults hands each map's on or off to whichever map takes its place in the
    /// list, which could switch the game's flight keys off.
    /// </summary>
    public static void Update()
    {
        KeysDown.Clear();
        if (!_added || !ReInput.isReady || KeyMap(ControllerType.Keyboard) is not { } map)
        {
            return;
        }

        if (map.enabled != MenuOpen)
        {
            map.enabled = MenuOpen;
        }

        if (ImguiTyping?.Invoke() == true)
        {
            return;
        }

        var keyboard = ReInput.controllers.Keyboard;
        var keys = map.ButtonMaps;
        for (var i = 0; i < keys.Count; i++)
        {
            if (keyboard.GetKeyDown(keys[i].keyCode) && OnlyItsModifiersHeld(keyboard, keys[i]))
            {
                KeysDown.Add(keys[i].actionId);
            }
        }
    }

    /// <summary>The control went down this frame, on the keyboard or on a mouse or joystick button.</summary>
    public static bool IsDown(MapKey key) =>
        KeysDown.Contains(key.Id) || (_added && GameManager.playerInput is { } player && player.GetButtonDown(key.Id));

    /// <summary>What the player has the control on, as the controls menu names it, the keyboard first. Empty when it's on nothing.</summary>
    public static string Text(MapKey key)
    {
        if (!_added || GameManager.playerInput is not { } player)
        {
            return string.Empty;
        }

        var maps = player.controllers.maps;
        return (maps.GetFirstElementMapWithAction(ControllerType.Keyboard, key.Id, skipDisabledMaps: false) ??
                maps.GetFirstElementMapWithAction(ControllerType.Mouse, key.Id, skipDisabledMaps: false) ??
                maps.GetFirstElementMapWithAction(ControllerType.Joystick, key.Id, skipDisabledMaps: false))?.elementIdentifierName ?? string.Empty;
    }

    private static ControllerMap? KeyMap(ControllerType type) =>
        ReInput.players.GetPlayer(LocalPlayer)?.controllers.maps.GetMap(type, 0, Section, Layout);

    /// <summary>
    /// The key's own modifiers are held, on either side of the keyboard, and no other key is, so Shift+1 never does what 1 does.
    /// The 3D drawings key is for flying, so it works with flight keys held too.
    /// </summary>
    private static bool OnlyItsModifiersHeld(Keyboard keyboard, ActionElementMap key)
    {
        var flags = key.modifierKeyFlags;
        var wanted = new List<KeyCode>();
        if (Keyboard.ModifierKeyFlagsContain(flags, ModifierKey.Shift)) wanted.Add(KeyCode.LeftShift);
        if (Keyboard.ModifierKeyFlagsContain(flags, ModifierKey.Control)) wanted.Add(KeyCode.LeftControl);
        if (Keyboard.ModifierKeyFlagsContain(flags, ModifierKey.Alt)) wanted.Add(KeyCode.LeftAlt);
        if (Keyboard.ModifierKeyFlagsContain(flags, ModifierKey.Command)) wanted.Add(KeyCode.LeftCommand);

        // The controls menu skips AltGr too: Windows reports it beside the right Alt key.
        var held = keyboard.PollForAllKeys().Select(poll => poll.keyboardKey)
            .Where(code => code != key.keyCode && code != KeyCode.AltGr)
            .Select(code => code switch
            {
                KeyCode.RightShift => KeyCode.LeftShift,
                KeyCode.RightControl => KeyCode.LeftControl,
                KeyCode.RightAlt => KeyCode.LeftAlt,
                KeyCode.RightCommand => KeyCode.LeftCommand,
                _ => code,
            });
        if (key.actionId == MapKey.WorldDrawings.Id)
        {
            held = held.Where(wanted.Contains);
        }

        return ChannelKeyModifiers.Match(wanted, held, KeyCode.LeftShift, KeyCode.RightShift);
    }

    /// <summary>A throw here would leave the game without controls, so it costs only the mod's keys.</summary>
    private static void BeforeInputStarts(InputManager_Base __instance)
    {
        try
        {
            Add(__instance.userData, __instance.transform.root.GetComponentInChildren<ControlMapper>(includeInactive: true));
            _added = true;
        }
        catch (Exception exception)
        {
            _log?.LogWarning($"The map keys don't work this session: the game's controls menu didn't take them. {exception}");
        }
    }

    /// <summary>Everything is found and built before the first change, so a throw leaves the user data as it was.</summary>
    private static void Add(UserData userData, ControlMapper menu)
    {
        var actions = (List<InputAction>)Field(typeof(UserData), "actions").GetValue(userData);
        var sections = (List<InputMapCategory>)Field(typeof(UserData), "mapCategories").GetValue(userData);
        var keyboardMaps = (List<ControllerMap_Editor>)Field(typeof(UserData), "keyboardMaps").GetValue(userData);
        var players = (List<Player_Editor>)Field(typeof(UserData), "players").GetValue(userData);
        var categories = (ActionCategoryMap)Field(typeof(UserData), "actionCategoryMap").GetValue(userData);
        var shownSections = Field(typeof(ControlMapper), "_mappingSets");
        var shown = (ControlMapper.MappingSet[])shownSections.GetValue(menu);
        if (sections.Any(other => other.id == Section) || MapKey.All.Any(key => userData.ContainsAction(key.Id)))
        {
            throw new InvalidOperationException("Another mod already uses one of the control ids.");
        }

        var section = new InputMapCategory();
        Set(section, "_id", Section);
        Set(section, "_name", SectionName);
        Set(section, "_descriptiveName", SectionName);
        Set(section, "_key", string.Empty);
        Set(section, "_tag", string.Empty);
        Set(section, "_userAssignable", true);
        Set(section, "_checkConflictsWithAllCategories", true);
        var shownSection = new ControlMapper.MappingSet();
        Set(shownSection, "_mapCategoryId", Section);
        Set(shownSection, "_actionListMode", ControlMapper.MappingSet.ActionListMode.Action);
        Set(shownSection, "_actionIds", MapKey.All.Select(key => key.Id).ToArray());
        var defaultKeys = new ControllerMap_Editor
        {
            id = Section,
            categoryId = Section,
            layoutId = Layout,
            name = string.Empty,
            hardwareGuidString = string.Empty,
            actionElementMaps = MapKey.All.Select(DefaultKey).ToList(),
        };
        var controls = MapKey.All.Select(Control).ToList();
        var owners = players.Where(player => player.defaultKeyboardMaps.Count > 0).ToList();

        sections.Add(section);
        actions.AddRange(controls);
        foreach (var key in MapKey.All)
        {
            categories.AddAction(UnlistedCategory, key.Id);
        }

        keyboardMaps.Add(defaultKeys);
        foreach (var player in owners)
        {
            // The mouse and joystick maps start empty. Listed here, Restore Defaults empties them instead of leaving the saved ones.
            player.defaultKeyboardMaps.Add(new Player_Editor.Mapping(false, Section, Layout));
            player.defaultMouseMaps.Add(new Player_Editor.Mapping(true, Section, Layout));
            player.defaultJoystickMaps.Add(new Player_Editor.Mapping(true, Section, Layout));
        }

        shownSections.SetValue(menu, shown.Append(shownSection).ToArray());
    }

    private static InputAction Control(MapKey key)
    {
        var action = new InputAction();
        Set(action, "_id", key.Id);
        Set(action, "_name", SectionName + ": " + key.Name);
        Set(action, "_descriptiveName", key.Name);
        Set(action, "_type", InputActionType.Button);
        Set(action, "_categoryId", UnlistedCategory);
        Set(action, "_userAssignable", true);
        return action;
    }

    /// <summary>
    /// Rewired's constructor for a key looks the key up on the keyboard, which doesn't exist yet. Its codes for letters and
    /// digits are ASCII, in lower case.
    /// </summary>
    private static ActionElementMap DefaultKey(MapKey key)
    {
        var map = new ActionElementMap();
        Set(map, "_actionId", key.Id);
        Set(map, "_elementType", ControllerElementType.Button);
        Set(map, "_keyboardKeyCode", (KeyboardKeyCode)char.ToLowerInvariant(key.DefaultKey));
        Set(map, "_modifierKey1", key.Shift ? ModifierKey.Shift : ModifierKey.None);
        return map;
    }

    private static void AfterInputStarts()
    {
        if (!_added || _oldKeysCarried == null)
        {
            return;
        }

        try
        {
            CarryOverOldKeys();
            _oldKeysCarried();
            _oldKeysCarried = null;
        }
        catch (Exception exception)
        {
            _log?.LogWarning($"Couldn't move the keys in the mod's settings to the game's controls. The next start tries again. {exception}");
        }
    }

    /// <summary>
    /// Puts the keys the player had changed in the mod's settings into the mod's own maps, and saves those alone. Once they're
    /// saved, the game's controls are where the keys live, so an older settings file never replaces them.
    /// </summary>
    private static void CarryOverOldKeys()
    {
        if (_oldKeys.Count == 0)
        {
            return;
        }

        var store = (IControllerMapStore)ReInput.userDataStore;
        var keyboard = KeyMap(ControllerType.Keyboard)!;
        var mouse = KeyMap(ControllerType.Mouse)!;
        if (store.LoadControllerMap(LocalPlayer, keyboard.controller.identifier, Section, Layout) != null)
        {
            _log?.LogInfo("Kept the map keys set in the game's controls menu over the ones in the mod's settings file.");
            return;
        }

        foreach (var (key, value) in _oldKeys)
        {
            CarryOver(key, KeyboardShortcut.Deserialize(value), keyboard, mouse);
        }

        store.SaveControllerMap(LocalPlayer, keyboard);
        store.SaveControllerMap(LocalPlayer, mouse);
        PlayerPrefs.Save();
        _log?.LogInfo("Moved the map keys changed in the mod's settings to the game's controls menu, under Map Overhaul.");
    }

    private static void CarryOver(MapKey key, KeyboardShortcut old, ControllerMap keyboard, ControllerMap mouse)
    {
        var modifiers = old.Modifiers.Select(Keyboard.KeyCodeToModifierKey).Distinct().ToList();
        if (old.MainKey == KeyCode.None)
        {
            keyboard.DeleteElementMapsWithAction(key.Id);
        }
        else if (old.MainKey is >= KeyCode.Mouse0 and <= KeyCode.Mouse6 && modifiers.Count == 0)
        {
            keyboard.DeleteElementMapsWithAction(key.Id);
            var button = ReInput.controllers.Mouse.ButtonElementIdentifiers[old.MainKey - KeyCode.Mouse0].id;
            mouse.CreateElementMap(key.Id, Pole.Positive, button, ControllerElementType.Button, AxisRange.Full, false);
        }
        else if (Enum.IsDefined(typeof(KeyboardKeyCode), (int)old.MainKey) && !modifiers.Contains(ModifierKey.None) && modifiers.Count <= MostModifiers)
        {
            keyboard.DeleteElementMapsWithAction(key.Id);
            keyboard.CreateElementMap(key.Id, Pole.Positive, old.MainKey, modifiers.ElementAtOrDefault(0), modifiers.ElementAtOrDefault(1),
                modifiers.ElementAtOrDefault(2));
        }
        else
        {
            _log?.LogWarning($"The game's controls can't hold {old.Serialize()}, so {key.Name} goes to its default key. Change it in the controls menu, under Map Overhaul.");
        }
    }

    /// <summary>Rewired obfuscates its internal setters, whose names change with each of its builds, but not its saved fields.</summary>
    private static FieldInfo Field(Type type, string name) =>
        AccessTools.Field(type, name) ?? throw new MissingFieldException(type.Name, name);

    private static void Set(object target, string field, object value) => Field(target.GetType(), field).SetValue(target, value);
}
