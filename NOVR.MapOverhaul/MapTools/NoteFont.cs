using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using NoMapOverhaul.MapTools.Text;
using TMPro;

namespace NoMapOverhaul.MapTools;

/// <summary>Filters note text before TMP can warn about missing glyphs or add them to a dynamic atlas.</summary>
internal sealed class NoteFont
{
    private const byte Unknown = 0;
    private const byte Missing = 1;
    private const byte Present = 2;

    private static readonly ConditionalWeakTable<TMP_FontAsset, NoteFont> Fonts = new();
    private static TMP_FontAsset? _lastFont;
    private static NoteFont? _lastNoteFont;

    private readonly TMP_FontAsset _font;
    private readonly byte[] _latin1 = new byte[256];
    private readonly Dictionary<uint, bool> _characters = new();
    private readonly HashSet<TMP_FontAsset> _searched = new();
    private readonly Func<uint, bool> _contains;

    private NoteFont(TMP_FontAsset font)
    {
        _font = font;
        _contains = Contains;
    }

    public static string Filter(string text, TMP_FontAsset? font)
    {
        if (font == null) return string.Empty;
        NoteFont cached;
        if (ReferenceEquals(font, _lastFont))
        {
            cached = _lastNoteFont!;
        }
        else
        {
            cached = Fonts.GetValue(font, Create);
            _lastFont = font;
            _lastNoteFont = cached;
        }

        return cached.FilterText(text);
    }

    private static NoteFont Create(TMP_FontAsset font) => new(font);

    private string FilterText(string text)
    {
        if (!Contains('?')) return string.Empty;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch < 256)
            {
                var state = _latin1[ch];
                if (state == Present) continue;
                if (state == Unknown && Contains(ch)) continue;
            }
            else if (!char.IsSurrogate(ch) && Contains(ch))
            {
                continue;
            }

            return TextTool.ReplaceUnsupportedCharacters(text, _contains);
        }

        return text;
    }

    private bool Contains(uint character)
    {
        if (character < 256)
        {
            var state = _latin1[character];
            if (state != Unknown) return state == Present;
        }
        else if (_characters.TryGetValue(character, out var cached))
        {
            return cached;
        }

        _searched.Clear();
        var result = Find(_font, character);
        if (result == Lookup.Missing && TMP_Settings.fallbackFontAssets != null)
        {
            foreach (var fallback in TMP_Settings.fallbackFontAssets)
            {
                result = Find(fallback, character);
                if (result != Lookup.Missing) break;
            }
        }

        if (result == Lookup.Missing) result = Find(TMP_Settings.defaultFontAsset, character);
        var present = result == Lookup.Present || result == Lookup.Missing && TMP_Settings.defaultSpriteAsset != null &&
            TMP_SpriteAsset.SearchForSpriteByUnicode(TMP_Settings.defaultSpriteAsset, character, true, out _) != null;
        if (character < 256)
        {
            _latin1[character] = present ? Present : Missing;
        }
        else
        {
            // Changing snapshots must not retain an unbounded history of rejected characters.
            if (_characters.Count >= 4096) _characters.Clear();
            _characters[character] = present;
        }

        return present;
    }

    private Lookup Find(TMP_FontAsset? font, uint character)
    {
        if (font == null || !_searched.Add(font)) return Lookup.Missing;
        if (font.characterLookupTable.ContainsKey(character)) return Lookup.Present;
        // TMP tries to populate a dynamic font before searching its fallbacks. Stop here even if a later font has
        // the glyph: the per-note limit cannot bound atlas growth across changing snapshots.
        if (font.atlasPopulationMode != AtlasPopulationMode.Static) return Lookup.Dynamic;
        if (font.fallbackFontAssetTable != null)
        {
            foreach (var fallback in font.fallbackFontAssetTable)
            {
                var result = Find(fallback, character);
                if (result != Lookup.Missing) return result;
            }
        }

        return Lookup.Missing;
    }

    private enum Lookup { Missing, Present, Dynamic }
}
