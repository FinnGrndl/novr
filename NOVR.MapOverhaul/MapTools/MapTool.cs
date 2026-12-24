using System;
using System.Collections.Generic;
using System.Numerics;

namespace NoMapOverhaul.MapTools;

/// <summary>A mouse event on the full map, in meters.</summary>
public readonly struct MapPointer
{
    public MapPointer(Vector2 position, MapPoint? unit, MapPoint? aircraft = null)
    {
        Position = position;
        Unit = unit;
        Aircraft = aircraft;
    }

    /// <summary>The ground under the cursor: X east, Y north.</summary>
    public Vector2 Position { get; }

    /// <summary>The unit whose map icon is on or just beside the cursor, as a point anchored to it, or null.</summary>
    public MapPoint? Unit { get; }

    /// <summary>
    /// The aircraft whose map icon is nearest the cursor within the same reach, or null. A parked aircraft's icon sits
    /// under its revetment's, so the nearest unit can be the revetment when the aircraft is the one meant.
    /// </summary>
    public MapPoint? Aircraft { get; }

    /// <summary>The unit under the cursor if there is one, else the fixed point under the cursor.</summary>
    public MapPoint Point => Unit ?? new MapPoint(Position);
}

/// <summary>What the tools share: the drawings, the colour picked in the menu, and the map.</summary>
public interface IMapToolContext : IMapView
{
    /// <summary>Every tool's drawings. Each Add, Remove, Replace, and Clear is one undo step, and the map redraws on its own.</summary>
    ShapeStore Shapes { get; }

    /// <summary>The colour picked in the menu, for new shapes.</summary>
    ShapeColor Color { get; }

    /// <summary>Width of drawn lines, in icon units: the LineWidth setting. Arrowheads grow with it.</summary>
    float LineWidth { get; }

    /// <summary>
    /// Ground or sea height at a point, in meters above sea level, found the way the game's own map jump finds it but
    /// passing through units, so a label never rests on a ship or building the player can't see. It casts a ray, so
    /// call it as a point is picked or previewed, not per frame. 0 where nothing is under the point.
    /// </summary>
    float GroundElevation(Vector2 position);
}

/// <summary>Labels and rings in the 3D view. Requested every frame from <see cref="MapTool.OnFrame"/>, each shows for that frame only.</summary>
public interface IWorldLabels
{
    /// <summary>
    /// Centres text on a point in the 3D view, in the game's HUD label font and size. Position in the game's global
    /// meters: X east, Y up from sea level, Z north. Hidden while the point is behind the camera, and with the HUD.
    /// </summary>
    void Add(Vector3 position, string text, ShapeColor color);

    /// <summary>
    /// <see cref="Add"/>, but with the text's top a line below the point rather than centred on it, so it clears the
    /// game's own HUD marker on a unit.
    /// </summary>
    /// <param name="accent">One line of the text in a colour of its own, or null for the whole text in <paramref name="color"/>.</param>
    void AddBelow(Vector3 position, string text, ShapeColor color, LineAccent? accent = null);

    /// <summary>
    /// Draws a level ring around a point in the 3D view as a thin line, radius in meters, with the centre in the same
    /// global meters as <see cref="Add"/>. Hidden with the HUD, and where it passes behind the camera.
    /// </summary>
    /// <param name="owner">The drawing the ring belongs to, which keeps one ring slot from frame to frame.</param>
    /// <returns>Whether the ring was accepted for display.</returns>
    bool TryRing(Vector3 center, float radius, ShapeColor color, object owner);
}

/// <summary>
/// One entry in the map tools menu. Unity-free, so a tool can be tested with a fake context. Everything is called from
/// the plugin's guarded drawing, so a throw takes the mod's graphics down and builds them again after a pause, without
/// touching the game, the drawings or sharing.
/// While the tool is active, left clicks on the full map come here instead of the game. Right clicks go to the host,
/// which cancels <see cref="InProgress"/> work, removes the tool's own mark (<see cref="HasMarkAt"/>), or deletes a
/// drawing (see <see cref="RightClickRule"/>).
/// </summary>
public abstract class MapTool
{
    protected MapTool(IMapToolContext context) => Context = context;

    /// <summary>The menu label.</summary>
    public abstract string Name { get; }

    /// <summary>
    /// False (the default): dragging still pans the map, and the tool gets <see cref="OnClick"/> for a press and
    /// release that didn't move. True: the tool gets <see cref="OnPointerDown"/>, <see cref="OnPointerDrag"/>, and
    /// <see cref="OnPointerUp"/> instead, and the map stops panning and zooming while the button is held.
    /// </summary>
    public virtual bool CapturesDrag => false;

    /// <summary>True when pointer events for this tool read <see cref="MapPointer.Unit"/>, <see cref="MapPointer.Aircraft"/>, or <see cref="MapPointer.Point"/>.</summary>
    public virtual bool SnapsToUnits => false;

    /// <summary>
    /// True while the tool takes typed text through <see cref="OnTextInput"/>. Meanwhile the game's keyboard controls,
    /// its Escape menu, and the undo and redo keys are off, the way the game's chat box silences them.
    /// </summary>
    public virtual bool CapturesKeyboard => false;

    /// <summary>True while something is half-drawn, such as a placed start or a held stroke. A right-click then drops it through <see cref="OnDeactivate"/>.</summary>
    public virtual bool InProgress => false;

    /// <summary>
    /// True when a right-click at <paramref name="position"/>, in map meters, lands on a mark the tool keeps outside
    /// the drawings, such as the Runway tool's target. The click then goes to <see cref="OnRightClick"/> instead of
    /// deleting a drawing under it.
    /// </summary>
    public virtual bool HasMarkAt(Vector2 position) => false;

    /// <summary>A right-click on the tool's own mark (<see cref="HasMarkAt"/>): removes it.</summary>
    public virtual void OnRightClick(MapPointer pointer)
    {
    }

    /// <summary>The hint in the menu's strip while active, such as the next step or why nothing happened. Return a cached string: the menu reads it every frame.</summary>
    public virtual string Status => string.Empty;

    /// <summary>True while <see cref="Status"/> says why the tool can't do what was asked, such as a limit reached. The strip turns amber and badges the tool.</summary>
    public virtual bool Warning => false;

    /// <summary>Extra buttons in the menu while active. Return the same list until a label changes: the menu reads it every frame.</summary>
    public virtual IReadOnlyList<string> Options => Array.Empty<string>();

    /// <summary>The option shown as picked, or -1.</summary>
    public virtual int PickedOption => -1;

    /// <summary>A short count at the end of the strip, such as characters typed out of the most allowed. Return a cached string.</summary>
    public virtual string Counter => string.Empty;

    /// <summary>
    /// The stored drawing <see cref="DrawOverlay"/> draws again, such as the eraser's highlight, or null. Its labels
    /// take that drawing's slots, not those of an identical drawing.
    /// </summary>
    public virtual MapShape? RedrawnShape => null;

    /// <summary>
    /// The channel of the stored drawing the overlay belongs to, such as the waypoint guide line's route, so it dims
    /// with that drawing on another channel. Null draws at full, as the eraser's highlight must.
    /// </summary>
    public virtual string? OverlayChannel => null;

    /// <summary>Set by <see cref="InvalidateOverlay"/>; the map layer clears it once it has redrawn the overlay.</summary>
    internal bool OverlayInvalid { get; set; }

    protected IMapToolContext Context { get; }

    /// <summary>Picked in the menu, or the menu opened on this tool.</summary>
    public virtual void OnActivate()
    {
    }

    /// <summary>Another tool was picked, the menu or map closed, or a right-click cancelled. Drop anything half-drawn.</summary>
    public virtual void OnDeactivate()
    {
    }

    /// <summary>A new mission: the store is already empty and unit ids mean new units. Forget any per-mission state.</summary>
    public virtual void OnMissionStart()
    {
    }

    /// <summary>The button at this index of <see cref="Options"/> was clicked.</summary>
    public virtual void OnOption(int index)
    {
    }

    public virtual void OnClick(MapPointer pointer)
    {
    }

    public virtual void OnPointerDown(MapPointer pointer)
    {
    }

    public virtual void OnPointerDrag(MapPointer pointer)
    {
    }

    public virtual void OnPointerUp(MapPointer pointer)
    {
    }

    /// <summary>The cursor moved over the map, or the map moved under it, with no button held.</summary>
    public virtual void OnPointerMove(MapPointer pointer)
    {
    }

    /// <summary>The cursor left the map, onto the menu or off the map, or a menu panel opened over it: forget where it was.</summary>
    public virtual void OnPointerLeave()
    {
    }

    /// <summary>A typed character while <see cref="CapturesKeyboard"/>: '\b' is Backspace, '\n' Enter, '\u001b' Escape.</summary>
    public virtual void OnTextInput(char character)
    {
    }

    /// <summary>
    /// Map drawing the tool owns that isn't a stored shape: a rubber-band line while placing, the leg from the aircraft
    /// to the next waypoint, the eraser's highlight. Not erasable and not undone. Called for every tool, active or not,
    /// only when something may have changed it: after <see cref="InvalidateOverlay"/>, when the tool is switched on or
    /// off, a menu option or colour is picked, the drawings or the zoom change, and on each of the game's 10 Hz map
    /// refreshes while it shows a unit or the aircraft. So an event that changes what it draws must invalidate it.
    /// </summary>
    public virtual void DrawOverlay(IMapCanvas canvas)
    {
    }

    /// <summary>Redraws <see cref="DrawOverlay"/> this frame. Call it only when the drawing changes: a long pen stroke is costly to redraw.</summary>
    protected internal void InvalidateOverlay() => OverlayInvalid = true;

    /// <summary>
    /// Every frame, whichever tool is active and whether the map is open or not: advance live state, such as a route
    /// passing a waypoint, and request this frame's 3D labels. No allocations here.
    /// </summary>
    /// <param name="labels">Null while the player has the drawings in the 3D view hidden: skip the work only they need.</param>
    public virtual void OnFrame(IWorldLabels? labels)
    {
    }
}
