namespace Exosphere.Simulation.Systems;

using System.IO;

/// <summary>
/// Cabin volume and consumable loads a vessel's parts declare (<c>life_support</c> in the part JSON).
/// The default value is a craft without a modelled cabin.
/// </summary>
public readonly record struct LifeSupportStores(
    double CabinVolumeM3,
    double OxygenKg,
    double WaterKg,
    double WaterProductionKgPerDay,
    double FoodKg,
    double Co2SorbentKg)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasCabin => CabinVolumeM3 > 0.0;

    /// <summary>
    /// Sum over the attached parts, so a jettisoned service module takes its stores with it.
    /// Stores without a cabin to feed count for nothing.
    /// </summary>
    public static LifeSupportStores Of(Vessel vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        double volume = 0.0, oxygen = 0.0, water = 0.0, production = 0.0, food = 0.0, sorbent = 0.0;
        foreach (var part in vessel.Parts.Parts)
        {
            if (part.Definition.LifeSupport is not { } declared) continue;
            volume += declared.CabinVolumeM3;
            oxygen += declared.OxygenKg;
            water += declared.WaterKg;
            production += declared.WaterProductionKgPerDay;
            food += declared.FoodKg;
            sorbent += declared.Co2SorbentKg;
        }
        return volume > 0.0 ? new(volume, oxygen, water, production, food, sorbent) : default;
    }

    public void Validate()
    {
        foreach (double value in (ReadOnlySpan<double>)
            [CabinVolumeM3, OxygenKg, WaterKg, WaterProductionKgPerDay, FoodKg, Co2SorbentKg])
            if (!double.IsFinite(value) || value < 0.0)
                throw new InvalidDataException("Invalid life-support stores.");
    }
}
