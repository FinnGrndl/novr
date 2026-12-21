using UnityEngine;

namespace NOVR.VrUi.SpecialBehavior;

public class NOVRTargetDesignatorBehavior : UIRenderedCanvasBehavior
{
    private float _offset = 1000;

    private void Update()
    {
        // The live HUD camera, not the smoothed HUD reference: the diamond is the look-to-select
        // aim point and has to sit exactly where the eyes look, without the smoothing lag.
        var hudCamera = APIBus.CockpitHudCamera;
        if (hudCamera == null) return;

        transform.rotation = Quaternion.SlerpUnclamped(Quaternion.identity, hudCamera.transform.rotation, ModConfiguration.Instance.TargetDesignatorOvershoot.Value);
        transform.position = transform.forward * _offset;
    }
}