using System;
using System.Runtime.CompilerServices;

namespace NoMapOverhaul.Hud;

/// <summary>
/// The vector <see cref="MissileFlight"/> steps with. The game's Mono runtime calls <c>System.Numerics.Vector3</c>'s
/// operators instead of inlining them, which doubles the cost of an estimate; these inline and give the same results.
/// </summary>
public readonly struct FlightVector
{
    public readonly float X;
    public readonly float Y;
    public readonly float Z;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public FlightVector(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static FlightVector Zero => default;

    public static FlightVector UnitX => new(1f, 0f, 0f);

    public static FlightVector UnitY => new(0f, 1f, 0f);

    public static FlightVector UnitZ => new(0f, 0f, 1f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector operator +(FlightVector a, FlightVector b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector operator -(FlightVector a, FlightVector b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector operator -(FlightVector a) => new(-a.X, -a.Y, -a.Z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector operator *(FlightVector a, float s) => new(a.X * s, a.Y * s, a.Z * s);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector operator *(float s, FlightVector a) => new(a.X * s, a.Y * s, a.Z * s);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector operator /(FlightVector a, float s) => new(a.X / s, a.Y / s, a.Z / s);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Dot(FlightVector a, FlightVector b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector Cross(FlightVector a, FlightVector b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float LengthSquared() => X * X + Y * Y + Z * Z;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Length() => MathF.Sqrt(X * X + Y * Y + Z * Z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector Normalize(FlightVector a) => a / a.Length();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Distance(FlightVector a, FlightVector b) => (a - b).Length();

    public static implicit operator FlightVector(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    public override string ToString() => $"<{X}, {Y}, {Z}>";
}

/// <summary>The two-axis vector <see cref="MissileFlight"/>'s controller steps with, inlined for the same reason as <see cref="FlightVector"/>.</summary>
public readonly struct FlightVector2
{
    public readonly float X;
    public readonly float Y;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public FlightVector2(float x, float y)
    {
        X = x;
        Y = y;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector2 operator +(FlightVector2 a, FlightVector2 b) => new(a.X + b.X, a.Y + b.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector2 operator -(FlightVector2 a, FlightVector2 b) => new(a.X - b.X, a.Y - b.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector2 operator *(FlightVector2 a, float s) => new(a.X * s, a.Y * s);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FlightVector2 operator /(FlightVector2 a, float s) => new(a.X / s, a.Y / s);
}
