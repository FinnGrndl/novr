using System;
using System.Collections.Generic;
using System.Numerics;

namespace NoMapOverhaul.Hud;

/// <summary>
/// The supply glyphs as line art: three rounds for ammo, a jerry can for fuel. Drawn into a square of alpha bytes with a distance per pixel, so the lines keep smooth edges at any size; the map's
/// lines are thicker than the HUD's, since its icons draw smaller. Unity-free, so the glyphs can be drawn outside the game.
/// </summary>
internal static class SupplyGlyphShapes
{
    /// <summary>Line width in glyph units (the glyph spans -1 to 1): the HUD's matches its thin symbology.</summary>
    private const float HudLine = 0.16f;

    private const float MapLine = 0.24f;

    /// <summary>Row by row from the bottom, as a texture takes them.</summary>
    public static byte[] Alpha(SupplyKind kind, bool forMap, int size)
    {
        var lines = kind == SupplyKind.Fuel ? JerryCan() : Rounds();
        var half = (forMap ? MapLine : HudLine) / 2f;
        var pixelsPerUnit = size / 2f;
        var alpha = new byte[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var point = new Vector2((x + 0.5f) / pixelsPerUnit - 1f, (y + 0.5f) / pixelsPerUnit - 1f);
                var distance = float.MaxValue;
                foreach (var line in lines)
                {
                    distance = MathF.Min(distance, DistanceToLine(line, point));
                }

                var cover = Math.Clamp(0.5f - (distance - half) * pixelsPerUnit, 0f, 1f);
                alpha[y * size + x] = (byte)MathF.Round(cover * 255f);
            }
        }

        return alpha;
    }

    private static float DistanceToLine(Vector2[] line, Vector2 point)
    {
        var nearest = float.MaxValue;
        for (var i = 1; i < line.Length; i++)
        {
            var a = line[i - 1];
            var edge = line[i] - a;
            var t = Math.Clamp(Vector2.Dot(point - a, edge) / edge.LengthSquared(), 0f, 1f);
            nearest = MathF.Min(nearest, Vector2.DistanceSquared(point, a + edge * t));
        }

        return MathF.Sqrt(nearest);
    }

    /// <summary>Three rounds side by side: straight cases with rounded noses.</summary>
    private static List<Vector2[]> Rounds()
    {
        const float halfWidth = 0.17f;
        const float bottom = -0.85f;
        const float shoulder = 0.05f;
        const float top = 0.82f;
        const int steps = 16;
        var rounds = new List<Vector2[]>();
        foreach (var x in new[] { -0.6f, 0f, 0.6f })
        {
            var round = new Vector2[steps + 3];
            round[0] = new Vector2(x - halfWidth, bottom);
            for (var i = 0; i <= steps; i++)
            {
                var angle = MathF.PI * i / steps;
                round[i + 1] = new Vector2(x - halfWidth * MathF.Cos(angle), shoulder + (top - shoulder) * MathF.Sin(angle));
            }

            round[steps + 2] = new Vector2(x + halfWidth, bottom);
            rounds.Add(round);
            rounds.Add(new[] { new Vector2(x - halfWidth, bottom), new Vector2(x + halfWidth, bottom) });
        }

        return rounds;
    }

    /// <summary>A jerry can: the body with its spout corner cut off, the spout, the handle on top, and the X on its side.</summary>
    private static List<Vector2[]> JerryCan()
    {
        var body = new[]
        {
            new Vector2(-0.55f, -0.88f), new Vector2(0.6f, -0.88f), new Vector2(0.6f, 0.52f), new Vector2(-0.2f, 0.52f),
            new Vector2(-0.55f, 0.17f), new Vector2(-0.55f, -0.88f),
        };
        var spout = new[] { new Vector2(-0.375f, 0.345f), new Vector2(-0.6f, 0.57f) };
        var handle = new[] { new Vector2(0.05f, 0.52f), new Vector2(0.05f, 0.85f), new Vector2(0.6f, 0.85f), new Vector2(0.6f, 0.52f) };
        var down = new[] { new Vector2(-0.18f, 0.05f), new Vector2(0.3f, -0.6f) };
        var up = new[] { new Vector2(-0.18f, -0.6f), new Vector2(0.3f, 0.05f) };
        return new List<Vector2[]> { body, spout, handle, down, up };
    }
}
