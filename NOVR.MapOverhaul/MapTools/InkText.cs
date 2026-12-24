using TMPro;
using UnityEngine;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// Dark text on a filled control. The menu's text copies the HUD's additive material, which can only brighten what's
/// under it, so ink drawn with it vanishes into the fill. Text in the ink colour takes a copy of the font's own
/// material instead, which blends ordinarily, and goes back to the HUD's when its colour does. The copy is heavier
/// and hard-edged, because without the additive glow the font's thin, soft strokes cover too little of each pixel to
/// read at the menu's sizes.
/// </summary>
internal static class InkText
{
    private const float Weight = 0.25f;

    private static Material? _ink;
    private static TMP_FontAsset? _inkFont;

    public static void Sync(TMP_Text text, Color ink, TMP_Text hudStyle)
    {
        var material = text.color == ink ? Material(hudStyle) : hudStyle.fontSharedMaterial;
        if (!ReferenceEquals(text.fontSharedMaterial, material))
        {
            text.fontSharedMaterial = material;
        }
    }

    private static Material Material(TMP_Text hudStyle)
    {
        var font = hudStyle.font;
        if (_ink != null && ReferenceEquals(_inkFont, font))
        {
            return _ink;
        }

        if (font == null || font.material == null)
        {
            return hudStyle.fontSharedMaterial;
        }

        if (_ink != null)
        {
            Object.Destroy(_ink);
        }

        _ink = new Material(font.material);
        _ink.SetFloat(ShaderUtilities.ID_FaceDilate, Weight);
        _ink.SetFloat(ShaderUtilities.ID_OutlineSoftness, 0f);
        _inkFont = font;
        return _ink;
    }
}
