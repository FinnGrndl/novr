using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace NOVR;

/// <summary>
/// NOVR's own controls in the game's controls settings, so they can be bound to any key, joystick or HOTAS button there.
/// They are registered as Rewired actions through the Extra Input Framework mod (soft dependency); without it only the
/// keyboard shortcuts in NOVR's config work.
/// </summary>
internal static class GameInputActions
{
    private const string InputFrameworkGuid = "experimental.assassin1076.extrainputframework";

    private static readonly HashSet<string> Registered = new();
    private static readonly Dictionary<string, bool> Known = new();
    private static MethodInfo? _register;
    private static bool _searched;

    /// <summary>Registers a button action under the game's "Gameplay" category. Call from the plugin's constructor.</summary>
    public static void Register(string actionName)
    {
        if (Registered.Contains(actionName))
        {
            return;
        }

        if (!BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(InputFrameworkGuid))
        {
            Debug.Log($"[NOVR] Extra Input Framework not installed: \"{actionName}\" only on its keyboard shortcut.");
            return;
        }

        try
        {
            var register = FindRegister();
            register.Invoke(null, new object[] { actionName, Rewired.InputActionType.Button, "Gameplay" });
            Registered.Add(actionName);
            Debug.Log($"[NOVR] Registered game input action \"{actionName}\" (bind it in the game's controls settings).");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[NOVR] Could not register the \"{actionName}\" game input action: {e}");
        }
    }

    /// <summary>The action's button went down this frame.</summary>
    public static bool Pressed(string actionName)
    {
        try
        {
            if (!Registered.Contains(actionName))
            {
                return false;
            }

            if (!Known.TryGetValue(actionName, out var exists))
            {
                if (!Rewired.ReInput.isReady)
                {
                    return false;
                }

                exists = Rewired.ReInput.mapping.GetAction(actionName) != null;
                Known[actionName] = exists;
                if (!exists)
                {
                    Debug.LogWarning($"[NOVR] \"{actionName}\" is not known to the game's input system yet; restart the game once so it can be bound.");
                }
            }

            return exists && GameManager.playerInput != null && GameManager.playerInput.GetButtonDown(actionName);
        }
        catch
        {
            return false; // action not registered (yet)
        }
    }

    private static MethodInfo FindRegister()
    {
        if (_register != null)
        {
            return _register;
        }

        Type? manager = null;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            manager = assembly.GetType("InputFramework.ExtraInputManager", false);
            if (manager != null) break;
        }

        if (manager == null) throw new TypeLoadException("InputFramework.ExtraInputManager");

        if (!_searched)
        {
            _searched = true;
            manager.GetMethod("LoadPendingActions", BindingFlags.Static | BindingFlags.Public, null, Type.EmptyTypes, null)
                ?.Invoke(null, null);
        }

        _register = manager.GetMethod("RegisterAction", BindingFlags.Static | BindingFlags.Public, null,
                        new[] { typeof(string), typeof(Rewired.InputActionType), typeof(string) }, null)
                    ?? throw new MissingMethodException(manager.FullName, "RegisterAction");
        return _register;
    }
}
