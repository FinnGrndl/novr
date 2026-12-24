using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace NoMapOverhaul.Hud;

/// <summary>
/// Reads a missile type's fixed values from its prefab into a <see cref="MissileProfile"/> for <see cref="MissileFlight"/>,
/// once per weapon type: the values never change in flight, so a sortie's weapons are read when it starts and kept. The
/// fields are private to the game, so they are read by name; a game update that renames one, or a seeker the model does
/// not follow, gives null and the readout stays blank for that weapon.
/// </summary>
internal static class MissileProfiles
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Dictionary<WeaponInfo, MissileProfile?> Cache = new();
    private static SampledCurve? _airDensity;

    public static MissileProfile? For(WeaponInfo info, ManualLogSource log)
    {
        if (!Cache.TryGetValue(info, out var profile))
        {
            profile = Read(info, log);
            Cache[info] = profile;
            if (profile != null)
            {
                log.LogInfo(Describe(profile));
            }
        }

        return profile;
    }

    private static MissileProfile? Read(WeaponInfo info, ManualLogSource log)
    {
        if (!info.missile || info.weaponPrefab == null || !info.weaponPrefab.TryGetComponent<Missile>(out var missile) ||
            !info.weaponPrefab.TryGetComponent<Rigidbody>(out var body) || !info.weaponPrefab.TryGetComponent<MissileSeeker>(out var seeker))
        {
            return null;
        }

        try
        {
            var profile = new MissileProfile
            {
                Name = info.weaponName,
                Mass = Get<float>(missile, "mass"),
                FinArea = Get<float>(missile, "finArea"),
                FoldingFins = Get<Array>(missile, "foldingFins").Length > 0,
                SupersonicDrag = Get<float>(missile, "supersonicDrag"),
                LinearDamping = body.linearDamping,
                AngularDamping = body.angularDamping,
                // Missiles don't set their own limit, so each spawns with the project's. A prefab's body reads 0 here from game 0.35 on.
                MaxAngularSpeed = Physics.defaultMaxAngularSpeed,
                Gravity = body.useGravity ? -Physics.gravity.y : 0f,
                Torque = Get<float>(missile, "torque"),
                GLimit = Get<float>(missile, "gLimit"),
                MaxTurnRateDegrees = Get<float>(missile, "maxTurnRate"),
                Motors = Motors(Get<Array>(missile, "motors")),
                Lift = AngleCurve(Get<AnimationCurve>(missile, "liftCurve")),
                Drag = AngleCurve(Get<AnimationCurve>(missile, "dragCurve")),
                AirDensity = AirDensity(log),
            };
            var pid = Get<PIDFactors>(missile, "PIDFactors");
            profile.PidP = pid.P;
            profile.PidI = pid.I;
            profile.PidD = pid.D;
            return profile.FinArea > 0f && profile.Motors.Length > 0 && ReadSeeker(profile, seeker, missile, info) ? profile : null;
        }
        catch (Exception e) when (e is MissingFieldException or InvalidCastException or NullReferenceException)
        {
            log.LogWarning($"Missile ETA: can't read {info.weaponName}'s flight values, so its time stays blank: {e.Message}");
            return null;
        }
    }

    /// <summary>The game's air density by altitude in kilometres (<c>GameAssets.airDensityAltitude</c>), sampled every 250 m up to 40 km and logged once.</summary>
    private static SampledCurve AirDensity(ManualLogSource log)
    {
        if (_airDensity == null)
        {
            _airDensity = SampledCurve.Sample(0f, 40f, 161, GameAssets.i.airDensityAltitude.Evaluate);
            var parts = new string[161];
            for (var i = 0; i < parts.Length; i++)
            {
                parts[i] = G(_airDensity[i * 0.25f]);
            }

            log.LogInfo("Missile ETA air density every 250 m: " + string.Join(",", parts));
        }

        return _airDensity;
    }

    /// <summary>The seekers the model follows, matched by exact type so a subclass with its own guidance stays blank.</summary>
    private static bool ReadSeeker(MissileProfile profile, MissileSeeker seeker, Missile missile, WeaponInfo info)
    {
        if (seeker is ARHSeeker or SARHSeeker or IRSeeker or ARMSeeker or OpticalSeeker or LaserSeeker)
        {
            profile.SelfDestructSpeed = Get<float>(seeker, "selfDestructAtSpeed");
        }

        switch (seeker)
        {
            case ARHSeeker when seeker.GetType() == typeof(ARHSeeker):
                profile.Seeker = MissileSeekerKind.ActiveRadar;
                profile.GuidanceDelay = Get<float>(seeker, "guidanceDelay");
                profile.LoftAmount = Get<float>(seeker, "loftAmount");
                profile.MaxLead = Get<float>(seeker, "maxLead");
                profile.SeekerTopSpeed = missile.GetTopSpeed(0f, 0f);
                return true;
            case SARHSeeker when seeker.GetType() == typeof(SARHSeeker):
                profile.Seeker = MissileSeekerKind.SemiActiveRadar;
                profile.ArmDelay = Get<float>(seeker, "armDelay");
                profile.SeekerTopSpeed = info.maxSpeed;
                return true;
            case IRSeeker when seeker.GetType() == typeof(IRSeeker):
                profile.Seeker = MissileSeekerKind.Infrared;
                profile.GuidanceDelay = Get<float>(seeker, "guidanceDelay");
                profile.MaxLead = Get<float>(seeker, "maxLead");
                profile.SeekerTopSpeed = info.GetMaxSpeed();
                return true;
            case ARMSeeker when seeker.GetType() == typeof(ARMSeeker):
                profile.Seeker = MissileSeekerKind.AntiRadiation;
                profile.GuidanceDelay = Get<float>(seeker, "guidanceDelay");
                profile.FinDelay = Get<float>(seeker, "finDelay");
                profile.LoftAmount = Get<float>(seeker, "loftAmount");
                profile.MaxTargetSpeed = Get<float>(seeker, "maxTargetSpeed");
                return true;
            case OpticalSeeker when seeker.GetType() == typeof(OpticalSeeker):
                if (Get<float>(seeker, "timeFuse") > 0f)
                {
                    return false;
                }

                profile.Seeker = MissileSeekerKind.Optical;
                profile.GuidanceDelay = Get<float>(seeker, "guidanceDelay");
                profile.FinDelay = Get<float>(seeker, "finDelay");
                profile.LoftAmount = Get<float>(seeker, "loftAmount");
                profile.SeekerTopSpeed = missile.GetTopSpeed(0f, 0f);
                var topAttack = Get<TopAttack>(seeker, "topAttack");
                profile.TopAttackAmount = topAttack.Amount;
                profile.TopAttackTooCloseRange = topAttack.TooCloseRange;
                profile.TopAttackMinRange = Get<float>(topAttack, "minRange");
                profile.TopAttackMaxRange = Get<float>(topAttack, "maxRange");
                return true;
            case LaserSeeker when seeker.GetType() == typeof(LaserSeeker):
                profile.Seeker = MissileSeekerKind.Laser;
                profile.GuidanceDelay = Get<float>(seeker, "guidanceDelay");
                profile.SeekerTopSpeed = info.GetMaxSpeed();
                return true;
            default:
                return false;
        }
    }

    private static MissileMotor[] Motors(Array motors)
    {
        var result = new MissileMotor[motors.Length];
        for (var i = 0; i < motors.Length; i++)
        {
            var motor = motors.GetValue(i);
            result[i] = new MissileMotor(Get<float>(motor, "thrust"), Get<float>(motor, "burnTime"), Get<float>(motor, "fuelMass"), Get<float>(motor, "topSpeed"), Get<float>(motor, "delayTimer"));
        }

        return result;
    }

    /// <summary>The game reads lift and drag at the angle of attack in radians, 0 to pi; one sample a degree.</summary>
    private static SampledCurve AngleCurve(AnimationCurve curve) => SampledCurve.Sample(0f, Mathf.PI, 181, curve.Evaluate);

    private static T Get<T>(object owner, string name)
    {
        var field = owner.GetType().GetField(name, Instance) ?? AccessTools.Field(owner.GetType(), name)
            ?? throw new MissingFieldException(owner.GetType().Name, name);
        return (T)field.GetValue(owner);
    }

    /// <summary>One log line per weapon type with every value the estimate uses, so a player's log says what it was built from.</summary>
    private static string Describe(MissileProfile p)
    {
        var motors = string.Join("; ", Array.ConvertAll(p.Motors, m => $"{G(m.Thrust)} N {G(m.BurnTime)} s {G(m.FuelMass)} kg top {G(m.TopSpeed)} delay {G(m.IgnitionDelay)}"));
        return $"Missile ETA profile {p.Name}: {p.Seeker}, mass {G(p.Mass)}, fins {G(p.FinArea)}{(p.FoldingFins ? " folding" : "")}, supersonic {G(p.SupersonicDrag)}, " +
               $"damping {G(p.LinearDamping)}/{G(p.AngularDamping)}, max spin {G(p.MaxAngularSpeed)}, gravity {G(p.Gravity)}, torque {G(p.Torque)}, g {G(p.GLimit)}, turn {G(p.MaxTurnRateDegrees)}, " +
               $"PID {G(p.PidP)}/{G(p.PidI)}/{G(p.PidD)}, motors [{motors}], guidance {G(p.GuidanceDelay)}, fins at {G(p.FinDelay)}, arm {G(p.ArmDelay)}, loft {G(p.LoftAmount)}, " +
               $"lead {G(p.MaxLead)}, max target speed {G(p.MaxTargetSpeed)}, seeker top {G(p.SeekerTopSpeed)}, self-destruct {G(p.SelfDestructSpeed)}, " +
               $"top attack {G(p.TopAttackAmount)} {G(p.TopAttackMinRange)} {G(p.TopAttackMaxRange)} {G(p.TopAttackTooCloseRange)}, lift {Samples(p.Lift)}, drag {Samples(p.Drag)}";
    }

    private static string G(float value) => value.ToString("G6", CultureInfo.InvariantCulture);

    /// <summary>The curve at every degree from 0 to 180, enough to rebuild it outside the game.</summary>
    private static string Samples(SampledCurve curve)
    {
        var parts = new string[181];
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i] = G(curve[i * Mathf.Deg2Rad]);
        }

        return string.Join(",", parts);
    }

    /// <summary>The optical seeker's top attack applies to this target (<c>TopAttack.ShouldUseTopAttack</c>).</summary>
    public static bool UsesTopAttack(WeaponInfo info, Unit target) =>
        info.weaponPrefab != null && info.weaponPrefab.TryGetComponent<OpticalSeeker>(out var seeker) && Get<TopAttack>(seeker, "topAttack").ShouldUseTopAttack(target);
}
