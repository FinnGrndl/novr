using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NoMapOverhaul.Diagnostics;
using NoMapOverhaul.Hud;
using NoMapOverhaul.MapTools;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using UnityEngine.UI;
using Flat = System.Numerics.Vector2;
using Usage = Airbase.Runway.RunwayUsage;

namespace NoMapOverhaul.Runways;

internal static class PatternSlopePatch
{
    private static readonly Harmony Harmony = new(Plugin.PluginGuid + ".pattern-slope");
    private static readonly Flat[] Corners = new Flat[ApproachPattern.CornerCount];
    private static ModSettings _settings = null!;
    private static ApproachRunways _runways = null!;
    private static RunwayHudCallout _callout = null!;
    private static readonly PatternSlopeOverlay Overlay = new();
    private static PatternSlope? _slope;
    private static (Airbase.Runway Runway, bool Reverse, bool Left, int Slot, float Offset, float Upwind, bool Vtol, bool Metric) _builtFor;
    private static Aircraft? _aircraft;
    private static Usage _selected;
    private static Transform _start = null!;
    private static Transform _finish = null!;
    private static bool _gearDown;
    private static bool _stockDrawn;
    private static PatternSlope.GearUpRange _range;
    private static GlobalPosition _end;
    private static Vector3 _aim;
    private static bool _patched;

    public static void Apply(ModSettings settings, ApproachRunways runways, RunwayHudCallout callout)
    {
        _settings = settings;
        _runways = runways;
        _callout = callout;
        CopyDraw(typeof(PhysicalAirbaseOverlay), nameof(DrawPhysical));
        CopyDraw(typeof(AirbaseOverlay), nameof(DrawCanvas));
        settings.Enabled.SettingChanged += OnSetting;
        settings.HudPatternSlope.SettingChanged += OnSetting;
        settings.HudPatternGearUpRangeNm.SettingChanged += OnRange;
        _range = new(settings.HudPatternGearUpRangeNm.Value);
        runways.TargetChanged += OnTarget;
        OnTarget();
    }

    public static void Remove()
    {
        _settings.Enabled.SettingChanged -= OnSetting;
        _settings.HudPatternSlope.SettingChanged -= OnSetting;
        _settings.HudPatternGearUpRangeNm.SettingChanged -= OnRange;
        _runways.TargetChanged -= OnTarget;
        ClearTarget();
        Overlay.Reset();
        _builtFor = default;
        Harmony.UnpatchSelf();
        _patched = false;
    }

    private static void OnSetting(object? sender, EventArgs args) => OnTarget();

    private static void OnRange(object? sender, EventArgs args) => _range = new(_settings.HudPatternGearUpRangeNm.Value);

    private static void OnGear(Aircraft.OnSetGear gear) => _gearDown = _aircraft!.gearDeployed;

    private static void StockSlope(bool __result) => _stockDrawn = __result;

    private static void ClearTarget()
    {
        if (_aircraft != null) _aircraft.onSetGear -= OnGear;
        _aircraft = null;
        _selected = default;
        _start = _finish = null!;
        _slope = null;
        _stockDrawn = false;
    }

    private static void OnTarget()
    {
        ClearTarget();
        if (_settings.Enabled.Value && _settings.HudPatternSlope.Value &&
            _runways.SelectedRunway is { } usage && GameManager.GetLocalAircraft(out var aircraft) && aircraft != null)
        {
            _selected = usage;
            _start = usage.GetStart();
            _finish = usage.GetEnd();
            _aircraft = aircraft;
            _gearDown = aircraft.gearDeployed;
            aircraft.onSetGear += OnGear;
        }
        var enabled = _aircraft != null;
        if (_patched == enabled) return;
        if (enabled)
        {
            var stock = new HarmonyMethod(typeof(PatternSlopePatch), nameof(StockSlope));
            Harmony.Patch(AccessTools.Method(typeof(PhysicalAirbaseOverlay), "DrawGlideslope"), postfix: stock);
            Harmony.Patch(AccessTools.Method(typeof(AirbaseOverlay), "DrawGlideslope"), postfix: stock);
            Harmony.Patch(AccessTools.Method(typeof(PhysicalAirbaseOverlay), "LateUpdate"),
                postfix: new HarmonyMethod(typeof(PatternSlopePatch), nameof(Physical)));
            Harmony.Patch(AccessTools.Method(typeof(AirbaseOverlay), "LateUpdate"),
                postfix: new HarmonyMethod(typeof(PatternSlopePatch), nameof(Canvas)));
            Harmony.Patch(AccessTools.Method(typeof(PhysicalAirbaseOverlay), "UpdateNearestAirbase"),
                postfix: new HarmonyMethod(typeof(PatternSlopePatch), nameof(DropFlownLegs)));
        }
        else
        {
            Overlay.Hide();
            Harmony.UnpatchSelf();
        }
        _patched = enabled;
    }

    /// <summary>Runs with the game's own search for the nearest airbase, every 2 s, and once when the pattern is built.</summary>
    private static void DropFlownLegs()
    {
        if (_slope == null || _aircraft == null || _start == null || _finish == null) return;
        var origin = _start.position;
        var inverse = Quaternion.Inverse(Heading(origin, _finish.position));
        _slope.DropFlownLegs(Ground(inverse * (_aircraft.transform.position - origin)), Ground(inverse * _aircraft.transform.forward));
    }

    private static void Physical(PhysicalAirbaseOverlay __instance, MeshRenderer ___glideslopeLineRenderer, float ___glideslopeLineThickness)
    {
        if (!PhysicalHud.Active) return;
        var start = ModTimings.Start();
        if (DrawPattern(___glideslopeLineRenderer, ___glideslopeLineThickness, out var usage))
        {
            DrawPhysical(__instance, SceneSingleton<CameraStateManager>.i.mainCamera, _aircraft!, usage);
            ___glideslopeLineRenderer.enabled = false;
        }
        ModTimings.Stop(ModSection.RunwayOverlays, start);
    }

    private static void Canvas(AirbaseOverlay __instance, Image ___glideslopeAimPoint)
    {
        if (PhysicalHud.Active) return;
        var start = ModTimings.Start();
        if (DrawPattern(null, 0f, out var usage))
        {
            ___glideslopeAimPoint.enabled = DrawCanvas(__instance, _aircraft!, usage);
        }
        ModTimings.Stop(ModSection.RunwayOverlays, start);
    }

    private static bool DrawPattern(MeshRenderer? stockLine, float thickness, out Usage usage)
    {
        usage = _selected;
        var stockDrawn = _stockDrawn;
        _stockDrawn = false;
        var aircraft = _aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.radarAlt < 1f || CameraStateManager.cameraMode != CameraMode.cockpit ||
            SceneSingleton<CameraStateManager>.i is not { } view || view.followingUnit != aircraft || view.mainCamera == null ||
            !_runways.ToolsShown || _runways.Atc || _start == null || _finish == null || _runways.Orbit)
        {
            Overlay.Hide();
            return false;
        }

        var position = aircraft.transform.position;
        var origin = _start.position;
        var end = _finish.position;
        if (!_gearDown && !_range.Contains(Ground(position), Ground(origin), Ground(end)))
        {
            Overlay.Hide();
            return false;
        }

        var offset = _settings.ApproachPatternOffsetNm.Value * NavFormat.MetersPerNauticalMile;
        var upwind = _settings.ApproachPatternUpwindNm.Value * NavFormat.MetersPerNauticalMile;
        var metric = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;
        var key = (usage.Runway, usage.Reverse, _runways.PatternLeft, _runways.Slot, offset, upwind, _runways.Vtol, metric);
        if (_slope == null || _builtFor != key)
        {
            var size = ApproachPattern.Size(_runways.TargetedOnShip, _runways.Vtol, offset);
            ApproachPattern.Corners(Flat.Zero, Flat.UnitY * usage.Runway.Length, _runways.PatternLeft,
                size.Offset, upwind, size.Beside, ApproachPattern.Stagger(_runways.Slot, size.SlotStep), Corners);
            var touchdown = Vector3.Distance(origin, usage.GetTouchdownPoint().ToLocalPosition());
            _slope = new PatternSlope(Corners, Flat.UnitY * touchdown, size.Offset, metric, size.TurnRadius);
            _builtFor = key;
            DropFlownLegs();
        }

        var rotation = Heading(origin, end);
        Overlay.Draw(_slope, origin, rotation, view.mainCamera, _callout.HudStyle, stockDrawn, stockLine, thickness);
        if (!_gearDown || stockDrawn) return false;
        var inverse = Quaternion.Inverse(rotation);
        var guide = _slope.Guide(Ground(inverse * (position - origin)), Ground(inverse * aircraft.transform.forward));
        if (guide is not { } line) return false;
        _end = (origin + rotation * new Vector3(line.End.X, line.EndHeight, line.End.Y)).ToGlobalPosition();
        _aim = origin + rotation * new Vector3(line.Aim.X, line.AimHeight, line.Aim.Y);
        return true;
    }

    private static Quaternion Heading(Vector3 origin, Vector3 end) =>
        Quaternion.LookRotation(new Vector3(end.x - origin.x, 0f, end.z - origin.z));

    private static Flat Ground(Vector3 point) => new(point.x, point.z);

    private static void CopyDraw(Type overlay, string draw) =>
        HarmonyLib.Harmony.ReversePatch(AccessTools.Method(overlay, "DrawGlideslope"),
            new HarmonyMethod(typeof(PatternSlopePatch), draw), AccessTools.Method(typeof(PatternSlopePatch), nameof(Points)), null);

    private static IEnumerable<CodeInstruction> Points(IEnumerable<CodeInstruction> instructions)
    {
        var end = AccessTools.Method(typeof(Usage), nameof(Usage.GetTouchdownPoint));
        var aim = AccessTools.Method(typeof(Usage), nameof(Usage.GetGlideslopeAimpoint));
        var nextTurn = AccessTools.Method(typeof(PatternSlopePatch), nameof(NextTurn));
        var aimPoint = AccessTools.Method(typeof(PatternSlopePatch), nameof(AimPoint));
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(end)) instruction.operand = nextTurn;
            else if (instruction.Calls(aim)) instruction.operand = aimPoint;
            yield return instruction;
        }
    }

    private static GlobalPosition NextTurn(ref Usage usage) => _end;

    private static Vector3 AimPoint(ref Usage usage, Aircraft aircraft, float distance, float time) => _aim;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool DrawPhysical(PhysicalAirbaseOverlay overlay, Camera cam, Aircraft aircraft, Usage usage) =>
        throw new NotImplementedException();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool DrawCanvas(AirbaseOverlay overlay, Aircraft aircraft, Usage usage) =>
        throw new NotImplementedException();
}
