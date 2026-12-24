using System;
using Vector2 = NoMapOverhaul.Hud.FlightVector2;
using Vector3 = NoMapOverhaul.Hud.FlightVector;

namespace NoMapOverhaul.Hud;

/// <summary>A curve sampled at even steps from <c>From</c> to <c>To</c>, read with straight lines between samples and held at its ends, as the game's <c>AnimationCurve</c> holds.</summary>
public sealed class SampledCurve
{
    private readonly float[] _values;
    private readonly float _from;
    private readonly float _step;
    private readonly float _invStep;

    public SampledCurve(float from, float to, float[] values)
    {
        if (values.Length < 2 || !(to > from))
        {
            throw new ArgumentException("A sampled curve needs two samples and a range.");
        }

        _values = values;
        _from = from;
        _step = (to - from) / (values.Length - 1);
        _invStep = 1f / _step;
    }

    /// <summary>The input where the curve first reaches its highest value.</summary>
    public float PeakAt()
    {
        var peak = 0;
        for (var i = 1; i < _values.Length; i++)
        {
            if (_values[i] > _values[peak])
            {
                peak = i;
            }
        }

        return _from + peak * _step;
    }

    public static SampledCurve Sample(float from, float to, int count, Func<float, float> curve)
    {
        var values = new float[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = curve(from + (to - from) * i / (count - 1));
        }

        return new SampledCurve(from, to, values);
    }

    public float this[float x]
    {
        get
        {
            var at = (x - _from) * _invStep;
            if (!(at > 0f))
            {
                return _values[0];
            }

            var index = (int)at;
            if (index >= _values.Length - 1)
            {
                return _values[_values.Length - 1];
            }

            var fraction = at - index;
            return _values[index] + (_values[index + 1] - _values[index]) * fraction;
        }
    }
}

/// <summary>One motor stage of a missile (<c>Missile.Motor</c>): thrust in newtons, fuel in kilograms, an ignition delay, and the speed above which it stops pushing.</summary>
public readonly struct MissileMotor
{
    public MissileMotor(float thrust, float burnTime, float fuelMass, float topSpeed, float ignitionDelay)
    {
        Thrust = thrust;
        BurnTime = burnTime;
        FuelMass = fuelMass;
        TopSpeed = topSpeed;
        IgnitionDelay = ignitionDelay;
    }

    public float Thrust { get; }
    public float BurnTime { get; }
    public float FuelMass { get; }
    public float TopSpeed { get; }
    public float IgnitionDelay { get; }
}

/// <summary>The seekers whose guidance the flight model follows. Cruise missiles, ballistic missiles and guided bombs are left out on purpose: their paths follow terrain, waypoints or a ballistic arc the model does not copy, so their time stays blank.</summary>
public enum MissileSeekerKind
{
    ActiveRadar,
    SemiActiveRadar,
    Infrared,
    AntiRadiation,
    Optical,
    Laser,
}

/// <summary>
/// A missile type's fixed values, read once from its prefab: the body (<c>Missile</c>), its rigidbody, and its seeker.
/// Units are SI, angles in radians unless named in degrees. Curves are indexed by angle of attack, air density by
/// altitude in kilometres.
/// </summary>
public sealed class MissileProfile
{
    public string Name { get; set; } = "";
    public MissileSeekerKind Seeker { get; set; }
    public float Mass { get; set; }
    public float FinArea { get; set; }
    public bool FoldingFins { get; set; }
    public float SupersonicDrag { get; set; }
    public float LinearDamping { get; set; }
    public float AngularDamping { get; set; }
    public float MaxAngularSpeed { get; set; } = 7f;
    public float Gravity { get; set; } = 9.81f;
    public float Torque { get; set; }
    public float GLimit { get; set; }
    public float MaxTurnRateDegrees { get; set; }
    public float PidP { get; set; }
    public float PidI { get; set; }
    public float PidD { get; set; }
    public MissileMotor[] Motors { get; set; } = Array.Empty<MissileMotor>();
    public SampledCurve Lift { get; set; } = null!;
    public SampledCurve Drag { get; set; } = null!;
    public SampledCurve AirDensity { get; set; } = null!;

    /// <summary>The speed the seeker assumes the missile flies at early on; each seeker reads it from a different place.</summary>
    public float SeekerTopSpeed { get; set; }
    public float GuidanceDelay { get; set; }
    public float FinDelay { get; set; }
    public float ArmDelay { get; set; }
    public float LoftAmount { get; set; }
    public float MaxLead { get; set; } = 10f;
    public float MaxTargetSpeed { get; set; } = float.MaxValue;
    public float SelfDestructSpeed { get; set; } = 200f;
    public float TopAttackAmount { get; set; }
    public float TopAttackMinRange { get; set; }
    public float TopAttackMaxRange { get; set; }
    public float TopAttackTooCloseRange { get; set; }
}

/// <summary>
/// The moment of a launch: positions in metres with Y the altitude above sea level, the missile's nose and starting
/// velocity (the launching aircraft's), the target's position and velocity, the wind, and the physics step. The target
/// is assumed to hold its velocity.
/// </summary>
public readonly struct MissileLaunch
{
    public MissileLaunch(Vector3 position, Vector3 velocity, Vector3 forward, Vector3 targetPosition, Vector3 targetVelocity, Vector3 wind, float step, bool topAttack)
    {
        Position = position;
        Velocity = velocity;
        Forward = forward;
        TargetPosition = targetPosition;
        TargetVelocity = targetVelocity;
        Wind = wind;
        Step = step;
        TopAttack = topAttack;
    }

    public Vector3 Position { get; }
    public Vector3 Velocity { get; }
    public Vector3 Forward { get; }
    public Vector3 TargetPosition { get; }
    public Vector3 TargetVelocity { get; }
    public Vector3 Wind { get; }
    public float Step { get; }

    /// <summary>The optical seeker's top attack applies to this target (<c>TopAttack.ShouldUseTopAttack</c>).</summary>
    public bool TopAttack { get; }
}

/// <summary>
/// The steps <see cref="MissileFlight"/> flies a shot at, in seconds: a coarse one for most of the flight, and a fine one
/// for its first <see cref="MissileFlight.FineFirstSeconds"/> and last <see cref="MissileFlight.FineLastSeconds"/>.
/// Longer steps cost less and read further from the time the missile flies.
/// </summary>
public readonly struct FlightSteps
{
    public FlightSteps(float coarse, float fine)
    {
        Coarse = coarse;
        Fine = fine;
    }

    public float Coarse { get; }
    public float Fine { get; }

    /// <summary>
    /// 30 to 100 steps a shot. Every recorded launch stays within 5% (at least half a second) of the time it flew, the long
    /// AAM-29 shot 1.5 s long; at a 1 s coarse step the 10 s IRM-S2 shot falls out of it.
    /// </summary>
    public static readonly FlightSteps Perfect = new(0.5f, 0.1f);

    /// <summary>
    /// The steps for each Estimate precision. At ±1 s a shot takes about a third of Perfect's steps and every recorded
    /// launch stays within a second of the time it flew; Rough takes about a fifth, and its longer steps start to miss the
    /// turn of a short shot, so its times run up to a second and a half off.
    /// </summary>
    public static FlightSteps For(EstimatePrecision precision) => precision switch
    {
        EstimatePrecision.Perfect => Perfect,
        EstimatePrecision.Rough => new FlightSteps(2f, 0.5f),
        _ => new FlightSteps(1.5f, 0.25f),
    };
}

/// <summary>The Estimate precision setting: how finely, and how often, the missile estimate flies a shot.</summary>
public enum EstimatePrecision
{
    Perfect,
    WithinASecond,
    Rough,
}

/// <summary>
/// Flies a missile forward from launch, step by step, with the game's own rules: each motor stage's thrust, burn and
/// ignition delay; lift and drag from the missile's curves, fin area and the air's density; the steering controller and
/// its turn limits; and each seeker's aim point, loft included. It returns the seconds from launch to the moment the
/// missile passes the target within fusing distance, or null when the game would have it miss, fall below its
/// self-destruct speed, hit the sea, or fly past <see cref="MaxSeconds"/>.
/// <para>
/// The model is a deliberate simplification of a few things the game does with randomness or with information the HUD
/// does not have: it assumes the seeker keeps its lock the whole way, the target holds its velocity, the missile flies
/// wings level, and it ignores the seekers' random aim errors, weaving (<c>JinkEvasion</c>), terrain, and wind
/// compensation. The time it gives is an estimate, which is why the readout shows it with a "~".
/// </para>
/// </summary>
public static class MissileFlight
{
    public const float MaxSeconds = 180f;

    /// <summary>
    /// The game's physics steps a <see cref="SteepDiveDegrees"/> shot flies as one. Two halve its cost, and every recorded
    /// launch stays as close to the time it flew as at one; at three the 10 s IRM-S2 and 35 s AAM-29 shots drift a further 0.2 to 0.3 s.
    /// </summary>
    public const int GameStepsPerStep = 2;

    /// <summary>
    /// How long a shot flies at the fine step (<see cref="FlightSteps"/>) after launch, while the motor lights and the
    /// guidance wakes, and before it reaches the target, while the missile makes its last turn.
    /// </summary>
    public const float FineFirstSeconds = 1f;

    /// <inheritdoc cref="FineFirstSeconds"/>
    public const float FineLastSeconds = 2f;

    /// <summary>
    /// A target this far below the launch line, in degrees, is flown <see cref="GameStepsPerStep"/> physics steps at a
    /// time with the game's steering controller: settled steering pitches over far tighter than the controller does in a
    /// steep close dive, and read an ARAD-116 at a radar 2 km ahead from 7 km up 11 s against the controller's 19 s.
    /// </summary>
    public const float SteepDiveDegrees = 45f;

    /// <summary>
    /// How far the settled nose leads the aim point once on target, as a share of the controller's lead: the controller
    /// points the nose as far past the aim point as the flight path is short of it. At the full share a settled step
    /// overcorrects, the nose swings from side to side of the aim, and the drag of that swing read long AAM-29 tail chases
    /// up to 19 s late; at 0.4 the worst is under 1 s.
    /// </summary>
    private const float OnTargetLead = 0.4f;

    /// <summary>How long the settled nose takes to close most of the way on where the controller would hold it, standing in for the controller's own lag.</summary>
    private const float NoseLagSeconds = 0.3f;

    /// <summary>
    /// The closest pass that counts as a hit. The game's fuses act once the missile is within a quarter second of flight
    /// of the target and about to pass it (<c>Missile.ProxyFuse</c>); a missile that guides passes within metres, one
    /// that can't make the turn passes wide.
    /// </summary>
    public const float HitWithinMeters = 50f;

    private const float Deg2Rad = MathF.PI / 180f;

    public static float? TimeOfFlight(MissileProfile missile, MissileLaunch launch) => TimeOfFlight(missile, launch, FlightSteps.Perfect);

    public static float? TimeOfFlight(MissileProfile missile, MissileLaunch launch, FlightSteps steps)
    {
        var flight = new Flight(missile, launch, steps);
        return flight.Run();
    }

    /// <summary>The speed the game's top speed calculation gives for an altitude (<c>Missile.GetTopSpeed</c>): the last stage's thrust against drag at a quarter of a degree, capped at the total change in speed the motors can give.</summary>
    public static float TopSpeed(MissileProfile missile, float altitudeMeters)
    {
        if (missile.Motors.Length == 0)
        {
            return 0f;
        }

        var drag = missile.Drag[MathF.PI / 360f];
        var density = missile.AirDensity[altitudeMeters * 0.001f];
        return MathF.Min(MathF.Sqrt(missile.Motors[missile.Motors.Length - 1].Thrust / (drag * density * 0.5f * missile.FinArea)), DeltaV(missile));
    }

    /// <summary><c>Missile.CalcDeltaV</c>.</summary>
    public static float DeltaV(MissileProfile missile)
    {
        var total = 0f;
        var mass = missile.Mass;
        foreach (var motor in missile.Motors)
        {
            var exhaust = motor.Thrust * motor.BurnTime / motor.FuelMass;
            total += exhaust * MathF.Log(mass / (mass - motor.FuelMass));
            mass -= motor.FuelMass;
        }

        return total;
    }

    /// <summary><c>FastMath.Direction</c> normalised, or zero for a zero vector as Unity's <c>normalized</c> gives.</summary>
    private static Vector3 Normalized(Vector3 v)
    {
        var length = v.Length();
        return length > 1e-5f ? v / length : Vector3.Zero;
    }

    private static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;

    /// <summary><c>Mathf.Sign</c>, which reads 0 as positive.</summary>
    private static float Sign(float value) => value >= 0f ? 1f : -1f;

    private static float AngleBetween(Vector3 a, Vector3 b)
    {
        var lengths = a.Length() * b.Length();
        return lengths < 1e-15f ? 0f : MathF.Acos(Clamp(Vector3.Dot(a, b) / lengths, -1f, 1f));
    }

    /// <summary><c>TargetCalc.GetLeadVector</c>.</summary>
    private static Vector3 Lead(Vector3 targetPos, Vector3 platformPos, Vector3 targetVel, Vector3 platformVel, float maxLead)
    {
        var closing = Vector3.Dot(Normalized(targetPos - platformPos), platformVel - targetVel);
        return Clamp(Vector3.Distance(platformPos, targetPos) / MathF.Max(closing, 10f), 0f, maxLead) * targetVel;
    }

    /// <summary><c>TargetCalc.GetLeadVectorWithAccel</c> for a target holding its velocity: the game still adds half a second's gravity.</summary>
    private static Vector3 LeadWithGravity(Vector3 targetPos, Vector3 platformPos, Vector3 targetVel, Vector3 platformVel, float maxLead)
    {
        var closing = Vector3.Dot(Normalized(targetPos - platformPos), platformVel - targetVel);
        var time = Clamp(Vector3.Distance(platformPos, targetPos) / MathF.Max(closing, 10f), 0f, maxLead);
        return time * targetVel + MathF.Min(time * time, 1f) * 0.5f * 9.81f * Vector3.UnitY;
    }

    private static Vector3 Horizontal(Vector3 v) => new(v.X, 0f, v.Z);

    private sealed class Flight
    {
        private readonly MissileProfile _m;
        private readonly MissileLaunch _launch;
        private readonly FlightSteps _steps;

        /// <summary>How far the settled nose closes on where the controller would hold it in one coarse step, and in one fine step.</summary>
        private readonly float _coarseLag;

        /// <inheritdoc cref="_coarseLag"/>
        private readonly float _fineLag;
        private float _dt;
        private readonly float[] _fuel;
        private readonly float[] _delay;
        private Vector3 _pos;
        private Vector3 _vel;
        private Vector3 _forward;
        private Vector3 _right;
        private Vector3 _angularVelocity;
        private Vector3 _target;
        private Vector3 _aim;
        private Vector3 _knownPos;
        private Vector2 _pidIntegral;
        private Vector2 _pidErrorPrev;
        private float _mass;
        private float _speed;
        private float _time;
        private float _finArea;
        private float _engineThrust;
        private float _timeToTarget;
        private float _targetDist;
        private float _loft;
        private float _nextSlowCheck;
        private int _stage;
        private bool _finsDeploying;
        private bool _guidance;
        private bool _reachedOnTarget;
        private bool _topAttackActive;
        private bool _topAttack;

        public Flight(MissileProfile missile, MissileLaunch launch, FlightSteps steps)
        {
            _m = missile;
            _launch = launch;
            _steps = steps;
            _coarseLag = 1f - MathF.Exp(-steps.Coarse / NoseLagSeconds);
            _fineLag = 1f - MathF.Exp(-steps.Fine / NoseLagSeconds);
            _dt = launch.Step * GameStepsPerStep;
            _fuel = new float[missile.Motors.Length];
            _delay = new float[missile.Motors.Length];
            for (var i = 0; i < _fuel.Length; i++)
            {
                _fuel[i] = missile.Motors[i].FuelMass;
                _delay[i] = missile.Motors[i].IgnitionDelay;
            }

            _pos = launch.Position;
            _vel = launch.Velocity;
            _forward = Normalized(launch.Forward);
            _right = RightOf(_forward, Vector3.UnitX);
            _target = launch.TargetPosition;
            _mass = missile.Mass;
            _speed = _vel.Length();
            _finArea = 0.1f * missile.FinArea;
            _loft = missile.LoftAmount;
            var toTarget = _target - _pos;
            _maxNoseLead = missile.Lift.PeakAt();
            _coarse = !(toTarget.Y < 0f && -toTarget.Y > toTarget.Length() * MathF.Sin(SteepDiveDegrees * Deg2Rad));
            InitializeSeeker();
        }

        /// <summary>Flown at <see cref="FlightSteps"/> with settled steering, or, for a steep dive, a physics step at a time with the game's controller.</summary>
        private readonly bool _coarse;

        /// <summary>Whether the missile was closing on the target after the last step: a coarse step can carry it from closing to a step's flight past the fuse's reach, and the pass still counts.</summary>
        private bool _closing;

        /// <summary>How fast the settled nose is turning, in radians a second.</summary>
        private float _noseRate;

        /// <summary>How far the settled nose may lead the flight path: the angle of attack of the missile's most lift.</summary>
        private readonly float _maxNoseLead;

        /// <summary>Seconds to the target at the current closing speed.</summary>
        private float TimeToGo()
        {
            var to = _target - _pos;
            var closing = Vector3.Dot(Normalized(to), _vel - _launch.TargetVelocity);
            return to.Length() / MathF.Max(closing, 1f);
        }

        private Vector3 Up => Vector3.Cross(_forward, _right);

        /// <summary>The wings-level right axis: <c>Vector3.Cross(Vector3.up, forward)</c>, keeping the last one when the nose points straight up or down.</summary>
        private static Vector3 RightOf(Vector3 forward, Vector3 previous)
        {
            var right = Vector3.Cross(Vector3.UnitY, forward);
            return right.LengthSquared() > 1e-6f ? Vector3.Normalize(right) : previous;
        }

        public float? Run()
        {
            var fine = _coarse ? _steps.Fine : _dt;
            while (_time < MaxSeconds)
            {
                if (_coarse)
                {
                    _dt = _time < FineFirstSeconds || TimeToGo() < FineLastSeconds ? fine : _steps.Coarse;
                }

                MotorThrust(out var thrust);
                _speed = _vel.Length();
                _time += _dt;
                if (_time >= _nextSlowCheck)
                {
                    if (SlowCheckFails())
                    {
                        return null;
                    }
                }

                Seek();
                if (_coarse)
                {
                    SteerSettled();
                    Integrate(thrust, default);
                }
                else
                {
                    var inputs = Steering();
                    Integrate(thrust, inputs);
                }

                _target += _launch.TargetVelocity * _dt;

                var offset = _pos - _target;
                var relative = _vel - _launch.TargetVelocity;
                var wasClosing = _closing;
                _closing = Vector3.Dot(relative, offset) <= 0f;
                if (!_closing && offset.Length() < MathF.Max(_speed * ((_coarse && wasClosing ? _dt : 0f) + 0.25f), HitWithinMeters))
                {
                    return ClosestPass(offset, relative, out var after) <= HitWithinMeters ? _time - after : null;
                }

                if (_pos.Y < 0f || float.IsNaN(_pos.Y))
                {
                    return null;
                }
            }

            return null;
        }

        /// <summary>How far the missile passed from the target over the step that took it by, and the part of that step left after the closest point, in seconds.</summary>
        private float ClosestPass(Vector3 offset, Vector3 relative, out float after)
        {
            var speedSquared = relative.LengthSquared();
            after = speedSquared > 0f ? Clamp(Vector3.Dot(offset, relative) / speedSquared, 0f, _dt) : 0f;
            return (offset - relative * after).Length();
        }

        /// <summary><c>Missile.MotorThrust</c> and <c>Missile.Motor.Thrust</c>: the stage's delay counts down first, a spent stage hands over on the next step, and thrust stops above the stage's top speed.</summary>
        private void MotorThrust(out Vector3 force)
        {
            if (_coarse)
            {
                MotorThrustOverStep(out force);
                return;
            }

            force = Vector3.Zero;
            if (_stage >= _fuel.Length)
            {
                _engineThrust = 0f;
                return;
            }

            if (_fuel[_stage] <= 0f)
            {
                _engineThrust = 0f;
                _stage++;
                return;
            }

            var motor = _m.Motors[_stage];
            if (_delay[_stage] > 0f)
            {
                _delay[_stage] -= _dt;
                _engineThrust = 0f;
                return;
            }

            var burn = motor.FuelMass / motor.BurnTime * _dt;
            _fuel[_stage] -= burn;
            _mass -= burn;
            if (_speed < motor.TopSpeed)
            {
                force = motor.Thrust * _forward;
            }

            _engineThrust = motor.Thrust;
        }

        /// <summary>
        /// <see cref="MotorThrust"/> over a long step: each stage's burn for the part of the step it burns, its ignition
        /// delay counted down within the step, and one physics step without thrust at each hand-over, as in game. The force
        /// gives the step the rocket equation's change in speed at the mass the step ends with.
        /// </summary>
        private void MotorThrustOverStep(out Vector3 force)
        {
            var left = _dt;
            var speedGain = 0f;
            _engineThrust = 0f;
            while (left > 0f && _stage < _fuel.Length)
            {
                var motor = _m.Motors[_stage];
                if (_fuel[_stage] <= 0f)
                {
                    _stage++;
                    left -= _launch.Step;
                    _engineThrust = 0f;
                    continue;
                }

                if (_delay[_stage] > 0f)
                {
                    var wait = MathF.Min(_delay[_stage], left);
                    _delay[_stage] -= wait;
                    left -= wait;
                    continue;
                }

                var rate = motor.FuelMass / motor.BurnTime;
                var burnTime = MathF.Min(left, _fuel[_stage] / rate);
                _fuel[_stage] = burnTime < left ? 0f : _fuel[_stage] - rate * burnTime;
                var massBefore = _mass;
                _mass -= rate * burnTime;
                if (_speed < motor.TopSpeed)
                {
                    speedGain += motor.Thrust / rate * MathF.Log(massBefore / _mass);
                }

                _engineThrust = motor.Thrust;
                left -= burnTime;
            }

            force = speedGain * _mass / _dt * _forward;
        }

        private bool EngineOn => _engineThrust > 0f;

        private void DeployFins()
        {
            if (_m.FoldingFins)
            {
                _finsDeploying = true;
            }
            else
            {
                _finArea = _m.FinArea;
            }
        }

        private void InitializeSeeker()
        {
            var farAhead = _pos + _forward * 10000f;
            switch (_m.Seeker)
            {
                case MissileSeekerKind.ActiveRadar:
                    _knownPos = _target;
                    _aim = _target;
                    break;
                case MissileSeekerKind.SemiActiveRadar:
                    _knownPos = _target;
                    _aim = _target;
                    DeployFins();
                    _nextSlowCheck = 1f;
                    break;
                case MissileSeekerKind.Infrared:
                    _knownPos = farAhead;
                    _aim = farAhead;
                    _nextSlowCheck = 0.5f;
                    break;
                case MissileSeekerKind.AntiRadiation:
                    _knownPos = _target;
                    _aim = _pos + _forward * 100000f;
                    _nextSlowCheck = 1f;
                    break;
                case MissileSeekerKind.Optical:
                    _knownPos = _target;
                    _aim = _target;
                    _topAttack = _launch.TopAttack && _m.TopAttackAmount > 0f && Vector3.Distance(_target, _pos) > _m.TopAttackTooCloseRange;
                    OpticalDistanceAndTime();
                    break;
                case MissileSeekerKind.Laser:
                    _knownPos = farAhead;
                    _aim = farAhead;
                    DeployFins();
                    _nextSlowCheck = 1f;
                    break;
            }
        }

        private bool LosingGroundOrMissed => Vector3.Dot(_vel, _vel - _launch.TargetVelocity) < 0f || Vector3.Dot(_aim - _pos, _vel) < 0f;

        /// <summary>Each seeker's once-a-second checks: self-destruct when slow or past the aim point, and the loft's distance and time to go.</summary>
        private bool SlowCheckFails()
        {
            var interval = _m.Seeker == MissileSeekerKind.Infrared ? 0.5f : 1f;
            _nextSlowCheck += interval;
            var slow = _speed < _m.SelfDestructSpeed;
            switch (_m.Seeker)
            {
                case MissileSeekerKind.ActiveRadar:
                    if ((_time > 10f || (!EngineOn && _time > 2f)) && (LosingGroundOrMissed || slow))
                    {
                        return true;
                    }

                    if (_m.LoftAmount > 0f)
                    {
                        var toKnown = _knownPos - _pos;
                        var closing = Vector3.Dot(Normalized(toKnown), _vel);
                        _targetDist = toKnown.Length();
                        _timeToTarget = _targetDist / MathF.Max(closing, 10f);
                    }

                    return false;
                case MissileSeekerKind.SemiActiveRadar:
                    return !EngineOn && _time > _m.ArmDelay && (LosingGroundOrMissed || slow);
                case MissileSeekerKind.AntiRadiation:
                    if (!EngineOn && (LosingGroundOrMissed || slow))
                    {
                        return true;
                    }

                    if (_m.LoftAmount > 0f)
                    {
                        var toKnown = _knownPos - _pos;
                        var closing = Vector3.Dot(Normalized(toKnown), _vel);
                        _targetDist = toKnown.Length();
                        _timeToTarget = _targetDist / MathF.Max(closing, 10f);
                    }

                    return false;
                case MissileSeekerKind.Optical:
                    if (!EngineOn && _time > 1f)
                    {
                        if (LosingGroundOrMissed || (slow && _time > 5f))
                        {
                            return true;
                        }

                        if (_timeToTarget < 5f)
                        {
                            _loft = 1f;
                        }
                    }

                    if (_loft > 0f && _time >= _m.GuidanceDelay)
                    {
                        OpticalDistanceAndTime();
                    }

                    return false;
                default:
                    return !EngineOn && (LosingGroundOrMissed || slow);
            }
        }

        /// <summary><c>OpticalSeeker.CalcDistAndTimeToTarget</c>: level distance, and time at the level closing speed but never slower than the self-destruct speed.</summary>
        private void OpticalDistanceAndTime()
        {
            var level = Horizontal(_knownPos - _pos);
            _targetDist = level.Length();
            var closing = Vector3.Dot(Normalized(level), _vel);
            _timeToTarget = _targetDist / MathF.Max(closing, _m.SelfDestructSpeed);
        }

        private Vector3 PlatformVelocityEarly => _time < 3f ? _forward * _m.SeekerTopSpeed : _vel;

        /// <summary>Each seeker's <c>Seek</c>: where the missile steers this step.</summary>
        private void Seek()
        {
            var targetVel = _launch.TargetVelocity;
            switch (_m.Seeker)
            {
                case MissileSeekerKind.ActiveRadar:
                {
                    if (!_guidance && _time > _m.GuidanceDelay)
                    {
                        _guidance = true;
                        DeployFins();
                    }

                    if (!_guidance)
                    {
                        _aim = _pos + _forward * 10000f;
                        return;
                    }

                    _knownPos = _target;
                    var lead = LeadWithGravity(_knownPos, _pos, targetVel, PlatformVelocityEarly, _m.MaxLead);
                    if (_m.LoftAmount > 0f)
                    {
                        if (_time < 3f)
                        {
                            _timeToTarget = _targetDist / _m.SeekerTopSpeed;
                        }

                        lead += MathF.Min(_timeToTarget * _timeToTarget * 4.905f * _m.LoftAmount, _targetDist * _m.LoftAmount) * Vector3.UnitY;
                        _timeToTarget -= _dt;
                    }

                    _aim = AboveSea(_knownPos + lead);
                    return;
                }
                case MissileSeekerKind.SemiActiveRadar:
                {
                    _knownPos = _target;
                    var lead = _time > _m.ArmDelay ? LeadWithGravity(_knownPos, _pos, targetVel, PlatformVelocityEarly, 10f) : Vector3.Zero;
                    _aim = AboveSea(_knownPos + lead);
                    return;
                }
                case MissileSeekerKind.Infrared:
                {
                    if (!_guidance && _time > _m.GuidanceDelay)
                    {
                        DeployFins();
                        _guidance = true;
                    }

                    var knownVel = Vector3.Zero;
                    if (_guidance)
                    {
                        _knownPos = _target;
                        knownVel = targetVel;
                    }

                    var platformVel = Normalized(_knownPos - _pos) * (_time < 3f ? _m.SeekerTopSpeed : _speed);
                    _aim = AboveSea(_knownPos + LeadWithGravity(_knownPos, _pos, knownVel, platformVel, _m.MaxLead));
                    return;
                }
                case MissileSeekerKind.AntiRadiation:
                {
                    if (!_finsDeploying && _finArea < _m.FinArea && _time > _m.FinDelay)
                    {
                        DeployFins();
                    }

                    if (!_guidance && _time > _m.GuidanceDelay)
                    {
                        _guidance = true;
                    }

                    _knownPos = _target;
                    if (!_guidance)
                    {
                        return;
                    }

                    var clamped = _m.MaxTargetSpeed < 1000f ? ClampMagnitude(targetVel, _m.MaxTargetSpeed) : targetVel;
                    var lead = Lead(_knownPos, _pos, clamped, _vel, 10f);
                    if (_m.LoftAmount > 0f)
                    {
                        lead += MathF.Min(_timeToTarget * _timeToTarget * 4.905f * _m.LoftAmount, _targetDist * _m.LoftAmount) * Vector3.UnitY;
                        _timeToTarget -= _dt;
                    }

                    _aim = _knownPos + lead;
                    return;
                }
                case MissileSeekerKind.Optical:
                {
                    _knownPos = _target;
                    if (_guidance)
                    {
                        var lead = Lead(_knownPos, _pos, targetVel, PlatformVelocityEarly, 10f);
                        if (_loft > 0f && !_topAttackActive)
                        {
                            var loft = MathF.Min(_timeToTarget * _timeToTarget * 4.905f * _loft, _targetDist * _loft);
                            var terminal = MathF.Min(_timeToTarget * _timeToTarget, 25f) * 4.905f;
                            lead += MathF.Max(loft, terminal) * Vector3.UnitY;
                            _timeToTarget -= _dt;
                        }

                        if (_topAttack && Vector3.Distance(_pos, _knownPos) <= _m.TopAttackMaxRange)
                        {
                            _topAttackActive = true;
                            lead += Clamp(Horizontal(_knownPos - _pos).Length() * 0.5f / _m.TopAttackMinRange - 0.2f, 0f, 1f) * _m.TopAttackAmount * Vector3.UnitY;
                        }

                        _aim = _knownPos + lead;
                    }

                    if (!_finsDeploying && _finArea < _m.FinArea && _time > _m.FinDelay)
                    {
                        DeployFins();
                    }

                    if (!_guidance && _time > _m.GuidanceDelay)
                    {
                        _guidance = true;
                    }

                    return;
                }
                case MissileSeekerKind.Laser:
                {
                    _knownPos = _target;
                    if (_time < _m.GuidanceDelay)
                    {
                        return;
                    }

                    var platformVel = EngineOn ? _forward * _m.SeekerTopSpeed : _vel;
                    var lead = Lead(_knownPos, _pos, targetVel, platformVel, 10f);
                    var distance = Vector3.Distance(_knownPos, _pos);
                    var time = distance / MathF.Max(EngineOn ? _m.SeekerTopSpeed : _speed, 10f);
                    lead += MathF.Min(time * time, 4f) * 4.905f * Vector3.UnitY;
                    _aim = _knownPos + lead;
                    return;
                }
            }
        }

        private static Vector3 AboveSea(Vector3 point) => new(point.X, MathF.Max(point.Y, 0f), point.Z);

        private static Vector3 ClampMagnitude(Vector3 v, float max)
        {
            var length = v.Length();
            return length > max ? v * (max / length) : v;
        }

        /// <summary><c>Missile.Steering</c>: the pitch and yaw inputs from the controller, aiming the nose (blended with the flight path once on target) at the aim point, at most 45 degrees at a time.</summary>
        private Vector2 Steering()
        {
            var toAim = Normalized(_aim - _pos);
            var reference = _reachedOnTarget ? _forward * 0.5f + Normalized(_vel) * 0.5f : _forward;
            if (!_reachedOnTarget && _time > 2f && AngleBetween(toAim, reference) < 10f * Deg2Rad)
            {
                _reachedOnTarget = true;
            }

            var lookForward = Normalized(reference);
            if (Vector3.Dot(toAim, reference) < 0.71f)
            {
                toAim = RotateTowards(lookForward, toAim, MathF.PI / 4f);
            }

            var lookRight = RightOf(lookForward, _right);
            var lookUp = Vector3.Cross(lookForward, lookRight);
            var error = new Vector2(-Vector3.Dot(toAim, lookUp) * 30f, Vector3.Dot(toAim, lookRight) * 30f);

            var integral = new Vector2(MathF.Abs(error.X) < 0.1f ? _pidIntegral.X + error.X : 0f, MathF.Abs(error.Y) < 0.1f ? _pidIntegral.Y + error.Y : 0f);
            _pidIntegral = integral;
            var derivative = (error - _pidErrorPrev) / _dt;
            _pidErrorPrev = error;
            var proportional = new Vector2(Clamp(error.X, -1f, 1f), Clamp(error.Y, -1f, 1f));
            var output = proportional * _m.PidP + integral * _m.PidI + derivative * _m.PidD;
            return new Vector2(Clamp(output.X, -1f, 1f), Clamp(output.Y, -1f, 1f));
        }

        /// <summary>
        /// Where the game's steering controller settles the nose, for steps too long for the controller itself, which
        /// overshoots and swings at them: on the aim point, or, once on target, where the blend of nose and flight path the
        /// controller steers points at it, with <see cref="OnTargetLead"/> of its lead. The nose turns there no faster than
        /// the turn-rate and g limits allow, gathering speed at the controller's torque, and lags it by <see cref="NoseLagSeconds"/>.
        /// </summary>
        private void SteerSettled()
        {
            var toAim = Normalized(_aim - _pos);
            var velocity = Normalized(_vel);
            if (!_reachedOnTarget && _time > 2f && AngleBetween(toAim, _forward) < 10f * Deg2Rad)
            {
                _reachedOnTarget = true;
            }

            var want = _reachedOnTarget ? Normalized(toAim + (Vector3.Dot(toAim, velocity) * toAim - velocity) * OnTargetLead) : toAim;
            want = RotateTowards(velocity, want, _maxNoseLead);
            var limit = _m.MaxAngularSpeed;
            if (_m.MaxTurnRateDegrees > 0f || _m.GLimit > 0f)
            {
                limit = MathF.Min(limit, MathF.Min(_m.MaxTurnRateDegrees * Deg2Rad, 9.81f * _m.GLimit / MathF.Max(_speed, 1f)));
            }

            want = Normalized(_forward + (want - _forward) * (_dt == _steps.Coarse ? _coarseLag : _fineLag));
            var angle = AngleBetween(_forward, want);
            _noseRate = MathF.Min(MathF.Min(limit, _noseRate + _m.Torque * _dt), MathF.Sqrt(2f * _m.Torque * angle));
            _forward = RotateTowards(_forward, want, _noseRate * _dt);
            _right = RightOf(_forward, _right);
            _angularVelocity = Vector3.Zero;
        }

        /// <summary><c>Vector3.RotateTowards</c> for unit vectors: turn <paramref name="from"/> toward <paramref name="to"/> by at most <paramref name="maxRadians"/>.</summary>
        private static Vector3 RotateTowards(Vector3 from, Vector3 to, float maxRadians)
        {
            var angle = AngleBetween(from, to);
            if (angle <= maxRadians || angle < 1e-6f)
            {
                return to;
            }

            var axis = Vector3.Normalize(to - from * Vector3.Dot(from, to));
            return Vector3.Normalize(from * MathF.Cos(maxRadians) + axis * MathF.Sin(maxRadians));
        }

        /// <summary><c>Missile.ApplyAero</c> and the rigidbody's step: lift toward the nose, drag against the airflow with the transonic rise, gravity, damping, and the controller's torque within the turn-rate and g limits.</summary>
        private void Integrate(Vector3 thrust, Vector2 inputs)
        {
            if (_finsDeploying)
            {
                _finArea += (_m.FinArea - _finArea) * (1f - MathF.Pow(0.9f, _dt * 60f));
            }

            var air = _vel - _launch.Wind;
            var airSquared = air.LengthSquared();
            var angleOfAttack = AngleBetween(_forward, air);
            var density = _m.AirDensity[_pos.Y * 0.001f];
            var liftDirection = Normalized(Vector3.Cross(Vector3.Cross(_forward, air), air));
            var liftForce = _m.Lift[angleOfAttack] * density * airSquared * -0.5f * _finArea;
            var dragAngle = angleOfAttack;
            if (_coarse && angleOfAttack > 1e-4f)
            {
                var airSpeed = MathF.Sqrt(airSquared);
                var x = MathF.Abs(liftForce) / _mass / airSpeed / angleOfAttack * _dt;
                var scale = x > 1e-4f ? (1f - MathF.Exp(-x)) / x : 1f;
                liftForce *= scale;
                dragAngle *= scale;
            }

            var lift = liftDirection * liftForce;
            var drag = -Normalized(air) * (_m.Drag[dragAngle] * density * airSquared * 0.5f * _finArea);
            if (_m.SupersonicDrag > 0f)
            {
                var sound = MathF.Max(-0.005f * _pos.Y + 340f, 290f);
                const float band = 0.1f;
                if (_speed > (1f + band) * sound)
                {
                    drag *= 1f + _m.SupersonicDrag;
                }
                else if (_speed > (1f - band) * sound)
                {
                    var rise = _m.SupersonicDrag + 0.15f;
                    var from = MathF.Min(MathF.Abs((sound - _speed) / sound), band);
                    var toward = (band - from) / band;
                    drag *= 1f + toward * toward * toward * rise;
                }
            }

            var acceleration = (thrust + lift + drag) / _mass - _m.Gravity * Vector3.UnitY;
            var before = _vel;
            _vel = (_vel + acceleration * _dt) / (1f + _dt * _m.LinearDamping);
            _pos += (_coarse ? (before + _vel) * 0.5f : _vel) * _dt;
            if (_coarse)
            {
                return;
            }

            var up = Up;
            var localAngular = new Vector2(Vector3.Dot(_angularVelocity, _right), Vector3.Dot(_angularVelocity, up));
            var torque = inputs * _m.Torque;
            if (_m.MaxTurnRateDegrees > 0f || _m.GLimit > 0f)
            {
                var limit = MathF.Min(_m.MaxTurnRateDegrees * Deg2Rad, 9.81f * _m.GLimit / MathF.Max(_speed, 1f));
                var next = localAngular + torque * _dt;
                var overX = MathF.Max(MathF.Abs(next.X) - limit, 0f);
                var overY = MathF.Max(MathF.Abs(next.Y) - limit, 0f);
                torque -= new Vector2(Sign(torque.X) * overX / _dt, Sign(torque.Y) * overY / _dt);
            }

            _angularVelocity += (torque.X * _right + torque.Y * up) * _dt;
            _angularVelocity /= 1f + _dt * _m.AngularDamping;
            var spin = _angularVelocity.Length();
            if (spin > _m.MaxAngularSpeed)
            {
                _angularVelocity *= _m.MaxAngularSpeed / spin;
                spin = _m.MaxAngularSpeed;
            }

            if (spin > 0f)
            {
                var axis = _angularVelocity / spin;
                var angle = spin * _dt;
                var sin = MathF.Sin(angle);
                var cos = MathF.Cos(angle);
                var turned = _forward * cos + Vector3.Cross(axis, _forward) * sin + axis * (Vector3.Dot(axis, _forward) * (1f - cos));
                _forward = Vector3.Normalize(turned);
                _right = RightOf(_forward, _right);
            }
        }
    }
}
