using NoMapOverhaul.Drawing;
using NoMapOverhaul.Hud;
using NoMapOverhaul.MapTools.Circle;
using NuclearOption.PhysicalHUD;
using NuclearOption.UIStyleSystem;
using TMPro;
using NoMapOverhaul.Vr;
using UnityEngine;
using Point = System.Numerics.Vector3;

namespace NoMapOverhaul.Runways;

internal sealed class PatternSlopeOverlay
{
    private static readonly Color32 CanvasLine = new(139, 255, 192, 155);
    private static readonly Color32 Turn = new(178, 255, 208, 255);
    private static readonly Color32 Backing = new(8, 31, 27, 165);
    private readonly TextMeshProUGUI[] _labels = new TextMeshProUGUI[3];
    private RectTransform? _root;
    private FeatheredRectBatch _lines = null!;
    private PhysicalLineBatch? _legs;

    public void Hide()
    {
        if (_root != null && _root.gameObject.activeSelf) _root.gameObject.SetActive(false);
        _legs?.SetActive(false);
    }

    public void Reset()
    {
        if (_root != null) Object.Destroy(_root.gameObject);
        _root = null;
        _legs?.Destroy();
        _legs = null;
    }

    /// <param name="stockLine">The 3D HUD's glide slope line, whose look the legs take; null on the canvas HUD.</param>
    public void Draw(PatternSlope slope, Vector3 origin, Quaternion rotation, Camera camera, TextMeshProUGUI? style, bool stockDrawn,
        MeshRenderer? stockLine, float thickness)
    {
        if (style == null || !style.transform.parent.gameObject.activeInHierarchy)
        {
            Hide();
            return;
        }

        if (_root == null) Create(style);
        var root = _root!;
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        if (stockLine != null && _legs is not { Alive: true })
        {
            _legs?.Destroy();
            _legs = new PhysicalLineBatch("PatternLegs", stockLine);
        }
        var legs = stockLine != null ? _legs : null;
        var hud = SceneSingleton<PhysicalHUDRoot>.i;
        var collimation = hud != null ? hud.CollimationDistance : PhysicalHUDRoot.DefaultBaseCollimationDistance;
        var half = new System.Numerics.Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        var vr = HudScreen.FitRoot(root, camera, centered: true); // NOVR: the virtual screen on the VR HUD
        if (!vr) TransformWrites.SetPosition(root, new Vector3(half.X, half.Y, 0f));
        var scale = vr ? 1f : root.lossyScale.x;
        var focal = HudScreen.Focal(camera);
        var view = new ScreenCamera(default, System.Numerics.Quaternion.Identity, half, focal, camera.nearClipPlane);
        var inverse = Quaternion.Inverse(camera.transform.rotation);
        var start = inverse * (origin - camera.transform.position);
        var axes = inverse * rotation;
        var previous = default(Point);
        var label = 0;
        _lines.Clear();
        legs?.Clear();
        var first = stockDrawn ? slope.FinalTurnExit : 0;
        for (var i = first; i < slope.Remaining; i++)
        {
            var (point, text) = slope.Path[i];
            var local = start + axes * new Vector3(point.X, point.Y, point.Z);
            var current = new Point(local.x, local.y, local.z);
            if (i > first && RingProjection.TryClip(previous, current, view, out var enter, out var exit))
            {
                var from = Point.Lerp(previous, current, enter);
                var to = Point.Lerp(previous, current, exit);
                if (legs != null) legs.Add(Collimate(from), Collimate(to), thickness);
                else _lines.AddLine(Project(from), Project(to), 0.6f, CanvasLine, 0.6f);
            }

            if (i == 0 && current.Z >= view.Near)
            {
                var touchdown = Project(current);
                if (Mathf.Abs(touchdown.x) * scale < half.X && Mathf.Abs(touchdown.y) * scale < half.Y)
                {
                    _lines.AddLine(touchdown - Vector2.right * 10f, touchdown + Vector2.right * 10f, 1.3f, Turn, 0.7f);
                }
            }

            if (text != null)
            {
                var turn = _labels[label++];
                var at = current.Z >= view.Near ? Project(current) : default;
                if (current.Z >= view.Near && Mathf.Abs(at.x) * scale < half.X && Mathf.Abs(at.y) * scale < half.Y)
                {
                    Mark(turn, at, text, new Vector2(half.X, half.Y) / scale);
                }
                else if (turn.enabled) turn.enabled = false;
            }
            previous = current;
        }
        for (; label < _labels.Length; label++)
        {
            if (_labels[label].enabled) _labels[label].enabled = false;
        }
        _lines.Apply();
        legs?.Apply();
        legs?.SetActive(true);

        Vector2 Collimate(Point p) => new Vector2(p.X, p.Y) * (collimation / p.Z);

        Vector2 Project(Point p) => new Vector2(p.X, p.Y) * (focal / (p.Z * scale));
    }

    private void Mark(TextMeshProUGUI label, Vector2 at, string text, Vector2 half)
    {
        var up = Vector2.up * 8f;
        var right = Vector2.right * 8f;
        _lines.AddLine(at + up, at + right, 1f, Turn, 0.7f);
        _lines.AddLine(at + right, at - up, 1f, Turn, 0.7f);
        _lines.AddLine(at - up, at - right, 1f, Turn, 0.7f);
        _lines.AddLine(at - right, at + up, 1f, Turn, 0.7f);
        if (label.text != text) label.text = text;
        if (label.fontSize != (int)PlayerSettings.overlayTextSize) label.fontSize = (int)PlayerSettings.overlayTextSize;
        if (!label.enabled) label.enabled = true;
        var scale = label.transform.localScale.x;
        var size = new Vector2(label.preferredWidth * scale * 0.5f + 6f, label.fontSize * scale * 0.7f);
        var side = at.x + size.x * 2 + 22f < half.x ? 1f : -1f;
        var rise = at.y + size.y * 2 + 16f < half.y ? 1f : -1f;
        var center = at + new Vector2(side * (size.x + 22f), rise * (size.y + 16f));
        _lines.AddLine(at + new Vector2(side, rise) * 4f, center - Vector2.right * (side * size.x), 0.5f, Turn, 0.6f);
        _lines.Add(center, Vector2.right, size, Backing, 0f, Backing, 0.6f);
        TransformWrites.SetLocalPosition(label.transform, center);
    }

    private void Create(TextMeshProUGUI style)
    {
        _root = new GameObject("PatternGuide", typeof(RectTransform)).GetComponent<RectTransform>();
        _root.SetParent(style.transform.parent, false);
        var canvas = _root.gameObject.AddComponent<Canvas>();
        canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 |
            AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
        _lines = new GameObject("Legs", typeof(RectTransform)).AddComponent<FeatheredRectBatch>();
        _lines.transform.SetParent(_root, false);
        _lines.raycastTarget = false;
        for (var i = 0; i < _labels.Length; i++)
        {
            var label = _labels[i] = Object.Instantiate(style, _root);
            Object.Destroy(label.GetComponent<TextStyleApplier>());
            label.name = "PatternTurn";
            label.alignment = TextAlignmentOptions.Center;
            label.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            label.color = Turn;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
        }
    }
}
