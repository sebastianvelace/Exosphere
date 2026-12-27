namespace Exosphere.Simulation.Visual;

using Exosphere.Simulation.Parts;

/// <summary>Skin of one tank that frosts over: heights in metres from the centre of the part.</summary>
/// <param name="Oxidizer">Which load of the part keeps it cold: the oxidizer or the fuel.</param>
/// <param name="Coverage">Share of the skin under frost while the tank is full.</param>
/// <param name="ThinTopM">Length below the top over which the frost breaks up into patches.</param>
public readonly record struct FrostSpan(
    bool Oxidizer, double BottomM, double TopM, double Coverage, double ThinTopM)
{
    /// <summary>Top of the frost with the tank filled to <paramref name="fill"/> (0 to 1).</summary>
    public double LevelM(double fill) => BottomM + (TopM - BottomM) * System.Math.Clamp(fill, 0.0, 1.0);
}

/// <summary>
/// Where moist air freezes on the launchers that carry liquid oxygen, methane or hydrogen. Spans come
/// from the bulkheads of each tank; coverage is a visual estimate from launch photographs and is low
/// where the tank is insulated or the paint hides it. RP-1 and storable tanks have none. Render only.
/// Sources: data/provenance/cryogenic_frost_2026.json.
/// </summary>
public static class CryogenicFrost
{
    // Normal boiling point densities (NIST), RP-1 at 15.6 C: they place the bulkhead between two
    // tanks whose position is not published.
    private const double OxygenKgM3 = 1141.0;
    private const double KeroseneKgM3 = 807.0;
    private const double MethaneKgM3 = 422.0;
    private const double HydrogenKgM3 = 70.85;

    // Part bottoms above the datum of AtlasExterior and SaturnVExterior.
    private const double AtlasTankStation = 3.10;
    private const double SicTankStation = 5.80;
    private const double SiiTankStation = 51.00;

    public const double SicOxygenBottomM = 26.02;
    public const double SiiOxygenEquatorM = 49.87;

    public const double BareSteelCoverage = 1.0;
    public const double PaintedTankCoverage = 0.6;
    public const double CompositeOrFoamCoverage = 0.4;
    public const double InternallyInsulatedCoverage = 0.12;

    public static IReadOnlyList<FrostSpan> Spans(PartDefinition part)
    {
        double bottom = -part.LengthM * 0.5, top = part.LengthM * 0.5;
        FrostSpan Oxygen(double datum, double from, double to, double coverage, double thinTop) =>
            new(true, bottom + from - datum, bottom + to - datum, coverage, thinTop);
        if (part.HasVehicleRole("atlas_tank"))
            return [Oxygen(AtlasTankStation, AtlasExterior.BulkheadM, AtlasExterior.TankTopM, BareSteelCoverage, 1.4)];
        if (part.HasVehicleRole("sic_tank"))
            return [Oxygen(SicTankStation, SicOxygenBottomM, SaturnVExterior.ForwardPanelBottomM, BareSteelCoverage, 0.3)];
        if (part.HasVehicleRole("sii_tank"))
            return [Oxygen(SiiTankStation, SaturnVExterior.AftRingBottomM, SiiOxygenEquatorM, CompositeOrFoamCoverage, 0.0)];
        if (part.HasVehicleRole("sivb_tank"))
            return [Aft(HydrogenKgM3, InternallyInsulatedCoverage)];
        return part.Id switch
        {
            "falcon9_first_stage_tank" or "falcon9_second_stage_tank" =>
                [new(true, Bulkhead(part.FuelCapacityLF / KeroseneKgM3, part.FuelCapacityOx / OxygenKgM3), top, PaintedTankCoverage, 0.6)],
            "newglenn_first_stage_tank" =>
                [Aft(MethaneKgM3, CompositeOrFoamCoverage), Forward(MethaneKgM3, CompositeOrFoamCoverage)],
            "newglenn_second_stage_tank" =>
                [Aft(HydrogenKgM3, InternallyInsulatedCoverage), Forward(HydrogenKgM3, InternallyInsulatedCoverage)],
            _ => [],
        };

        double Bulkhead(double aftVolume, double forwardVolume) =>
            bottom + part.LengthM * aftVolume / (aftVolume + forwardVolume);
        double OverOxygen(double fuelDensity) =>
            Bulkhead(part.FuelCapacityOx / OxygenKgM3, part.FuelCapacityLF / fuelDensity);
        FrostSpan Aft(double fuelDensity, double coverage) =>
            new(true, bottom, OverOxygen(fuelDensity), coverage, 0.0);
        FrostSpan Forward(double fuelDensity, double coverage) =>
            new(false, OverOxygen(fuelDensity), top, coverage, 0.0);
    }
}
