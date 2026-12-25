namespace Exosphere.Simulation.Visual;

/// <summary>
/// When a vehicle climbing through the speed of sound wears a cone of condensed vapour. The flow
/// expands behind its shoulder, cools and clouds over, but only in the humid lower atmosphere.
/// Presentation only: limits estimated from launch footage, not a condensation model.
/// </summary>
public static class VaporCone
{
    private const double FormingMach = 0.88, FullMach = 0.97, FadingMach = 1.06, GoneMach = 1.32;
    private const double HumidAltitudeM = 5_000.0, DryAltitudeM = 13_000.0;
    private const double AlignedCosine = 0.97, CrossedCosine = 0.90;

    /// <summary>0 without a cone, 1 at its densest. The cosine is between the hull axis and the airflow.</summary>
    public static double Strength(double mach, double altitudeM, double cosineToFlow)
    {
        if (!double.IsFinite(mach) || !double.IsFinite(altitudeM) || !double.IsFinite(cosineToFlow)) return 0.0;
        return Rise(FormingMach, FullMach, mach) * (1.0 - Rise(FadingMach, GoneMach, mach))
            * (1.0 - Rise(HumidAltitudeM, DryAltitudeM, altitudeM))
            * Rise(CrossedCosine, AlignedCosine, cosineToFlow);
    }

    private static double Rise(double from, double to, double value)
    {
        double t = System.Math.Clamp((value - from) / (to - from), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }
}
