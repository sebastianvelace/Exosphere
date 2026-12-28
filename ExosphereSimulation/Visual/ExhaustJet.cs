namespace Exosphere.Simulation.Visual;

using Exosphere.Simulation.Propulsion;

/// <summary>
/// Size of an engine's exhaust once it has expanded to the pressure around it, for drawing.
/// One-dimensional isentropic flow; the thrust model does not read it.
/// </summary>
public static class ExhaustJet
{
    /// <summary>Ratio of specific heats of the exhaust. An estimate for hydrocarbon exhaust (1.15 to 1.25).</summary>
    public const double Gamma = 1.2;

    /// <summary>Shock-cell length over beta times the jet diameter: Harper-Bourne and Fisher (1973), in NTRS 20130012974.</summary>
    public const double ShockCellCoefficient = 1.25;

    /// <summary>Below this pressure (Pa) the jet counts as fully expanded: there is no air left to confine it.</summary>
    private const double VacuumPa = 1.0;

    /// <summary>Mach number of the jet after expanding from the chamber to the surrounding pressure.</summary>
    public static double Mach(double chamberPa, double ambientPa) => System.Math.Sqrt(2.0 / (Gamma - 1.0)
        * (System.Math.Pow(System.Math.Max(1.0, chamberPa / System.Math.Max(ambientPa, VacuumPa)), (Gamma - 1.0) / Gamma) - 1.0));

    /// <summary>
    /// Diameter (m) of the fully expanded jet, from the momentum it carries: F = gamma M² p A.
    /// Zero when the engine is off, or when its chamber pressure is unknown and no other is given.
    /// </summary>
    public static double DiameterM(EngineModelDefinition engine, double ambientPa, double throttle, double unknownChamberPa = 0.0)
    {
        double chamber = engine.ChamberPressurePa ?? unknownChamberPa;
        if (chamber <= 0.0 || throttle <= 0.0) return 0.0;
        double mach = Mach(chamber * throttle, ambientPa);
        double thrust = EnginePerformanceEvaluator.Evaluate(engine, ambientPa, throttle).ThrustN;
        return mach <= 1.0 ? 0.0 : System.Math.Sqrt(4.0 * thrust
            / (System.Math.PI * Gamma * mach * mach * System.Math.Max(ambientPa, VacuumPa)));
    }

    /// <summary>Distance (m) between consecutive shock diamonds; the cells of one jet are evenly spaced.</summary>
    public static double ShockCellLengthM(EngineModelDefinition engine, double ambientPa, double throttle)
    {
        double diameter = DiameterM(engine, ambientPa, throttle);
        if (diameter <= 0.0) return 0.0;
        double mach = Mach(engine.ChamberPressurePa!.Value * throttle, ambientPa);
        return ShockCellCoefficient * System.Math.Sqrt(mach * mach - 1.0) * diameter;
    }
}
