using System;
using System.Collections.Generic;
using HarmonyLib;
using NOVR.Patches.HUD;
using NOVR.VrCamera;
using NOVR.VrUi;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.XR;

namespace NOVR;

/// <summary>
/// Writes one "[NOVR.Diag]" line to the log every few minutes: frame times, managed and native
/// memory, and the counts of objects that could pile up over a long multiplayer session
/// (units, map icons, HUD markers, cameras, canvases, render textures, materials, NOVR caches).
/// Comparing the lines of one session shows what grows while performance gets worse.
/// </summary>
public sealed class SessionDiagnostics : MonoBehaviour
{
    private const float IntervalSeconds = 300f;
    private const float FirstReportSeconds = 60f;

    private static readonly AccessTools.FieldRef<CombatHUD, List<HUDUnitMarker>>? MarkersRef =
        TryFieldRef<CombatHUD, List<HUDUnitMarker>>("markers");

    private float _nextReport;
    private int _frames;
    private float _frameTimeSum;
    private float _worstFrame;
    private int _slowFrames;
    private int _lastGcCount;
    private float _sessionStart;
    private float _frameBudget = 1f / 60f;
    private static readonly List<XRDisplaySubsystem> Displays = new();

    private void Start()
    {
        _sessionStart = Time.realtimeSinceStartup;
        var refresh = GetHmdRefreshRate();
        if (refresh > 1f) _frameBudget = 1f / refresh;
        _nextReport = Time.realtimeSinceStartup + FirstReportSeconds;
        _lastGcCount = GC.CollectionCount(0);
    }

    private void Update()
    {
        var dt = Time.unscaledDeltaTime;
        _frames++;
        _frameTimeSum += dt;
        if (dt > _worstFrame) _worstFrame = dt;

        if (dt > _frameBudget * 1.5f) _slowFrames++;

        if (Time.realtimeSinceStartup < _nextReport) return;
        _nextReport = Time.realtimeSinceStartup + IntervalSeconds;

        var refresh = GetHmdRefreshRate();

        try
        {
            Report(refresh);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[NOVR.Diag] Report failed: {ex.Message}");
        }

        _frameBudget = refresh > 1f ? 1f / refresh : 1f / 60f;

        _frames = 0;
        _frameTimeSum = 0f;
        _worstFrame = 0f;
        _slowFrames = 0;
    }

    private void Report(float refresh)
    {
        const float mb = 1024f * 1024f;
        var avgFps = _frameTimeSum > 0f ? _frames / _frameTimeSum : 0f;
        var gcCount = GC.CollectionCount(0);
        var gcDelta = gcCount - _lastGcCount;
        _lastGcCount = gcCount;

        var units = 0;
        var deadUnitRefs = 0;
        var mapIcons = 0;
        var deadMapIcons = 0;
        var map = SceneSingleton<DynamicMap>.i;
        if (map != null && map.mapIcons != null)
        {
            mapIcons = map.mapIcons.Count;
            foreach (var icon in map.mapIcons)
            {
                if (icon == null) { deadMapIcons++; continue; }
                if (icon is UnitMapIcon unitIcon && unitIcon.unit == null) deadMapIcons++;
            }
        }

        var markers = 0;
        var hud = SceneSingleton<CombatHUD>.i;
        if (hud != null && MarkersRef != null)
        {
            var list = MarkersRef(hud);
            if (list != null)
            {
                markers = list.Count;
                foreach (var marker in list)
                    if (marker == null || marker.unit == null) deadUnitRefs++;
            }
        }

        units = FindObjectsByType<Unit>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Length;
        var canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
        var audio = FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
        var particles = FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
        var renderTextures = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
        var materials = Resources.FindObjectsOfTypeAll<Material>().Length;
        var meshes = Resources.FindObjectsOfTypeAll<Mesh>().Length;
        var gameObjects = Resources.FindObjectsOfTypeAll<GameObject>().Length;

        Debug.Log(
            $"[NOVR.Diag] t={(Time.realtimeSinceStartup - _sessionStart) / 60f:F0}min " +
            $"fps={avgFps:F1} (hmd {refresh:F0}Hz) worst={_worstFrame * 1000f:F0}ms slow={_slowFrames}/{_frames} " +
            $"gc0+={gcDelta} | mono used={Profiler.GetMonoUsedSizeLong() / mb:F0}MB heap={Profiler.GetMonoHeapSizeLong() / mb:F0}MB " +
            $"native={Profiler.GetTotalAllocatedMemoryLong() / mb:F0}MB reserved={Profiler.GetTotalReservedMemoryLong() / mb:F0}MB " +
            $"gfx={Profiler.GetAllocatedMemoryForGraphicsDriver() / mb:F0}MB | " +
            $"units={units} mapIcons={mapIcons} (dead {deadMapIcons}) hudMarkers={markers} (dead {deadUnitRefs}) " +
            $"cams={Camera.allCamerasCount} canvases={canvases} audio={audio} particles={particles} " +
            $"gameObjects={gameObjects} rt={renderTextures} mats={materials} meshes={meshes} | " +
            $"novr: ignoredCams={VrCameraManager.IgnoredCameras.Count} hitCanvases={VrCanvasHitTester.GetRegisteredCanvasCount()} " +
            $"threatCache={ThreatItemPatch.CachedEntryCount}");

        ReportEffects();
    }

    // Breaks the particle systems down by the effect they belong to, to show which effect piles up.
    private static void ReportEffects()
    {
        var pooled = FindObjectsByType<ParticleEffectManager.PooledEffectReturner>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        var pooledActive = 0;
        foreach (var p in pooled)
            if (p != null && p.gameObject.activeInHierarchy) pooledActive++;

        var damage = FindObjectsByType<DamageParticles>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var damageDetached = 0;
        foreach (var d in damage)
            if (d != null && d.transform.parent == Datum.origin) damageDetached++;

        var systems = FindObjectsByType<ParticleSystem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        var byEffect = new Dictionary<string, int[]>();
        int playing = 0, alive = 0, paused = 0, visible = 0;
        foreach (var ps in systems)
        {
            if (ps == null) continue;
            var root = ps.transform;
            while (root.parent != null && root.parent != Datum.origin && root.parent.parent != null)
                root = root.parent;
            var key = root.name;
            if (!byEffect.TryGetValue(key, out var c)) byEffect[key] = c = new int[3];
            c[0]++;
            if (ps.IsAlive(false)) { alive++; c[1]++; }
            if (ps.isPlaying) playing++;
            if (ps.isPaused) paused++;
            if (ps.TryGetComponent<ParticleSystemRenderer>(out var r) && r.isVisible) { visible++; c[2]++; }
        }

        var top = new List<KeyValuePair<string, int[]>>(byEffect);
        top.Sort((a, b) => b.Value[0].CompareTo(a.Value[0]));
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < top.Count && i < 12; i++)
            sb.Append($" {top[i].Key}={top[i].Value[0]}/alive {top[i].Value[1]}/vis {top[i].Value[2]};");

        Debug.Log(
            $"[NOVR.Diag] effects: pooled={pooled.Length} (active {pooledActive}) damageParticles={damage.Length} " +
            $"(detached {damageDetached}) activeSystems={systems.Length} playing={playing} alive={alive} " +
            $"paused={paused} visible={visible} | top:{sb}");
    }

    private static float GetHmdRefreshRate()
    {
        SubsystemManager.GetSubsystems(Displays);
        foreach (var display in Displays)
            if (display.running && display.TryGetDisplayRefreshRate(out var rate) && rate > 1f)
                return rate;
        return 0f;
    }

    private static AccessTools.FieldRef<TObj, TField>? TryFieldRef<TObj, TField>(string name)
    {
        try
        {
            return AccessTools.FieldRefAccess<TObj, TField>(name);
        }
        catch
        {
            return null;
        }
    }
}
