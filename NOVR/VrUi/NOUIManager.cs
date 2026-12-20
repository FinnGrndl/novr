using System;
using NOVR.VrCamera;
using NOVR.VrUi.Capture;
using NOVR.VrUi.Native;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace NOVR.VrUi;

public class NOUIManager : NOVRBehaviour
{
    private const float SmoothingFactor = 10f;
    private Camera? _cockpitHudCamera;
    private GameObject? _smoothedForwardReference;
    private bool _lastXrEnabled;

    public static NOUIManager I { get; private set; }

    public Camera CockpitHudCamera => _cockpitHudCamera ??= CreateUiCamera("VrCockpitHudCamera", 100);
    public GameObject CockpitHudReference => _smoothedForwardReference ??= CreateSmoothedForwardReference();

    private GameObject CreateSmoothedForwardReference()
    {
        var go = new GameObject("SmoothedForwardReference");
        go.transform.SetParent(transform);
        
        var cam = CockpitHudCamera;
        go.transform.position = cam.transform.position;
        go.transform.localRotation = cam.transform.localRotation;
        return go;
    }

    private new void Awake()
    {
        base.Awake();
        APIBus.OnMainCameraChanged += OnMainCameraChanged;
    }

    private void OnDestroy()
    {
        APIBus.OnMainCameraChanged -= OnMainCameraChanged;
    }

    private void Start()
    {
        I = this;
        Create<UIBehaviorPatcher>(transform);
        UIBehaviorPatcher.DoPatching();
        Create<VrUiCursor>(transform);
        HudLayerRendering.Install();
        HarmonyPatches.OverlayUiCaptureRenderPatches.Install();
        Create<MenuCaptureBackend>(transform);
        Create<ImguiCaptureBegin>(transform);
        Create<ImguiCaptureEnd>(transform);
        Create<FlightHudCaptureBackend>(transform);
        Create<HmdVisorBackend>(transform);
        Create<ViewLayerBackend>(transform);
        Create<Components.GazeDesignatorDriver>(transform);
        Create<NativeVrUiRoot>(transform);
        ConfigureUiCameras();
    }

    protected override void OnSettingChanged()
    {
        base.OnSettingChanged();
        ConfigureUiCameras();
    }

    private void Update()
    {
        if (XRSettings.enabled != _lastXrEnabled)
        {
            _lastXrEnabled = XRSettings.enabled;
            ConfigureUiCamera(CockpitHudCamera);
        }

        SyncStackMembership(APIBus.MainCamera);
        UpdateSmoothedPosition();
    }
    
    private void UpdateSmoothedPosition()
    {
        var smoothedForwardReference = CockpitHudReference;
        var cam = CockpitHudCamera;
        smoothedForwardReference.transform.position = cam.transform.position;
        smoothedForwardReference.transform.localRotation = Quaternion.Lerp(smoothedForwardReference.transform.localRotation, cam.transform.localRotation, Mathf.Clamp(Time.deltaTime * SmoothingFactor, 0, 1));
    }

    

    private Camera CreateUiCamera(string cameraName, float depth)
    {
        var poseDriver = Create<NOVRPoseDriver>(transform);
        poseDriver.name = cameraName;

        var camera = poseDriver.gameObject.AddComponent<Camera>();
        var additionalCameraData = poseDriver.gameObject.AddComponent<UniversalAdditionalCameraData>();
        VrCameraManager.IgnoredCameras.Add(camera);
        

        camera.stereoTargetEye = StereoTargetEyeMask.Both;
        camera.targetTexture = null;
        camera.clearFlags = CameraClearFlags.Depth;
        camera.backgroundColor = Color.clear;
        camera.depth = depth;
        camera.allowHDR = false;
        camera.allowMSAA = false;
        camera.cullingMask = 1 << (int)LayerHelper.GetVrUiLayer();
        additionalCameraData.renderType = CameraRenderType.Overlay;

        return camera;
    }

    private void OnMainCameraChanged(Camera? previous, Camera? newCam)
    {
        if (newCam == null)
        {
            return;
        }

        SyncStackMembership(newCam);
    }

    // On Nuclear Option 0.35 / Unity 6 an overlay camera in the main camera's stack renders but
    // never reaches the XR eye buffers. While HudLayerRendering is active the VR UI camera is kept
    // out of the stack (so URP does not render it for nothing) and the pass draws its layer instead;
    // the camera stays enabled for its pose, planes, culling and pointer raycasts.
    private void SyncStackMembership(Camera? mainCamera)
    {
        if (mainCamera == null) return;

        var cameraStack = mainCamera.GetComponent<UniversalAdditionalCameraData>()?.cameraStack;
        if (cameraStack == null) return;

        var cockpitHudCamera = CockpitHudCamera;
        if (HudLayerRendering.Active)
        {
            cameraStack.Remove(cockpitHudCamera);
        }
        else if (!cameraStack.Contains(cockpitHudCamera))
        {
            cameraStack.Add(cockpitHudCamera);
        }
    }

    private void ConfigureUiCameras()
    {
        _lastXrEnabled = XRSettings.enabled;
        ConfigureUiCamera(CockpitHudCamera);
        SyncStackMembership(APIBus.MainCamera);
    }

    private static void ConfigureUiCamera(Camera camera)
    {
        
        camera.clearFlags = CameraClearFlags.Depth;
        camera.backgroundColor = Color.clear;
        camera.targetTexture = null;
        camera.nearClipPlane = 0.01f;
        camera.farClipPlane = 10000f;
        camera.rect = new Rect(0f, 0f, 1f, 1f);
        // Out of URP's camera stack (HudLayerRendering), nothing gives this camera the XR eye
        // frustum any more, and it falls back to a narrow 60 degree mono projection that the
        // GraphicRaycaster and WorldToViewportPoint then clip off-centre panels against. A wide
        // symmetric projection keeps them hittable; the HUD pass renders with the XR matrices and
        // ignores this. Only while XR is active, so the flat-screen fallback stays standard.
        if (XRSettings.enabled)
        {
            var aspect = camera.pixelHeight > 0 ? Mathf.Max(1.0f, (float)camera.pixelWidth / camera.pixelHeight) : 1.0f;
            camera.projectionMatrix = Matrix4x4.Perspective(120f, aspect, camera.nearClipPlane, camera.farClipPlane);
        }
        else
        {
            camera.ResetProjectionMatrix();
        }
    }
}
