using System.Collections.Generic;

namespace NoMapOverhaul.Hud;

/// <summary>
/// Which units supply ammunition or fuel. An ammo source carries a <c>Rearmer</c> on the unit itself, where the game
/// looks for one (<c>HUDUnitMarker</c>, <c>Unit.RpcUpdateRearmerCapacity</c>): munitions trucks, ammunition bunkers and
/// dumps, munitions containers and pallets, and warships. Its <c>Capacity</c> is the mass of ammunition it holds, sent
/// to every client when it changes. A fuel source carries a <c>Refueler</c>, often on a child such as a fuel truck's
/// cistern or a ship's resupply point: fuel trucks, fuel tanks, fuel containers, and warships. It refuels friendly
/// aircraft within its range every few seconds without limit, so fuel has no amount to show. The answer is kept per
/// unit, so each unit's components are looked up once.
/// </summary>
internal static class SupplySources
{
    /// <summary>Past this many units remembered, the oldest mission's are dropped by starting over.</summary>
    private const int MaxRemembered = 4096;

    private static readonly Dictionary<Unit, (Rearmer? Ammo, bool Fuel)> Known = new();

    public static (Rearmer? Ammo, bool Fuel) Of(Unit unit)
    {
        if (Known.TryGetValue(unit, out var source))
        {
            return source;
        }

        if (Known.Count >= MaxRemembered)
        {
            Known.Clear();
        }

        source = (unit.TryGetComponent<Rearmer>(out var rearmer) ? rearmer : null, unit.GetComponentInChildren<Refueler>(true) != null);
        Known[unit] = source;
        return source;
    }

    /// <summary>
    /// The airbase a unit stands at: its own for an airbase's building, else one of its side's whose capture circle holds
    /// it. The map names an airbase's supplies on its label rather than marking each of them, since a base's bunkers,
    /// tanks and trucks pile into one unreadable heap of glyphs. A carrier's deck has no label, so its circle doesn't count.
    /// </summary>
    public static Airbase? AirbaseOf(Unit unit)
    {
        if (unit is Building { Networkairbase: { } own })
        {
            return own;
        }

        if (unit.NetworkHQ == null)
        {
            return null;
        }

        var position = unit.transform.position;
        foreach (var airbase in unit.NetworkHQ.GetAirbases())
        {
            if (airbase != null && !airbase.AttachedAirbase && airbase.center != null && Within(airbase, position))
            {
                return airbase;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether an airbase's side has ammo or fuel sources at it: its own buildings, and every unit of its side within its
    /// capture circle, so a label shared by airbases stacked on one field counts their buildings too.
    /// <paramref name="scratch"/> is reused.
    /// </summary>
    public static (bool Ammo, bool Fuel) AtAirbase(Airbase airbase, List<Unit> scratch)
    {
        var ammo = false;
        var fuel = false;
        foreach (var building in airbase.buildings)
        {
            Add(building);
        }

        BattlefieldGrid.GetUnitsInRangeNonAlloc(airbase.center.GlobalPosition(), airbase.GetRadius(), scratch);
        foreach (var unit in scratch)
        {
            if (unit != null && Within(airbase, unit.transform.position))
            {
                Add(unit);
            }
        }

        scratch.Clear();
        return (ammo, fuel);

        void Add(Unit unit)
        {
            if (unit != null && !unit.disabled && unit is not Ship && unit.NetworkHQ == airbase.CurrentHQ)
            {
                var (rearmer, refueler) = Of(unit);
                ammo |= rearmer != null;
                fuel |= refueler;
            }
        }
    }

    private static bool Within(Airbase airbase, UnityEngine.Vector3 position)
    {
        var center = airbase.center.position;
        var radius = airbase.GetRadius();
        return (position.x - center.x) * (position.x - center.x) + (position.z - center.z) * (position.z - center.z) <= radius * radius;
    }

    /// <summary>
    /// The glyph a unit's map icon takes: ammo for a unit that supplies both, since only ammo can run out. Ships keep
    /// their own icon: a carrier's marks its deck, and every warship with a resupply point is a source of both.
    /// </summary>
    public static SupplyKind? MapKind(Unit unit)
    {
        if (unit is Ship)
        {
            return null;
        }

        var (ammo, fuel) = Of(unit);
        return ammo != null ? SupplyKind.Ammo : fuel ? SupplyKind.Fuel : null;
    }
}
