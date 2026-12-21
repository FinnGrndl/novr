using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace NOVR.VrUi.SpecialBehavior;

public class PitchCompassBehavior : MonoBehaviour
{
    private const int FullPitchStepCount = 36;
    private const int SliceCount = FullPitchStepCount + 1;
    private const float PitchRangeDegrees = 180f;
    private const float PitchStepDegrees = PitchRangeDegrees / FullPitchStepCount;
    private const string SliceRootName = "NOVR_PitchCompassSlices";

    private static readonly FieldInfo PitchCompassField = AccessTools.Field(typeof(FlightHud), "pitchCompass");
    private static readonly FieldInfo CockpitTransformField = AccessTools.Field(typeof(FlightHud), "cockpitTransform");

    private RawImage _sourcePitchCompass;
    private RectTransform _sliceRoot;
    private Material _depthTestedMaterial;
    private float _fullTextureDisplayHeight;
    private bool _hasBuiltSlices;
    private float _lineThickness = 1f;
    private float _ladderWidth = 1f;

    
    private FlightHud _flightHud;
    private Transform _cockpitTransform;

    private void Start()
    {
        BuildSlices();
    }

    private void OnEnable()
    {
        BuildSlices();
    }

    private void Update()
    {
        if (!_hasBuiltSlices) return;
        RefreshCockpitTransform();
        if (_sliceRoot == null || _cockpitTransform == null) return;
        
        _sliceRoot.transform.position = Vector3.zero;
        
        
        var inverseCockpitRotation = Quaternion.Inverse(_cockpitTransform.rotation);
        var targetUp = inverseCockpitRotation * Vector3.up;
        var planeReference = Vector3.forward;
        
        var targetRight = Vector3.Cross(targetUp, planeReference).normalized;
        var targetForward = Vector3.Cross(targetUp, targetRight).normalized;
        
        _sliceRoot.transform.rotation = Quaternion.LookRotation(targetForward, targetUp);
        
        _sourcePitchCompass.enabled = false;

        UpdateSliceVisibility();
    }

    /// <summary>
    /// Ported from the FinnGrndl fork: shows the pitch bands only in a window centred on dead
    /// ahead (the aircraft nose, not the view direction), at least Pitch Ladder Range degrees
    /// each way. Tilting the head up or down widens the window in that direction; looking
    /// sideways never shifts it. Without this every band up to the zenith was drawn, so the
    /// ladder ran straight up through the sky.
    /// </summary>
    private void UpdateSliceVisibility()
    {
        if (_cockpitTransform == null)
        {
            return;
        }

        // Clipped to the main HUD: only bands whose centre lies within Pitch Ladder Range of
        // the nose are drawn, whatever the head does. (The fork's head-tilt expansion is gone:
        // measured against the world vertical, a rolled aircraft plus a sideways look opened
        // the window and swept bands across the view.)
        // HUD space is cockpit-aligned with the eye at the origin; the main HUD sits straight
        // ahead at (0, 0, 1000), so that is where the nose is for the slices too.
        var nose = Vector3.forward;
        var range = Mathf.Clamp(PitchLadderConfig.Range.Value, 5f, 90f);
        var cos = Mathf.Cos(range * Mathf.Deg2Rad);
        var k = 1f / (cos * cos);

        // Each band is a straight line on its own plane. A rolled aircraft turns the bands on
        // their side, so hiding whole bands by their centre still let them reach far out of the
        // HUD. Every band is therefore cut to the part that lies inside a circle of Pitch Ladder
        // Range around the main HUD: the visible width and the texture window are trimmed to it.
        foreach (var clip in _clips)
        {
            var t = clip.Rect;
            if (t == null)
            {
                continue;
            }

            if (clip.Image == null)
            {
                SetActive(t, Vector3.Angle(t.forward, nose) <= range);
                continue;
            }

            var c = _sliceRoot.TransformPoint(clip.BaseLocal);
            var unit = t.TransformVector(Vector3.right);
            var unitLength = unit.magnitude;
            var az = Vector3.Dot(c, nose);
            if (unitLength < 1e-6f || az <= 0f)
            {
                SetActive(t, false);
                continue;
            }

            var r = unit / unitLength;
            var halfWidth = clip.BaseWidth * 0.5f * unitLength;

            // Points c + r*s inside the cone: |P|^2 <= k (P.N)^2, a quadratic in s.
            var bz = Vector3.Dot(r, nose);
            var a = 1f - k * bz * bz;
            var b = 2f * (Vector3.Dot(c, r) - k * az * bz);
            var cc = c.sqrMagnitude - k * az * az;
            var disc = b * b - 4f * a * cc;
            if (a <= 1e-6f || disc <= 0f)
            {
                SetActive(t, false);
                continue;
            }

            var root = Mathf.Sqrt(disc);
            var s1 = Mathf.Max((-b - root) / (2f * a), -halfWidth);
            var s2 = Mathf.Min((-b + root) / (2f * a), halfWidth);
            if (s2 - s1 < halfWidth * 0.01f)
            {
                SetActive(t, false);
                continue;
            }

            SetActive(t, true);
            t.sizeDelta = new Vector2((s2 - s1) / unitLength, t.sizeDelta.y);
            t.position = c + r * ((s1 + s2) * 0.5f);
            var span = 2f * halfWidth;
            clip.Image.uvRect = new Rect(
                clip.BaseUv.x + clip.BaseUv.width * ((s1 + halfWidth) / span),
                clip.BaseUv.y,
                clip.BaseUv.width * ((s2 - s1) / span),
                clip.BaseUv.height);
        }
    }

    private static void SetActive(Component component, bool active)
    {
        if (component.gameObject.activeSelf != active)
        {
            component.gameObject.SetActive(active);
        }
    }

    private sealed class SliceClip
    {
        public RectTransform Rect = null!;
        public RawImage? Image;
        public Vector3 BaseLocal;
        public float BaseWidth;
        public Rect BaseUv;
    }

    private readonly List<SliceClip> _clips = new();

    private void AddClip(GameObject slice)
    {
        var rect = (RectTransform)slice.transform;
        var image = slice.GetComponent<RawImage>();
        _clips.Add(new SliceClip
        {
            Rect = rect,
            Image = image,
            BaseLocal = rect.localPosition,
            BaseWidth = rect.sizeDelta.x,
            BaseUv = image != null ? image.uvRect : default,
        });
    }

    private static float VerticalPitch(Vector3 direction)
    {
        return Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg;
    }


    
    private void BuildSlices()
    {
        if (_hasBuiltSlices)
        {
            return;
        }
        _flightHud = GetComponent<FlightHud>();
        if (_flightHud == null)
        {
            Debug.LogWarning($"{nameof(PitchCompassBehavior)}: Could not find FlightHud on {name}");
            return;
        }

        if (!RefreshCockpitTransform())
        {
            Debug.LogWarning($"{nameof(PitchCompassBehavior)}: Could not find cockpitTransform");
            return;
        }

        _sourcePitchCompass = PitchCompassField.GetValue(_flightHud) as RawImage;
        if (_sourcePitchCompass == null)
        {
            Debug.LogWarning($"{nameof(PitchCompassBehavior)}: Could not find pitchCompass RawImage");
            return;
        }

        var sourceTexture = _sourcePitchCompass.texture;
        if (sourceTexture == null)
        {
            Debug.LogWarning($"{nameof(PitchCompassBehavior)}: pitchCompass has no texture");
            return;
        }

        _lineThickness = Mathf.Clamp(PitchLadderConfig.LineThickness.Value, 0.5f, 3f);
        _ladderWidth = Mathf.Clamp(PitchLadderConfig.Width.Value, 0.15f, 1f);

        var sourceRectTransform = _sourcePitchCompass.rectTransform;
        _fullTextureDisplayHeight = sourceRectTransform.rect.height / _sourcePitchCompass.uvRect.height;
        _sliceRoot = CreateSliceRoot(sourceRectTransform);

        for (var sliceIndex = 0; sliceIndex < FullPitchStepCount; sliceIndex++)
        {
            var slice = CreateSliceImage(sourceTexture, sliceIndex);
            
            var pitchDegrees = 90f - sliceIndex * PitchStepDegrees;
            var oppositePitchDegrees = pitchDegrees + 180;
            var opposite = Instantiate(slice);
            
            slice.transform.Rotate(Vector3.right, pitchDegrees);
            slice.transform.Rotate(Vector3.forward, 180, Space.Self);
            slice.transform.position = slice.transform.forward * 1000f;
            
            opposite.transform.Rotate(Vector3.right, oppositePitchDegrees);
            opposite.transform.Rotate(Vector3.forward, 180, Space.Self);
            opposite.transform.position = opposite.transform.forward * 1000f;
            
            slice.transform.SetParent(_sliceRoot, true);
            opposite.transform.SetParent(_sliceRoot, true);

            // Thicker lines by scaling the band content vertically; the pitch spacing comes
            // from the slice rotation, so the ladder angles stay exact.
            slice.transform.localScale = new Vector3(0.8f, 0.8f * _lineThickness, 0.8f);
            opposite.transform.localScale = new Vector3(0.8f, 0.8f * _lineThickness, 0.8f);

            AddClip(slice);
            AddClip(opposite);
        }
        
        // The slices live on their own layer so only the depth-testing ClippedHudCamera
        // renders them: cockpit geometry occludes them, leaving the ladder visible only
        // through the windscreen.
        LayerHelper.SetLayerRecursive(_sliceRoot, LayerHelper.GetVrUiClippedHudLayer());

        _hasBuiltSlices = true;
        Debug.Log($"{nameof(PitchCompassBehavior)}: Split pitch compass into {SliceCount} slices");
    }

    private bool RefreshCockpitTransform()
    {
        if (_flightHud == null)
        {
            return false;
        }

        var cockpitTransform = CockpitTransformField.GetValue(_flightHud) as Transform;
        if (cockpitTransform == null)
        {
            return false;
        }

        _cockpitTransform = cockpitTransform;
        return true;
    }

    private RectTransform CreateSliceRoot(RectTransform sourceRectTransform)
    {
        var existing = _flightHud.transform.parent.Find(SliceRootName);
        if (existing != null)
        {
            Destroy(existing.gameObject);
        }

        // The nested Canvas makes the slices a separate render batch culled by the slice
        // root's own layer, instead of the parent FlightHud canvas layer.
        var root = new GameObject(SliceRootName, typeof(RectTransform), typeof(Canvas)).GetComponent<RectTransform>();

        root.SetParent(_flightHud.transform, false);
        root.anchorMin = sourceRectTransform.anchorMin;
        root.anchorMax = sourceRectTransform.anchorMax;
        root.pivot = sourceRectTransform.pivot;
        root.anchoredPosition = sourceRectTransform.anchoredPosition;
        root.sizeDelta = new Vector2(sourceRectTransform.rect.width, _fullTextureDisplayHeight);
        root.localScale = sourceRectTransform.localScale;
        root.localRotation = sourceRectTransform.localRotation;
        root.SetSiblingIndex(sourceRectTransform.GetSiblingIndex() + 1);
        root.position = Vector3.zero;
        return root;
    }

    private GameObject CreateSliceImage(Texture sourceTexture, int sliceIndex)
    {
        if (sliceIndex == 0)
        {
            return CreateWrappedEndCapSliceImage(sourceTexture);
        }

        var normalizedPitchCenter = sliceIndex / (float)FullPitchStepCount;
        var normalizedSliceHeight = 1f / FullPitchStepCount;
        var normalizedSliceCenter = Mathf.Lerp(1f, 0f, normalizedPitchCenter);
        var normalizedSliceBottom = Mathf.Clamp01(normalizedSliceCenter - normalizedSliceHeight * 0.5f);
        var pitchDegrees = 90f - sliceIndex * PitchStepDegrees;

        var sliceObject = new GameObject($"PitchCompassSlice_{pitchDegrees:+00;-00;000}", typeof(RectTransform), typeof(RawImage));
        var sliceTransform = sliceObject.GetComponent<RectTransform>();
        sliceTransform.SetParent(_sliceRoot, false);
        sliceTransform.anchorMin = new Vector2(0.5f, 0f);
        sliceTransform.anchorMax = new Vector2(0.5f, 0f);
        sliceTransform.pivot = new Vector2(0.5f, 0.5f);
        sliceTransform.anchoredPosition = new Vector2(0f, normalizedSliceBottom * _fullTextureDisplayHeight);

        // Keep the middle _ladderWidth fraction of the texture at 1:1 scale.
        var uvLeft = (1f - _ladderWidth) * 0.5f;
        sliceTransform.sizeDelta = new Vector2(_sourcePitchCompass.rectTransform.rect.width * _ladderWidth, normalizedSliceHeight * _fullTextureDisplayHeight);

        var sliceImage = sliceObject.GetComponent<RawImage>();
        sliceImage.texture = sourceTexture;
        sliceImage.color = _sourcePitchCompass.color;
        sliceImage.material = GetDepthTestedMaterial();
        sliceImage.raycastTarget = false;
        sliceImage.uvRect = new Rect(uvLeft, normalizedSliceBottom, _ladderWidth, normalizedSliceHeight);
        return sliceObject;
 
    } 

    private GameObject CreateWrappedEndCapSliceImage(Texture sourceTexture)
    {
        const int sliceIndex = 0;
        var normalizedSliceHeight = 1f / FullPitchStepCount;
        var normalizedHalfHeight = normalizedSliceHeight * 0.5f;
        var pitchDegrees = 90f - sliceIndex * PitchStepDegrees;

        var sliceObject = new GameObject($"PitchCompassSlice_{pitchDegrees:+00;-00;000}_Wrapped", typeof(RectTransform));
        var sliceTransform = sliceObject.GetComponent<RectTransform>();
        sliceTransform.SetParent(_sliceRoot, false);
        sliceTransform.anchorMin = new Vector2(0.5f, 0f);
        sliceTransform.anchorMax = new Vector2(0.5f, 0f);
        sliceTransform.pivot = new Vector2(0.5f, 0.5f);
        sliceTransform.anchoredPosition = Vector2.zero;
        sliceTransform.sizeDelta = new Vector2(_sourcePitchCompass.rectTransform.rect.width, normalizedSliceHeight * _fullTextureDisplayHeight);

        CreateWrappedEndCapHalf(sourceTexture, sliceTransform, "Top", 0f, 1f - normalizedHalfHeight, normalizedHalfHeight);
        CreateWrappedEndCapHalf(sourceTexture, sliceTransform, "Bottom", normalizedHalfHeight, 0f, normalizedHalfHeight);

        return sliceObject;
    }

    private void CreateWrappedEndCapHalf(
        Texture sourceTexture,
        RectTransform parent,
        string nameSuffix,
        float normalizedLocalBottom,
        float normalizedUvBottom,
        float normalizedHalfHeight)
    {
        var halfObject = new GameObject($"PitchCompassSlice_Wrapped_{nameSuffix}", typeof(RectTransform), typeof(RawImage));
        var halfTransform = halfObject.GetComponent<RectTransform>();
        halfTransform.SetParent(parent, false);
        var uvLeft = (1f - _ladderWidth) * 0.5f;
        halfTransform.anchorMin = new Vector2(uvLeft, 0f);
        halfTransform.anchorMax = new Vector2(1f - uvLeft, 0f);
        halfTransform.pivot = new Vector2(0.5f, 0f);
        halfTransform.anchoredPosition = new Vector2(0f, normalizedLocalBottom * _fullTextureDisplayHeight);
        halfTransform.sizeDelta = new Vector2(0f, normalizedHalfHeight * _fullTextureDisplayHeight);

        var halfImage = halfObject.GetComponent<RawImage>();
        halfImage.texture = sourceTexture;
        halfImage.color = _sourcePitchCompass.color;
        halfImage.material = GetDepthTestedMaterial();
        halfImage.raycastTarget = false;
        halfImage.uvRect = new Rect(uvLeft, normalizedUvBottom, _ladderWidth, normalizedHalfHeight);
    }

    // Sprites/Default declares no ZTest state, so it depth-tests with the LEqual default,
    // unlike the game's HUD shader which renders with ZTest Always.
    private Material GetDepthTestedMaterial()
    {
        if (_depthTestedMaterial != null)
        {
            return _depthTestedMaterial;
        }

        var shader = Shader.Find("Sprites/Default");
        if (shader == null)
        {
            Debug.LogWarning($"{nameof(PitchCompassBehavior)}: Sprites/Default not found, cockpit geometry will not occlude the pitch compass");
            return _sourcePitchCompass.material;
        }

        _depthTestedMaterial = new Material(shader) { name = "NOVR_PitchCompass_DepthTested" };
        return _depthTestedMaterial;
    }

    private void OnDestroy()
    {
        if (_depthTestedMaterial != null)
        {
            Destroy(_depthTestedMaterial);
        }
    }
}
