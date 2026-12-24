using System.Collections;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Rewired;
using NoMapOverhaul.Vr;
using UnityEngine;
using FlatVector = System.Numerics.Vector2;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// Hands the left mouse button and, while a tool types, the keyboard to the active tool, and right clicks on the map to
/// the host. Nothing in the game is patched.
/// <para>
/// Clicks: the game has one left-click path on the map by default, the event system's click on a unit icon
/// (<c>MapIcon.OnPointerClick</c>), and <see cref="MapPointerCatcher"/> covers the icons to take it. The game's other
/// map selection, <c>DynamicMap.SelectFromMap</c>, runs on the Rewired "Select" action, which is bound to Enter, not
/// the mouse. The game reads right clicks itself for move orders, so the host decides whether one is the tools' (see
/// <see cref="RightClickRule"/>).
/// </para>
/// <para>
/// Drags pan the map (<c>DynamicMap.MapControls</c>), which a click-only tool keeps. For a tool that captures drags, the
/// map is held still (<see cref="HoldMap"/>) and the player's Rewired mouse maps are off until the button comes up, even
/// when the drag is cut short: the game would zoom on the wheel, and read a button still held as Fire once the map closes.
/// Up to 0.35.3 the game also panned on Rewired's mouse axes.
/// </para>
/// <para>
/// Typing: the keyboard maps and the Escape menu are off while the tool captures the keyboard, the way the game's chat
/// box does it, and the chat's cursor flag is raised, which is what other mods (NOAutopilot) check before reading their
/// hotkeys. All of it comes back once Enter and Escape are up, since Rewired would read a key still held as a fresh press.
/// </para>
/// <para>
/// The chat box, a dialogue, and the aircraft selection menu each turn the Escape menu off while open and back on as
/// they close. Typing doesn't start while one of them is open (the chat box would also read the same keys, and Enter
/// would send the text as chat), or while anything else holds the Escape menu off, so it always starts from Escape on
/// and chat off. On release, Escape comes back on only if none of them is open by then: one that opened meanwhile owns it.
/// </para>
/// </summary>
internal sealed class MapToolInput
{
    /// <summary>The game UIs that switch <c>GameplayUI.AllowPauseKeybind</c> off while they're open.</summary>
    private const CursorFlags PauseKeyOwners = CursorFlags.Chat | CursorFlags.Dialogue | CursorFlags.SelectionMenu;

    /// <summary>A press that moves further than this, in screen pixels, pans the map rather than clicking.</summary>
    private const float ClickSlop = 6f;

    /// <summary>How near a unit's map icon the cursor must be to anchor to it, in icon units: a little past a typical icon's edge.</summary>
    private const float UnitReach = 12f;

    /// <summary>How far, in screen pixels, the map may carry the last reported point from under a still cursor before the tool hears of it again.</summary>
    private const float MapDrift = 1f;

    /// <summary>
    /// The game's note that a left press began on the full map, which it pans by from 0.35.4 on. Null in a version
    /// without it. Looked up without AccessTools, which logs a missing field itself.
    /// </summary>
    private static readonly AccessTools.FieldRef<DynamicMap, bool>? MapPressed =
        typeof(DynamicMap).GetField("isPointerDown", BindingFlags.Instance | BindingFlags.NonPublic) is { } field && field.FieldType == typeof(bool)
            ? AccessTools.FieldRefAccess<DynamicMap, bool>(field)
            : null;

    private ControllerMapSuspension _mouse = new(ControllerType.Mouse);
    private readonly ControllerMapSuspension _keyboard = new(ControllerType.Keyboard);
    private readonly ControllerMapSuspension _wheel = new(ControllerType.Mouse);
    private bool _holdingPauseKey;
    private bool _pressed;
    private bool _panned;
    private bool _dragging;
    private bool _holdingMap;
    private Vector2 _pressAt;
    private Vector2 _lastAt;
    private FlatVector _lastMeters;
    private MapTool? _pointerOver;

    public static bool MapPressFound => MapPressed != null;

    /// <summary>The keyboard belongs to a tool, so the undo and redo keys stay quiet.</summary>
    public bool Typing => _keyboard.IsSuspended;

    /// <summary>Where the cursor is on the map this frame, in meters, while a tool is active and nothing covers the map; else null.</summary>
    public FlatVector? Hover { get; private set; }

    /// <summary>Where the cursor is on the map, in meters, whatever covers it: for the closed rail, which has no catcher.</summary>
    public static FlatVector CursorMeters(DynamicMap map) => ToMeters(map, map.iconLayer.transform, MapScreen.Mouse);

    public static float PixelsPerIconUnit(DynamicMap map) =>
        MapScreen.Scale(map.iconLayer.transform) / map.mapImage.transform.localScale.x;

    public bool CaptureMenuKeyboard() => TakeKeyboard(null);

    /// <summary>
    /// A press on a menu panel: the mouse maps stay off and the map stays still until the button comes up, so a drag on
    /// the colour wheel doesn't pan the map under it.
    /// </summary>
    public void HoldMouseUntilRelease()
    {
        _mouse.Suspend();
        EndPress();
        _holdingMap = true;
    }

    /// <summary>
    /// Per frame, after <see cref="Update"/>. Keeps the map still from a press that a tool's drag took, or that began on
    /// the menu (<paramref name="menuHovered"/>), until the button comes up. The game notes the press in its Update and
    /// pans from a later frame, once the cursor has moved 10 pixels, so forgetting the press here, in LateUpdate, comes in time.
    /// </summary>
    public void HoldMap(DynamicMap map, bool menuHovered)
    {
        _holdingMap = MapScreen.Button0 && (_holdingMap || _dragging || (menuHovered && MapScreen.Button0Down));
        if (_holdingMap && MapPressed != null)
        {
            MapPressed(map) = false;
        }
    }

    /// <summary>
    /// Per frame. Delivers this frame's pointer and keyboard events to the active tool, if any. While a menu panel is
    /// open (<paramref name="menuPanel"/>) the map takes no tool input, and the keyboard is the panel's only if it has a
    /// text field (<paramref name="menuKeyboard"/>).
    /// </summary>
    public void Update(DynamicMap map, MapPointerCatcher? catcher, MapTool? tool, bool menuPanel = false, bool menuKeyboard = false)
    {
        Hover = null;
        var over = !menuPanel && catcher != null && catcher.Hovered ? tool : null;
        if (_pointerOver != null && _pointerOver != over)
        {
            _pointerOver.OnPointerLeave();
        }

        _pointerOver = over;
        if (menuPanel)
        {
            EndPress();
            catcher?.TakePress();
            catcher?.TakeRightPress();
            if (menuKeyboard)
            {
                TakeKeyboard(null);
            }
            else
            {
                ReleaseKeyboard(immediately: false);
                HoldPauseKey();
            }

            return;
        }

        ReleasePauseKey(immediately: false);

        if (tool == null || catcher == null)
        {
            EndPress();
            ReleaseKeyboard(immediately: false);
            return;
        }

        UpdateKeyboard(tool);
        UpdatePointer(map, catcher, tool);
        if (tool.CapturesKeyboard)
        {
            // A click that starts typing takes the keys now, before the game reads the next frame's. Their text arrives next frame.
            TakeKeyboard(tool);
        }
    }

    /// <summary>Where a right press on the map landed this frame, if there was one. A press on the menu doesn't count.</summary>
    public MapPointer? TakeRightClick(DynamicMap map, MapPointerCatcher? catcher, bool snapUnits = false) =>
        catcher != null && catcher.TakeRightPress() ? Pointer(map, MapScreen.Mouse, snapUnits) : null;

    /// <summary>The tool is being switched off: forget its press. Its half-drawn work is its own to drop.</summary>
    public void Cancel()
    {
        EndPress();
        ReleaseKeyboard(immediately: false);
    }

    /// <summary>Teardown: gives the keyboard straight back, and the mouse once its button is up unless the game is quitting.</summary>
    public void Reset(bool gameQuitting)
    {
        EndPress(gameQuitting);
        ReleaseKeyboard(immediately: true);
        ReleasePauseKey(immediately: true);
        _wheel.Resume();
    }

    private void UpdatePointer(DynamicMap map, MapPointerCatcher catcher, MapTool tool)
    {
        Vector2 mouse = MapScreen.Mouse;
        FlatVector? hover = null;
        if (catcher.Hovered)
        {
            hover = ToMeters(map, map.iconLayer.transform, mouse);
            Hover = hover;
        }

        var snap = tool.SnapsToUnits;
        if (catcher.TakePress())
        {
            EndPress();
            _pressed = true;
            _panned = false;
            _pressAt = _lastAt = mouse;
            _dragging = tool.CapturesDrag;
            if (_dragging)
            {
                _mouse.Suspend();
                tool.OnPointerDown(TrackPointer(map, mouse, snap, hover));
            }

            return;
        }

        if (_pressed)
        {
            _panned |= (mouse - _pressAt).sqrMagnitude > ClickSlop * ClickSlop;
            if (MapScreen.Button0)
            {
                if (_dragging)
                {
                    _mouse.KeepSuspended();
                }

                if (!_dragging || !PointerMoved(map, mouse))
                {
                    return;
                }

                tool.OnPointerDrag(TrackPointer(map, mouse, snap, hover));
                return;
            }

            var dragging = _dragging;
            EndPress();
            if (dragging)
            {
                tool.OnPointerUp(Pointer(map, mouse, snap, hover));
                return;
            }

            if (_panned)
            {
                return;
            }

            tool.OnClick(Pointer(map, _pressAt, snap));
            return;
        }

        if (!catcher.Hovered || !PointerMoved(map, mouse))
        {
            return;
        }

        tool.OnPointerMove(TrackPointer(map, mouse, snap, hover));
    }

    /// <summary>
    /// Whether the cursor is somewhere else on the map than the tool last heard: the mouse moved, or the map moved under
    /// a still mouse, as the full map does while it follows the aircraft. A tool keeps the last point it heard (the
    /// eraser hit-tests it every frame), so it would otherwise act on ground that has slid away from the cursor.
    /// </summary>
    private bool PointerMoved(DynamicMap map, Vector2 mouse)
    {
        if (mouse != _lastAt)
        {
            return true;
        }

        var factor = map.mapDisplayFactor;
        var lastOnScreen = MapScreen.ToScreen(map.iconLayer.transform.TransformPoint(new Vector3(_lastMeters.X * factor, _lastMeters.Y * factor, 0f)));
        return (lastOnScreen - mouse).sqrMagnitude > MapDrift * MapDrift;
    }

    private MapPointer TrackPointer(DynamicMap map, Vector2 mouse, bool snapUnits, FlatVector? knownMeters)
    {
        var pointer = Pointer(map, mouse, snapUnits, knownMeters);
        _lastAt = mouse;
        _lastMeters = pointer.Position;
        return pointer;
    }

    private void UpdateKeyboard(MapTool tool)
    {
        if (!tool.CapturesKeyboard)
        {
            ReleaseKeyboard(immediately: false);
            return;
        }

        if (!TakeKeyboard(tool))
        {
            return;
        }

        foreach (var character in Input.inputString)
        {
            tool.OnTextInput(character == '\r' ? '\n' : character);
        }

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            tool.OnTextInput('\u001b');
        }
    }

    /// <summary>False, and the typing cancelled, while a game UI that owns the Escape menu is open.</summary>
    private bool TakeKeyboard(MapTool? tool)
    {
        if (_keyboard.IsSuspended)
        {
            _keyboard.KeepSuspended();
            return true;
        }

        if (CursorManager.GetFlag(PauseKeyOwners) || (!GameplayUI.AllowPauseKeybind && !_holdingPauseKey))
        {
            tool?.OnTextInput('\u001b');
            return false;
        }

        _keyboard.Suspend();
        if (!_keyboard.IsSuspended)
        {
            tool?.OnTextInput('\u001b');
            return false;
        }

        _holdingPauseKey = false; // the keyboard's to give back now
        GameplayUI.AllowPauseKeybind = false;
        CursorManager.SetFlag(CursorFlags.Chat, true);
        return true;
    }

    /// <summary>
    /// A menu panel without a text field holds only the Escape menu off, so Escape closes the panel instead of opening
    /// the game's menu, and every other key, the map key among them, reaches the game. Taken and given back as the
    /// keyboard is: not while a game UI owns the Escape menu, and on again once Escape is up and none of them is open.
    /// </summary>
    private void HoldPauseKey()
    {
        if (!_holdingPauseKey && (_keyboard.IsSuspended || CursorManager.GetFlag(PauseKeyOwners) || !GameplayUI.AllowPauseKeybind))
        {
            return;
        }

        // Again each frame: the chat box turns it back on as it closes.
        _holdingPauseKey = true;
        GameplayUI.AllowPauseKeybind = false;
    }

    private void ReleasePauseKey(bool immediately)
    {
        if (!_holdingPauseKey || (!immediately && Input.GetKey(KeyCode.Escape)))
        {
            return;
        }

        _holdingPauseKey = false;
        if (!CursorManager.GetFlag(PauseKeyOwners))
        {
            GameplayUI.AllowPauseKeybind = true;
        }
    }

    private void ReleaseKeyboard(bool immediately)
    {
        if (!_keyboard.IsSuspended ||
            (!immediately && (Input.GetKey(KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter) || Input.GetKey(KeyCode.Escape))))
        {
            return;
        }

        _keyboard.Resume();
        CursorManager.SetFlag(CursorFlags.Chat, false);
        if (!CursorManager.GetFlag(PauseKeyOwners))
        {
            GameplayUI.AllowPauseKeybind = true;
        }
    }

    /// <summary>
    /// The game zooms the map with the wheel wherever the pointer is (<c>DynamicMap.MapControls</c>), so the mouse maps
    /// are off while the pointer is on a menu part that takes the wheel itself. They stay off through a press that
    /// began there, so dragging off it doesn't pan the map (up to 0.35.3; <see cref="HoldMap"/> covers later versions).
    /// </summary>
    public void HoldWheel(bool menuTakesWheel)
    {
        if (menuTakesWheel)
        {
            _wheel.Suspend();
            _wheel.KeepSuspended();
        }
        else if (!MapScreen.Button0)
        {
            _wheel.Resume();
        }
    }

    /// <summary>
    /// Gives the mouse maps back once the left button is up. A drag cut short while it's held (a right-click cancel,
    /// the map closing, the tools or the mod switched off) hands the maps to a coroutine on BepInEx's own object that
    /// waits for the release, since this may be the last frame the mod runs.
    /// </summary>
    private void EndPress(bool gameQuitting = false)
    {
        _pressed = false;
        _dragging = false;
        if (!_mouse.IsSuspended)
        {
            return;
        }

        if (gameQuitting || !MapScreen.Button0)
        {
            _mouse.Resume();
            return;
        }

        ThreadingHelper.Instance.StartCoroutine(ResumeOnRelease(_mouse));
        _mouse = new ControllerMapSuspension(ControllerType.Mouse);
    }

    private static IEnumerator ResumeOnRelease(ControllerMapSuspension mouse)
    {
        while (MapScreen.Button0)
        {
            mouse.KeepSuspended();
            yield return null;
        }

        mouse.Resume();
    }

    /// <summary>
    /// Screen to map through the icon layer, the same space the game places unit icons in and this mod draws in: map
    /// units are meters times <c>mapDisplayFactor</c>. The unit is the nearest unit icon within reach, and the aircraft
    /// the nearest aircraft icon within reach.
    /// </summary>
    private static MapPointer Pointer(DynamicMap map, Vector2 screen, bool snapUnits, FlatVector? knownMeters = null)
    {
        var layer = map.iconLayer.transform;
        var meters = knownMeters ?? ToMeters(map, layer, screen);
        if (!snapUnits)
        {
            return new MapPointer(meters, null, null);
        }

        var (unit, aircraft) = NearestUnits(map, layer, screen);
        return new MapPointer(meters, unit, aircraft);
    }

    private static (MapPoint? Unit, MapPoint? Aircraft) NearestUnits(DynamicMap map, Transform layer, Vector2 screen)
    {
        var pixelsPerIconUnit = PixelsPerIconUnit(map);
        var nearest = UnitReach * pixelsPerIconUnit * (UnitReach * pixelsPerIconUnit);
        var nearestAircraft = nearest;
        UnitMapIcon? found = null;
        UnitMapIcon? foundAircraft = null;
        var icons = map.mapIcons;
        for (var i = 0; i < icons.Count; i++)
        {
            if (icons[i] is not UnitMapIcon icon || icon == null)
            {
                continue;
            }

            var iconImage = icon.iconImage;
            if (iconImage == null)
            {
                continue;
            }

            var pos = MapScreen.ToScreen(iconImage.transform.position);
            var dx = pos.x - screen.x;
            var dy = pos.y - screen.y;
            var distance = dx * dx + dy * dy;
            // nearest <= nearestAircraft holds throughout, so anything outside nearestAircraft can beat neither.
            if (!(distance < nearestAircraft))
            {
                continue;
            }

            if (icon.unit == null || !icon.isActiveAndEnabled || !iconImage.enabled)
            {
                continue;
            }

            if (distance < nearest)
            {
                nearest = distance;
                found = icon;
            }

            if (icon.unit is Aircraft)
            {
                nearestAircraft = distance;
                foundAircraft = icon;
            }
        }

        return (IconPoint(map, layer, found), IconPoint(map, layer, foundAircraft));
    }

    private static MapPoint? IconPoint(DynamicMap map, Transform layer, UnitMapIcon? icon) =>
        icon == null ? null : new MapPoint(ToMeters(map, layer, MapScreen.ToScreen(icon.iconImage.transform.position)), icon.unit.persistentID.Id);

    private static FlatVector ToMeters(DynamicMap map, Transform layer, Vector2 screen)
    {
        var local = layer.InverseTransformPoint(MapScreen.ToWorld(screen));
        return new FlatVector(local.x, local.y) / map.mapDisplayFactor;
    }
}
