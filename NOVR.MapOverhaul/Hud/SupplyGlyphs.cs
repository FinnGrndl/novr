using System.Collections.Generic;
using UnityEngine;

namespace NoMapOverhaul.Hud;

/// <summary>
/// The fuel and ammo glyphs from <see cref="SupplyGlyphShapes"/>, drawn once into small white textures the game tints
/// like its own icons, with mipmaps so the map's small icons don't shimmer.
/// </summary>
internal static class SupplyGlyphs
{
    private const int Size = 64;

    private static readonly Dictionary<(SupplyKind, bool), Sprite> Sprites = new();

    /// <summary>
    /// Draws all four at startup: drawing one takes several milliseconds, which on first use would land in the frame the
    /// gear goes down or a source's map icon appears.
    /// </summary>
    public static void Build()
    {
        for (var kind = SupplyKind.Ammo; kind <= SupplyKind.Fuel; kind++)
        {
            For(kind, forMap: false);
            For(kind, forMap: true);
        }
    }

    public static Sprite For(SupplyKind kind, bool forMap)
    {
        if (Sprites.TryGetValue((kind, forMap), out var sprite) && sprite != null)
        {
            return sprite;
        }

        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true)
        {
            name = "BaanishSupply" + kind + (forMap ? "Map" : "Hud"),
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            hideFlags = HideFlags.HideAndDontSave,
        };
        var alpha = SupplyGlyphShapes.Alpha(kind, forMap, Size);
        var pixels = new Color32[alpha.Length];
        for (var i = 0; i < alpha.Length; i++)
        {
            pixels[i] = new Color32(255, 255, 255, alpha[i]);
        }

        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        sprite = Sprite.Create(texture, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = texture.name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        Sprites[(kind, forMap)] = sprite;
        return sprite;
    }
}
