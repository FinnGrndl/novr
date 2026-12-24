using System;
using NoMapOverhaul.MapTools.Text;

namespace NoMapOverhaul.MapTools.Circle;

public readonly struct CircleRanges
{
    public CircleRanges(string unitName, float weapon, float detection)
    {
        UnitName = ShortUnitName(unitName);
        Weapon = weapon;
        Detection = detection;
    }

    public string? UnitName { get; }

    internal float Weapon { get; }

    private float Detection { get; }

    // Match the authored outer rim at half the ring rect's width, not the configured range.
    internal static float GradientEdgeRadius(float iconDiameter, float mapUnitsPerMeter) =>
        iconDiameter / (2f * mapUnitsPerMeter);

    internal static string ShortUnitName(string name)
    {
        var fullName = name;
        var classAt = name.IndexOf(" Class ", StringComparison.Ordinal);
        var space = name.IndexOf(' ');
        var lastSpace = name.LastIndexOf(' ');
        if (classAt > 0)
        {
            name = name.Substring(0, classAt);
        }
        else if (name.Length > 3 && name[3] is ' ' or '-' &&
                 (name.StartsWith("HLT", StringComparison.Ordinal) || name.StartsWith("MSV", StringComparison.Ordinal)))
        {
            name = name.Substring(4);
        }
        else if (name == "AeroSentry SPAAG")
        {
            name = "SPAAG";
        }
        else if (lastSpace > 0 && IsDesignation(name.AsSpan(lastSpace + 1), needsNumber: true))
        {
            name = name.Substring(0, lastSpace);
        }
        else if (space > 0 && IsDesignation(name.AsSpan(0, space)))
        {
            var designation = name.AsSpan(0, space);
            var suffix = name.Substring(space + 1);
            name = suffix switch
            {
                "Emplacement" => name,
                "AA" or "AT" or "APC" or "IFV" => ShortVehicleRole(designation, suffix) ?? name,
                _ => suffix
            };
        }

        if (TextTool.IsPlaceable(name) && !IsDesignation(name.AsSpan(), needsNumber: true))
        {
            return name;
        }

        return TextTool.IsPlaceable(fullName) ? fullName : "Unit";
    }

    private static string? ShortVehicleRole(ReadOnlySpan<char> designation, string role)
    {
        if (designation.Length <= 3)
        {
            return null;
        }

        var family = designation.Slice(0, 3);
        if (!family.SequenceEqual("AFV".AsSpan()) && !family.SequenceEqual("LCV".AsSpan()))
        {
            return null;
        }

        foreach (var character in designation.Slice(3))
        {
            if (character is not (>= '0' and <= '9'))
            {
                return null;
            }
        }

        return family.ToString() + " " + role;
    }

    private static bool IsDesignation(ReadOnlySpan<char> token, bool needsNumber = false)
    {
        if (token.IsEmpty || token[0] is not (>= 'A' and <= 'Z'))
        {
            return false;
        }

        var hasNumber = false;
        foreach (var character in token)
        {
            if (character is >= '0' and <= '9')
            {
                hasNumber = true;
            }
            else if (character is not (>= 'A' and <= 'Z' or '-' or '/'))
            {
                return false;
            }
        }

        return !needsNumber || hasNumber;
    }

    internal float? Snap(float radius, bool free)
    {
        if (free)
        {
            return null;
        }

        var weaponGap = Math.Abs(radius - Weapon);
        var detectionGap = Math.Abs(radius - Detection);
        var nearWeapon = Weapon > 0f && weaponGap <= Weapon * 0.1f;
        var nearDetection = Detection > 0f && detectionGap <= Detection * 0.1f;
        return nearWeapon && (!nearDetection || weaponGap <= detectionGap) ? Weapon
            : nearDetection ? Detection : null;
    }
}
