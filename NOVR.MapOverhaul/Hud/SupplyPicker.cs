using System;
using System.Collections.Generic;
using System.Numerics;

namespace NoMapOverhaul.Hud;

internal enum SupplyKind
{
    Ammo,
    Fuel,
}

/// <summary>A friendly source in front of the camera at one refresh: its kind, distance, spot on screen and, for ammo, what it holds.</summary>
internal readonly struct SupplyCandidate
{
    public SupplyCandidate(SupplyKind kind, float meters, Vector2 screen, float ammoKg = 0f)
    {
        Kind = kind;
        Meters = meters;
        Screen = screen;
        AmmoKg = ammoKg;
    }

    public SupplyKind Kind { get; }
    public float Meters { get; }

    /// <summary>Where it sits on the HUD, in the HUD canvas's units, which grow with the screen like the tags do.</summary>
    public Vector2 Screen { get; }

    /// <summary>The ammunition it holds by mass (the game's <c>Rearmer.Capacity</c>); unused for fuel.</summary>
    public float AmmoKg { get; }
}

/// <summary>One HUD tag: the nearest source of a bunch and how many sources the bunch holds.</summary>
internal readonly struct SupplyTag
{
    public SupplyTag(int nearest, float ammoKg, float bestAmmoKg, bool shortOfRearm)
    {
        Nearest = nearest;
        AmmoKg = ammoKg;
        BestAmmoKg = bestAmmoKg;
        ShortOfRearm = shortOfRearm;
    }

    /// <summary>Index of the bunch's nearest source in the candidates: the tag sits on it and reads its distance.</summary>
    public int Nearest { get; }

    /// <summary>What the bunch holds in all, the amount the tag shows.</summary>
    public float AmmoKg { get; }

    /// <summary>The most any one source in the bunch holds: a rearm draws from one source, so this decides the "!".</summary>
    public float BestAmmoKg { get; }

    /// <summary>No source in the bunch holds enough for the rearm the aircraft needs now (<see cref="SupplyPicker.ShortOfRearm"/>).</summary>
    public bool ShortOfRearm { get; }
}

/// <summary>
/// Chooses the HUD's supply tags: for each kind, the nearest few within range, with sources bunched together on screen
/// (a line of trucks outside a depot) folded into one tag with their total stock. Each kind is chosen on its own, so a pile of
/// ammo trucks never pushes a fuel truck off the HUD. Unity-free and unit-tested.
/// </summary>
internal static class SupplyPicker
{
    /// <summary>Sources within this many HUD canvas units of a tag's nearest source join its tag instead of getting their own.</summary>
    public const float BunchDistance = 48f;

    public const int DefaultPerKind = 2;
    public const float DefaultRangeKm = 5f;

    /// <summary>
    /// Fills <paramref name="tags"/> with up to <paramref name="perKind"/> tags of each kind, ammo first, each kind
    /// nearest first. A source joins the tag of the nearest source already tagged within <see cref="BunchDistance"/> on
    /// screen, even once the kind's tags are all taken, so every source in a bunch adds to its total. <paramref name="order"/> is
    /// scratch space.
    /// </summary>
    public static void Pick(IReadOnlyList<SupplyCandidate> candidates, float rangeMeters, int perKind, float rearmNeedKg,
        List<SupplyTag> tags, List<int> order)
    {
        tags.Clear();
        for (var kind = SupplyKind.Ammo; kind <= SupplyKind.Fuel; kind++)
        {
            order.Clear();
            for (var i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].Kind == kind && candidates[i].Meters <= rangeMeters)
                {
                    order.Add(i);
                }
            }

            order.Sort((a, b) => candidates[a].Meters != candidates[b].Meters ? candidates[a].Meters.CompareTo(candidates[b].Meters) : a.CompareTo(b));
            var first = tags.Count;
            foreach (var index in order)
            {
                var candidate = candidates[index];
                var joined = false;
                for (var t = first; t < tags.Count; t++)
                {
                    var tag = tags[t];
                    if (Vector2.DistanceSquared(candidates[tag.Nearest].Screen, candidate.Screen) <= BunchDistance * BunchDistance)
                    {
                        var best = MathF.Max(tag.BestAmmoKg, candidate.AmmoKg);
                        tags[t] = new SupplyTag(tag.Nearest, tag.AmmoKg + candidate.AmmoKg, best, kind == SupplyKind.Ammo && ShortOfRearm(best, rearmNeedKg));
                        joined = true;
                        break;
                    }
                }

                if (!joined && tags.Count - first < perKind)
                {
                    tags.Add(new SupplyTag(index, candidate.AmmoKg, candidate.AmmoKg, kind == SupplyKind.Ammo && ShortOfRearm(candidate.AmmoKg, rearmNeedKg)));
                }
            }
        }
    }

    /// <summary>
    /// The mass of ammunition a full rearm of the loadout takes now, by the game's rule (<c>Rearmer.ProcessRearmRequest</c>):
    /// for each station that isn't cargo and whose rounds have mass, the rounds missing from full times the mass of one.
    /// </summary>
    public static float RearmNeedKg(IReadOnlyList<(int Full, int Loaded, float MassPerRound, bool Cargo)> stations)
    {
        var kg = 0f;
        foreach (var (full, loaded, massPerRound, cargo) in stations)
        {
            if (!cargo && massPerRound > 0f && full > loaded)
            {
                kg += (full - loaded) * massPerRound;
            }
        }

        return kg;
    }

    /// <summary>
    /// The source can't cover the rearm: the game fills stations one after another from the source's store and stops a
    /// station short once it runs dry, so a store below the need leaves a station part-filled. A full aircraft needs
    /// nothing and is never short.
    /// </summary>
    public static bool ShortOfRearm(float storeKg, float needKg) => needKg > 0f && storeKg < needKg;
}

/// <summary>A supply tag's text, after its glyph: "1.2nm 840lb !". Unity-free and unit-tested.</summary>
internal static class SupplyText
{
    /// <param name="ammo">What an ammo tag's sources hold, in the game's weight format; null for fuel, which has no amount.</param>
    public static string Line(string distance, string? ammo, bool shortOfRearm)
    {
        var line = distance;
        if (ammo != null)
        {
            line += " " + ammo;
        }

        return shortOfRearm ? line + " !" : line;
    }
}
