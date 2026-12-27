namespace Exosphere.Simulation.Visual;

/// <summary>
/// Exterior layout of the MA-6 launcher, Atlas 109-D. Render only: the simulated tank stays a 3.0 m
/// cylinder.
///
/// Heights are metres above the booster nozzle exit plane, the datum of the stacked parts. They were
/// read on NASA GPN-2000-000686, a distant view with one scale of 70.25 px/m across the vehicle: the
/// 1.89 m adapter and the 4.9 m boost fairing both give it. The parts put the tank top 1 m lower than
/// the photograph, so heights are fitted between the nacelle lip and the tank top (73.9 px/m).
/// Sources and uncertainty: data/provenance/historical_exteriors_2026.json.
/// </summary>
public static class AtlasExterior
{
    public const double TankRadiusM = 10.0 * 0.3048 * 0.5;
    public const double AdapterRadiusM = 0.945;

    /// <summary>Width over the boost fairing, 16 ft.</summary>
    public const double BoosterWidthM = 16.0 * 0.3048;

    public const double NacelleLipM = 1.00;
    public const double NacelleTopM = 4.87;
    public const double NacelleTopWidthM = 3.74;
    public const double SkirtLipM = 1.49;
    public const double CorrugationBottomM = 3.03;
    public const double TankBottomM = 5.06;

    /// <summary>Joint of the RP-1 and oxygen tanks, where the frost ends.</summary>
    public const double BulkheadM = 9.23;
    public const double ConeBottomM = 16.20;
    public const double TankTopM = 20.35;

    /// <summary>The 109D painted low on the RP-1 tank.</summary>
    public const double SerialM = 6.02;

    /// <summary>Tank outline (radius, height) from the RP-1 tank bottom to the adapter, without the frost.</summary>
    public static IReadOnlyList<(double RadiusM, double HeightM)> TankOutline { get; } =
    [
        (TankRadiusM, TankBottomM), (TankRadiusM, ConeBottomM), (1.42, 17.40), (1.27, 18.43),
        (1.19, 18.88), (1.09, 19.42), (0.98, 19.96), (0.885, TankTopM),
    ];
}
