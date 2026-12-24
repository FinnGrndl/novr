# Third-party notices

NOVR includes code adapted from these MIT-licensed mods for Nuclear Option. Their licence texts ship beside the code.

## NO Map Overhaul

- Source: https://github.com/baanish/NO-Map-Overhaul (0.7.8, commit d5d3145)
- Copyright (c) 2026 Aanish Bhirud, MIT licence: `NOVR.MapOverhaul/LICENSE.txt`
- Its own third-party notice (NOAutopilot, MIT): `NOVR.MapOverhaul/THIRD_PARTY_NOTICES.md`
- In NOVR: the `NOVR.MapOverhaul` project, built as `BepInEx/plugins/NOVR/NOVR.MapOverhaul.dll`. Changed for VR: the map
  tools take NOVR's VR cursor as their pointer (`Vr/MapScreen.cs`), and its labels, rings and pattern guide in the 3D view
  are placed on NOVR's VR HUD (`Vr/HudScreen.cs`). Plugin GUID `deltawing.novr.mapoverhaul`; it refuses to load beside the
  standalone mod.

## NO Missile Indicators

- Source: https://github.com/baanish/NO-Missile-Indicators (0.2.1, commit 70b2920)
- Copyright (c) 2026 Aanish Bhirud, MIT licence: `NOVR/MissileIndicators/LICENSE-NoMissileIndicators.txt`
- In NOVR: `NOVR/MissileIndicators/`, part of `NOVR.dll`, with VR placement on NOVR's HUD and two game controls
  (Toggle Missile Indicators, Cycle Missile Indicator Style) registered through the Extra Input Framework.
