using NoMapOverhaul.Vr;
using UnityEngine;
using UnityEngine.EventSystems;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// Records whether the cursor is over a rail cell, for the hover name tag and the brighter icon. A Button tracks the
/// same thing but keeps it protected. Like <see cref="MapPointerCatcher"/>, it only records; the menu reads it.
/// </summary>
internal sealed class MenuHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private bool _hovered;

    /// <summary>NOVR: in VR the pointer's enter and exit events reach only the innermost handler, so hover is read from the rectangle.</summary>
    public bool Hovered
    {
        get => MapScreen.Vr ? MapScreen.Over((RectTransform)transform) : _hovered;
        private set => _hovered = value;
    }

    void IPointerEnterHandler.OnPointerEnter(PointerEventData eventData) => Hovered = true;

    void IPointerExitHandler.OnPointerExit(PointerEventData eventData) => Hovered = false;

    /// <summary>Hidden with the rail closed or the map closed: no exit event arrives.</summary>
    private void OnDisable() => Hovered = false;
}
