using TMPro;

namespace NoMapOverhaul.Drawing;

internal static class TextTypesetting
{
    /// <summary>
    /// Typesets <paramref name="text"/> now, even while it is disabled or hidden, and says whether it did. TextMeshPro
    /// skips it without a word before its Awake, or when it finds no canvas, as under a map that went inactive. Its
    /// textInfo then still holds an earlier text, partly overwritten by any size it measured since, so the vertex
    /// indices of its characters no longer fit its meshes. Every one of those exits leaves havePropertiesChanged set,
    /// and the path that typesets clears it.
    /// </summary>
    public static bool TypesetNow(TMP_Text text)
    {
        text.ForceMeshUpdate(ignoreActiveState: true);
        return !text.havePropertiesChanged;
    }
}
