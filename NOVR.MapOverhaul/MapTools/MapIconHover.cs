using System.Collections.Generic;
using HarmonyLib;
using NoMapOverhaul.MapTools.Circle;
using NoMapOverhaul.Vr;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NoMapOverhaul.MapTools;

internal sealed class MapIconHover
{
    private static readonly System.Reflection.FieldInfo? Tooltip = AccessTools.Field(typeof(DynamicMap), "toolTip");
    private static readonly System.Reflection.FieldInfo? LastRefresh = AccessTools.Field(typeof(MapToolTip), "lastRefresh");
    private static readonly System.Reflection.FieldInfo? ThinCircle = AccessTools.Field(typeof(MapToolTip), "circleThin");
    private static readonly System.Reflection.FieldInfo? WeaponCircle = AccessTools.Field(typeof(MapToolTip), "circle1");
    private static readonly System.Reflection.FieldInfo? DetectionCircle = AccessTools.Field(typeof(MapToolTip), "circle2");

    private readonly List<RaycastResult> _hits = new();
    private PointerEventData? _pointer;
    private EventSystem? _events;
    private DynamicMap? _map;
    private MapIcon? _shown;
    private uint _centerId;
    private UnitMapIcon? _centerIcon;

    public void Update(DynamicMap map, MapPointerCatcher? catcher, uint centerId)
    {
        if (catcher == null || !catcher.isActiveAndEnabled)
        {
            Reset();
            return;
        }

        SetMap(map);

        if (_centerId != centerId)
        {
            _centerId = centerId;
            _centerIcon = centerId != 0 ? FindUnitIcon(map, centerId) : null;
        }

        if (!CanHover(_centerIcon))
        {
            _centerIcon = null;
        }

        var next = _centerIcon ?? (catcher.Hovered && map.IsCursorInMapRectangle() ? Hit(catcher) : null);
        if (!ReferenceEquals(_shown, next))
        {
            _shown = next;
            if (next != null)
            {
                map.DisplayTooltip(next);
            }
            else
            {
                map.HideTooltip();
            }
        }
    }

    public CircleRanges ReadCircleRanges(DynamicMap map, uint unitId)
    {
        if (FindUnitIcon(map, unitId) is not { } icon ||
            Tooltip?.GetValue(map) is not MapToolTip tooltip || LastRefresh == null ||
            ThinCircle?.GetValue(tooltip) is not Sprite thin)
        {
            return default;
        }

        SetMap(map);
        // A fast click can beat the tooltip's refresh throttle. Refresh once for the picked icon, not on drag frames.
        LastRefresh.SetValue(tooltip, float.NegativeInfinity);
        map.DisplayTooltip(icon);
        _shown = icon;

        if (map.mapDisplayFactor <= 0f || map.iconLayer == null)
        {
            return default;
        }

        var iconSpace = map.iconLayer.transform;
        float Radius(System.Reflection.FieldInfo? field)
        {
            if (field?.GetValue(tooltip) is not Image image || !image.isActiveAndEnabled || image.sprite != thin)
            {
                return 0f;
            }

            var horizontal = Vector3.right * image.rectTransform.rect.width;
            var diameter = iconSpace.InverseTransformVector(image.rectTransform.TransformVector(horizontal)).magnitude;
            return CircleRanges.GradientEdgeRadius(diameter, map.mapDisplayFactor);
        }

        return new CircleRanges(icon.unit.definition.unitName ?? "Unit", Radius(WeaponCircle), Radius(DetectionCircle));
    }

    public void Reset()
    {
        if (_map != null && !ReferenceEquals(_shown, null))
        {
            _map.HideTooltip();
        }

        _map = null;
        _shown = null;
        _centerId = 0;
        _centerIcon = null;
    }

    private void SetMap(DynamicMap map)
    {
        if (_map != map)
        {
            Reset();
            _map = map;
        }
    }

    private static UnitMapIcon? FindUnitIcon(DynamicMap map, uint id)
    {
        foreach (var icon in map.mapIcons)
        {
            if (icon is UnitMapIcon unit && CanHover(unit) && unit.unit != null && unit.unit.persistentID.Id == id)
            {
                return unit;
            }
        }

        return null;
    }

    private MapIcon? Hit(MapPointerCatcher catcher)
    {
        var events = EventSystem.current;
        if (events == null)
        {
            return null;
        }

        if (_pointer == null || _events != events)
        {
            _events = events;
            _pointer = new PointerEventData(events);
        }

        _pointer.position = MapScreen.EventPointer;
        events.RaycastAll(_pointer, _hits);
        MapIcon? next = null;
        if (_hits.Count > 0 && _hits[0].gameObject == catcher.gameObject)
        {
            for (var i = 1; i < _hits.Count; i++)
            {
                var hit = _hits[i].gameObject;
                if (hit.GetComponentInParent<MapToolTip>() != null)
                {
                    continue;
                }

                var icon = hit.GetComponentInParent<MapIcon>();
                next = CanHover(icon) ? icon : null;
                break;
            }
        }

        _hits.Clear();
        return next;
    }

    private static bool CanHover(MapIcon? icon) =>
        icon != null && icon.isActiveAndEnabled && icon.iconImage != null &&
        icon.iconImage.isActiveAndEnabled && icon.iconImage.raycastTarget;
}
