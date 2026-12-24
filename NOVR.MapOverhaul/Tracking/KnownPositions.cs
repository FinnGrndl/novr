using System.Collections.Generic;
using System.Numerics;

namespace NoMapOverhaul.Tracking;

/// <summary>What the player's side knows about a unit this frame, in the game's terms (<c>FactionHQ</c>).</summary>
public enum TrackState
{
    /// <summary>Friendly, or spotted within the game's 4 s window (<c>FactionHQ.IsTargetBeingTracked</c>): where it is now.</summary>
    Live,

    /// <summary>Tracked once but not spotted since: the game keeps its icon at the last known position.</summary>
    Stale,

    /// <summary>Never tracked, destroyed, or gone: the game shows no icon.</summary>
    Unknown,
}

/// <summary>
/// The last position the player's side knew for each unit, so a drawing on a unit stays where the game shows its icon
/// once the track goes stale, and stays there once the unit is lost. Positions are global meters (X east, Y up, Z north).
/// </summary>
public sealed class KnownPositions
{
    private readonly Dictionary<uint, Vector3> _last = new();

    /// <summary>
    /// The position to draw <paramref name="unitId"/> at: <paramref name="reported"/>, the game's own, while the side
    /// knows the unit, live or stale, else the one remembered from the last frame it did. A stale track takes the
    /// game's last known position even after an older one was remembered, because the game may have seen the unit
    /// again on frames when nothing here resolved it, and its icon sits at the newer spot. False when the unit was
    /// never known, and <paramref name="position"/> is then meaningless.
    /// </summary>
    public bool TryResolve(uint unitId, TrackState state, Vector3 reported, out Vector3 position)
    {
        if (state == TrackState.Unknown)
        {
            return _last.TryGetValue(unitId, out position);
        }

        _last[unitId] = reported;
        position = reported;
        return true;
    }

    /// <summary>A new mission reuses unit ids.</summary>
    public void Forget() => _last.Clear();
}
