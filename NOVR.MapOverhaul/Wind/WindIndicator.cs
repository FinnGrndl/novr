using System.Reflection;
using HarmonyLib;
using NoMapOverhaul.Drawing;
using NoMapOverhaul.MapTools;
using UnityEngine;
using UnityEngine.UI;

namespace NoMapOverhaul.Wind;

/// <summary>
/// A small compass in the full map's bottom-right corner, left of the game's grid square labels: a ring with a tick at
/// each cardinal point, the north one longer, an arrow pointing where the wind blows, and the wind's "from" bearing and
/// speed below it (<see cref="WindReadout"/>). A dot stands in for the arrow when the wind is calm. It reads the game's
/// mean wind, <c>LevelInfo.GetWind()</c>: the mission's heading and speed, synced to every player, which drifts when the
/// mission sets a random heading and can be changed by mission events. The gusts the game adds at each position are
/// left out, as they would only make the arrow twitch. The full map is always north up, so the arrow needs no turning
/// with the map. The compass sits on the map's background, as the game's grid labels do, in their font, size and colour.
/// </summary>
internal sealed class WindIndicator
{
    private const float RefreshSeconds = 0.25f;

    /// <summary>
    /// The compass centre, in the map background's units from the map's centre: the map is 900 units square and clips
    /// at its edge. The game's grid square lines end at x = 428 and fill the corner from 15 to 67.5 units above the
    /// bottom edge, so the ring and its label stand right-aligned to them, just above.
    /// </summary>
    private static readonly Vector2 Center = new(428f - Radius, -320f);

    private const float Radius = 16f;
    private const float Tick = 4f;
    private const float NorthTick = 6f;
    private const float LabelBelow = 28f;
    private const float HalfWidth = 0.75f;
    private const float RimWidth = 0.75f;
    private const float Feather = 0.75f;

    private static readonly Color32 Rim = new(0x03, 0x14, 0x0A, 150);
    private static readonly FieldInfo? GridLabelField = AccessTools.DeclaredField(typeof(GridLabels), "gridAircraft");

    private readonly ModSettings _settings;
    private DynamicMap? _map;
    private RectTransform? _root;
    private StrokeGraphic? _rose;
    private Text? _label;
    private Text? _gridLabel;
    private float _nextRefreshTime;
    private int _drawnBearing = int.MinValue;
    private Color32 _drawnColor;

    public WindIndicator(ModSettings settings) => _settings = settings;

    public void Update()
    {
        var map = SceneSingleton<DynamicMap>.i;
        var level = NetworkSceneSingleton<LevelInfo>.i;
        if (map == null || level == null || !DynamicMap.mapMaximized || GridLabelField is null)
        {
            SetShown(false);
            return;
        }

        if (!EnsureBuilt(map))
        {
            return;
        }

        SetShown(true);
        if (Time.unscaledTime < _nextRefreshTime)
        {
            return;
        }

        _nextRefreshTime = Time.unscaledTime + RefreshSeconds;
        var wind = level.GetWind();
        var readout = WindReadout.From(wind.x, wind.z);
        var unit = NavFormat.Resolve(_settings.MapToolUnits.Value, PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric);
        var text = readout.Text(unit);
        if (_label!.text != text)
        {
            _label.text = text;
        }

        Color32 color = _gridLabel!.color;
        if (_label.color != _gridLabel.color)
        {
            _label.color = _gridLabel.color;
        }

        var bearing = readout.Calm ? -1 : NavFormat.RoundBearing(readout.DownwindDegrees);
        if (bearing != _drawnBearing || !color.Equals(_drawnColor))
        {
            _drawnBearing = bearing;
            _drawnColor = color;
            DrawRose(_rose!, bearing, color);
        }
    }

    /// <summary>Takes the compass down; the next update builds a new one.</summary>
    public void Reset()
    {
        if (_root != null)
        {
            Object.Destroy(_root.gameObject);
        }

        _map = null;
        _root = null;
        _rose = null;
        _label = null;
        _gridLabel = null;
        _drawnBearing = int.MinValue;
    }

    private void SetShown(bool shown)
    {
        if (_root != null && _root.gameObject.activeSelf != shown)
        {
            _root.gameObject.SetActive(shown);
        }
    }

    /// <summary>A new mission brings a new map and destroys the old one with the compass on it.</summary>
    private bool EnsureBuilt(DynamicMap map)
    {
        if (map == _map && _root != null)
        {
            return true;
        }

        Reset();
        if (map.gridLabels == null || GridLabelField!.GetValue(map.gridLabels) is not Text gridLabel)
        {
            return false;
        }

        _map = map;
        _gridLabel = gridLabel;
        _root = NewRect("BaanishWindIndicator", map.mapBackground.transform);
        _root.localPosition = Center;
        _root.SetAsLastSibling();

        _rose = NewRect("Rose", _root).gameObject.AddComponent<StrokeGraphic>();
        _rose.raycastTarget = false;

        var labelRect = NewRect("Speed", _root);
        labelRect.pivot = new Vector2(1f, 0.5f);
        labelRect.localPosition = new Vector3(Radius, -LabelBelow, 0f);
        labelRect.localScale = gridLabel.transform.localScale;
        labelRect.sizeDelta = new Vector2(240f, 30f);
        _label = labelRect.gameObject.AddComponent<Text>();
        _label.font = gridLabel.font;
        _label.material = gridLabel.material;
        _label.fontSize = gridLabel.fontSize;
        _label.fontStyle = gridLabel.fontStyle;
        _label.color = gridLabel.color;
        _label.supportRichText = false;
        _label.raycastTarget = false;
        _label.alignment = TextAnchor.MiddleRight;
        _label.horizontalOverflow = HorizontalWrapMode.Overflow;
        _label.verticalOverflow = VerticalWrapMode.Overflow;
        _nextRefreshTime = 0f;
        return true;
    }

    /// <summary>The ring, the cardinal ticks, and the downwind arrow, or a dot for a calm, around the root's origin.</summary>
    private static void DrawRose(StrokeGraphic rose, int downwind, Color32 color)
    {
        rose.Clear();
        const int segments = 48;
        for (var i = 0; i < segments; i++)
        {
            var angle = i * Mathf.PI * 2f / segments;
            rose.AddPoint(new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * Radius);
        }

        rose.EndStroke(true, HalfWidth, color, RimWidth, Rim, Feather);
        for (var i = 0; i < 4; i++)
        {
            var direction = Direction(i * 90f);
            rose.AddPoint(direction * Radius);
            rose.AddPoint(direction * (Radius - (i == 0 ? NorthTick : Tick)));
            rose.EndStroke(false, HalfWidth, color, RimWidth, Rim, Feather);
        }

        if (downwind < 0)
        {
            rose.AddPoint(Vector2.zero);
            rose.EndStroke(false, HalfWidth * 2.5f, color, RimWidth, Rim, Feather);
        }
        else
        {
            var along = Direction(downwind);
            var across = new Vector2(along.y, -along.x);
            var tip = along * (Radius - 5f);
            rose.AddPoint(-along * (Radius - 5f));
            rose.AddPoint(tip);
            rose.EndStroke(false, HalfWidth, color, RimWidth, Rim, Feather);
            rose.AddPoint(tip - along * 5f + across * 3.5f);
            rose.AddPoint(tip);
            rose.AddPoint(tip - along * 5f - across * 3.5f);
            rose.EndStroke(false, HalfWidth, color, RimWidth, Rim, Feather);
        }

        rose.Apply();
    }

    /// <summary>A unit vector for a bearing, clockwise from up.</summary>
    private static Vector2 Direction(float degrees) =>
        new(Mathf.Sin(degrees * Mathf.Deg2Rad), Mathf.Cos(degrees * Mathf.Deg2Rad));

    private static RectTransform NewRect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }
}
