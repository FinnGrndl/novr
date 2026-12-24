using System;
using System.Collections.Generic;
using System.Numerics;
using System.Globalization;

namespace NoMapOverhaul.Hud;

internal enum WeaponTimer
{
    None,
    Bomb,
    Missile,
}

internal static class WeaponReadout
{
    /// <summary>The pre-launch estimate's label, beside the target: <c>TOF ~23s</c>.</summary>
    public const string EstimateLabel = "TOF";

    /// <summary>The label beside a fired missile's HUD icon: <c>TTI 18s</c>.</summary>
    public const string InFlightLabel = "TTI";

    /// <summary>The timer beside one target: a loaded bomb's fall time, or a loaded missile's estimate. An empty station shows none.</summary>
    public static WeaponTimer Select(int targets, bool bomb, bool missile, int ammo)
    {
        if (targets != 1 || ammo <= 0)
        {
            return WeaponTimer.None;
        }

        return bomb ? WeaponTimer.Bomb : missile ? WeaponTimer.Missile : WeaponTimer.None;
    }

    /// <summary>The bombing HUD's fall time to one decimal place: <c>BOMB 12.3s</c>.</summary>
    public static string FallTime(float seconds) =>
        !float.IsFinite(seconds) || seconds < 0f ? "" : "BOMB " + seconds.ToString("F1", CultureInfo.InvariantCulture) + "s";

    /// <summary>
    /// Whether a target this far away is inside the missile HUD's launch range: from its MIN, inside which it reads TOO
    /// CLOSE, to its MAX, past which it reads OUT OF RANGE. The estimate stays blank outside it, so it never times a shot
    /// the game itself calls off.
    /// </summary>
    public static bool InLaunchRange(float range, float minRange, float maxRange) => range >= minRange && range <= maxRange;

    /// <summary>
    /// Whether the line needs the target tracked live. A bomb's fall time and a fired missile's time count down to where
    /// the target is now, so they blank once the track goes stale. The estimate for a missile not yet fired times a shot at
    /// the target's last known position, live or not, taking it as stationary: a ship or a building is still about there.
    /// </summary>
    public static bool NeedsLiveTrack(WeaponTimer timer, bool missileInFlight) => timer == WeaponTimer.Bomb || missileInFlight;

    /// <summary>
    /// A fired missile's time to its target: the estimate it was fired on, counted down by the time it has flown, so the
    /// label starts at the TOF the shot was taken on and runs down a second a second. The map's time, the distance over the
    /// speed toward the target, reads about twice the real time while a lofting missile climbs and is still accelerating,
    /// so it stands in only for a launch the estimate left blank, or once the estimate has run out with the missile still
    /// flying (a target that turned away).
    /// </summary>
    public static float InFlightSeconds(float? predictedAtLaunch, float flown, float mapSeconds) =>
        predictedAtLaunch is { } predicted && predicted - flown > 0f ? predicted - flown : mapSeconds;

    /// <summary>
    /// Which of the player's missiles in flight get a TTI label, given each one's type, target and time to impact, newest
    /// first: the newest missile of each type at each target, so every type headed for a target shows one time to line
    /// a salvo up by, and a second missile of the same type at the same target adds none. Past <see cref="MaxLabels"/>
    /// such pairs, the ones that hit soonest. Fills <paramref name="picked"/> with indices into
    /// <paramref name="newestFirst"/>, newest first.
    /// </summary>
    public static void PickLabelled<TType, TTarget>(IReadOnlyList<(TType Type, TTarget Target, float Seconds)> newestFirst, List<int> picked)
        where TType : class
        where TTarget : class
    {
        picked.Clear();
        for (var i = 0; i < newestFirst.Count; i++)
        {
            if (FirstOfPair(newestFirst, i))
            {
                picked.Add(i);
            }
        }

        while (picked.Count > MaxLabels)
        {
            var latest = 0;
            for (var i = 1; i < picked.Count; i++)
            {
                if (newestFirst[picked[i]].Seconds >= newestFirst[picked[latest]].Seconds)
                {
                    latest = i;
                }
            }

            picked.RemoveAt(latest);
        }
    }

    /// <summary>
    /// Where each TTI label goes so none covers another: missiles flying close together put their labels in the same
    /// spot. Labels are placed in order, newest missile first, each at its anchor unless it would overlap one already
    /// placed, in which case it moves to just below that one, as often as it takes to come clear. An anchor is a label's
    /// left edge and vertical middle, and a size its width and line height, in the HUD layer's units with y up.
    /// </summary>
    public static void StackLabels(IReadOnlyList<Vector2> anchors, IReadOnlyList<Vector2> sizes, List<Vector2> placed)
    {
        placed.Clear();
        for (var i = 0; i < anchors.Count; i++)
        {
            var spot = anchors[i];
            for (var moved = 0; moved < placed.Count && Overlapping(spot, sizes[i], placed, sizes) is var j and >= 0; moved++)
            {
                spot.Y = placed[j].Y - (sizes[i].Y + sizes[j].Y) * 0.5f;
            }

            placed.Add(spot);
        }
    }

    /// <summary>How far two labels may overlap and still count as clear, so float rounding never leaves a label just moved below another still touching it.</summary>
    private const float StackSlack = 0.01f;

    private static int Overlapping(Vector2 spot, Vector2 size, List<Vector2> placed, IReadOnlyList<Vector2> sizes)
    {
        for (var j = 0; j < placed.Count; j++)
        {
            var other = placed[j];
            if (spot.X < other.X + sizes[j].X && other.X < spot.X + size.X && MathF.Abs(spot.Y - other.Y) < (size.Y + sizes[j].Y) * 0.5f - StackSlack)
            {
                return j;
            }
        }

        return -1;
    }

    /// <summary>
    /// The most TTI labels shown at once, enough for four targets or four types of missile in one attack; more would
    /// crowd the HUD around the targets.
    /// </summary>
    public const int MaxLabels = 4;

    private static bool FirstOfPair<TType, TTarget>(IReadOnlyList<(TType Type, TTarget Target, float Seconds)> missiles, int index)
        where TType : class
        where TTarget : class
    {
        for (var i = 0; i < index; i++)
        {
            if (ReferenceEquals(missiles[i].Type, missiles[index].Type) && ReferenceEquals(missiles[i].Target, missiles[index].Target))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The estimate for a missile not yet fired, whole seconds after a "~": <c>TOF ~23s</c>.</summary>
    public static string Estimate(float seconds) => Seconds(EstimateLabel + " ~", seconds);

    /// <summary>A fired missile's time to its target in whole seconds, small enough to sit by its HUD icon: <c>TTI 18s</c>.</summary>
    public static string TimeToImpact(float seconds) => Seconds(InFlightLabel + " ", seconds);

    /// <summary>The whole seconds a TOF or TTI label shows, or null for a time it leaves blank.</summary>
    public static int? WholeSeconds(float seconds) => !float.IsFinite(seconds) || seconds < 0f ? null : (int)MathF.Round(seconds);

    private static string Seconds(string prefix, float seconds) =>
        WholeSeconds(seconds) is { } whole ? prefix + whole.ToString(CultureInfo.InvariantCulture) + "s" : "";
}
