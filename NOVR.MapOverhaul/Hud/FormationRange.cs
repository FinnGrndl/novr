using System;
using System.Globalization;
using NoMapOverhaul.MapTools;

namespace NoMapOverhaul.Hud;

internal static class FormationRange
{
    public const float MinNauticalMiles = 0.1f;
    public const float DefaultNauticalMiles = 5f;
    public const float MaxNauticalMiles = 50f;
    public const float UnlimitedNauticalMiles = 51f;
    public const int LastSliderStep = 48;

    public static bool Includes(float rangeMeters, float limitNauticalMiles) =>
        limitNauticalMiles > MaxNauticalMiles || rangeMeters <= limitNauticalMiles * NavFormat.MetersPerNauticalMile;

    public static float NauticalMilesAtStep(int step) => step switch
    {
        <= 9 => (step + 1) / 10f,
        <= 27 => 1f + (step - 9) / 2f,
        < LastSliderStep => 10f + (step - 27) * 2f,
        _ => UnlimitedNauticalMiles,
    };

    public static int SliderStepAt(float nauticalMiles) => nauticalMiles switch
    {
        <= 1f => NearestStep(nauticalMiles * 10f) - 1,
        <= 10f => 9 + NearestStep((nauticalMiles - 1f) * 2f),
        <= MaxNauticalMiles => 27 + NearestStep((nauticalMiles - 10f) / 2f),
        _ => LastSliderStep,
    };

    public static string FormatLimit(float nauticalMiles, DistanceUnit unit)
    {
        if (nauticalMiles > MaxNauticalMiles)
        {
            return "Unlimited";
        }

        var distance = nauticalMiles * NavFormat.MetersPerNauticalMile / NavFormat.MetersPer(unit);
        return distance.ToString("0.##", CultureInfo.InvariantCulture) + " " + NavFormat.Suffix(unit);
    }

    private static int NearestStep(float value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
