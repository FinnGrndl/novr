using System;
using System.Collections.Generic;
using System.Numerics;

namespace NoMapOverhaul.MapTools;

/// <summary>A box on screen in pixels, Y down from the screen's top-left corner.</summary>
internal readonly struct PixelBox
{
    public PixelBox(float x, float y, float width, float height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    public float X { get; }

    public float Y { get; }

    public float Width { get; }

    public float Height { get; }

    public float Right => X + Width;

    public float Bottom => Y + Height;

    public static PixelBox Around(float centerX, float centerY, float width, float height) =>
        new(centerX - width * 0.5f, centerY - height * 0.5f, width, height);

    public PixelBox Grown(float by) => new(X - by, Y - by, Width + 2f * by, Height + 2f * by);

    /// <summary>Touching edges don't count, so boxes a gap apart may meet at the gap's edge.</summary>
    public bool Overlaps(PixelBox other) => X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;

    public override string ToString() => $"({X:0.#}, {Y:0.#}) {Width:0.#} x {Height:0.#}";
}

/// <summary>
/// What the map tools menu needs to know of the screen around the full map: the game's HUD boxes, and where the label
/// naming a drawing's author goes beside the cursor. Works in screen pixels, Y down, and hands back design pixels from the
/// map's top-left corner, the units <see cref="MapToolMenu"/> draws in.
/// </summary>
internal static class MenuLayout
{
    /// <summary>
    /// From the cursor's hot spot to the author label, in design pixels. The pointer's arrow hangs right and down from
    /// the hot spot, so the label starts right of it and a little below its tip, and flipped, just left of or above the tip.
    /// </summary>
    public const float AuthorLabelRight = 22f;

    public const float AuthorLabelDown = 6f;
    public const float AuthorLabelLeft = 8f;
    public const float AuthorLabelUp = 4f;

    /// <summary>The author label stays this far inside the map's edge, which clips it.</summary>
    public const float AuthorLabelMargin = 4f;

    /// <summary>
    /// The game's HUD around the full map: the speed, altitude, and attitude readouts along the top, the mission clock the
    /// game shows there instead while the player has no aircraft, and the columns of MFD buttons down both sides, from the
    /// game's VirtualMFD in its level1 scene (tools/dump_map_ui.py prints them). Centres and sizes in the canvas units of a
    /// 1920x1080 screen, from the screen's centre, Y up. Its canvas scales with the screen's height, as the map's does, so
    /// these keep their place beside the map at any resolution.
    /// </summary>
    private static readonly (float X, float Y, float Width, float Height)[] HudBoxes =
    {
        (-450f, 490f, 120f, 35f),
        (450f, 490f, 120f, 35f),
        (0f, 490f, 50f, 50f),
        (0f, 490f, 110f, 32f), // clockPanel fits its text, "00:00:12" 91 wide plus 5 either side, with room for wider digits
        (-480f, 0f, 50f, 550f),
        (480f, 0f, 50f, 550f),
    };

    /// <summary>The game's HUD boxes on a screen of this size, with its canvases at <paramref name="canvasScale"/> pixels per unit.</summary>
    public static PixelBox[] GameHud(float screenWidth, float screenHeight, float canvasScale)
    {
        var boxes = new PixelBox[HudBoxes.Length];
        for (var i = 0; i < HudBoxes.Length; i++)
        {
            var (x, y, width, height) = HudBoxes[i];
            boxes[i] = PixelBox.Around(screenWidth * 0.5f + x * canvasScale, screenHeight * 0.5f - y * canvasScale, width * canvasScale,
                height * canvasScale);
        }

        return boxes;
    }

    /// <summary>
    /// The top-left corner of the author label, <paramref name="width"/> by <paramref name="height"/> design pixels, beside
    /// the cursor at (<paramref name="cursorX"/>, <paramref name="cursorY"/>) on screen, in design pixels from the map's
    /// top-left corner. It goes right of the pointer's arrow and a little below its tip; past the map's right edge it flips
    /// left of the cursor, and past the bottom edge above it, keeping <see cref="AuthorLabelMargin"/> inside the map. The
    /// first of right-below, left-below, right-above, and left-above that also clears every box in
    /// <paramref name="obstacles"/> (the menu inside the map, the game's HUD) wins; with none clear, the first inside the
    /// map, and with none inside, right-below pushed back into the map.
    /// </summary>
    public static (float X, float Y) AuthorLabel(PixelBox map, float pixelsPerDesign, float cursorX, float cursorY, float width, float height,
        IReadOnlyList<PixelBox> obstacles)
    {
        var w = width * pixelsPerDesign;
        var h = height * pixelsPerDesign;
        var right = cursorX + AuthorLabelRight * pixelsPerDesign;
        var left = cursorX - AuthorLabelLeft * pixelsPerDesign - w;
        var below = cursorY + AuthorLabelDown * pixelsPerDesign;
        var above = cursorY - AuthorLabelUp * pixelsPerDesign - h;
        var inside = map.Grown(-AuthorLabelMargin * pixelsPerDesign);
        PixelBox? fallback = null;
        for (var i = 0; i < 4; i++) // per frame, so no array of candidates
        {
            var box = new PixelBox(i % 2 == 0 ? right : left, i < 2 ? below : above, w, h);
            if (box.X < inside.X || box.Right > inside.Right || box.Y < inside.Y || box.Bottom > inside.Bottom)
            {
                continue;
            }

            var clear = true;
            for (var j = 0; clear && j < obstacles.Count; j++)
            {
                clear = !box.Overlaps(obstacles[j]);
            }

            if (clear)
            {
                return FromMap(map, pixelsPerDesign, box.X, box.Y);
            }

            fallback ??= box;
        }

        return fallback is { } first ? FromMap(map, pixelsPerDesign, first.X, first.Y)
            : FromMap(map, pixelsPerDesign, Math.Max(inside.X, Math.Min(right, inside.Right - w)), Math.Max(inside.Y, Math.Min(below, inside.Bottom - h)));
    }

    private static (float X, float Y) FromMap(PixelBox map, float pixelsPerDesign, float x, float y) =>
        ((x - map.X) / pixelsPerDesign, (y - map.Y) / pixelsPerDesign);
}
