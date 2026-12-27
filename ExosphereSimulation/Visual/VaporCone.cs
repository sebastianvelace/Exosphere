namespace Exosphere.Simulation.Visual;

using Exosphere.Simulation.Parts;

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

    /// <summary>
    /// Where the cloud starts, above the lowest point of the stack, and the hull diameter there. The air
    /// expands past the shoulder at which the hull has reached its full diameter: the base of the nose
    /// cone, fairing, capsule or flared adapter. On Saturn V it was photographed aft of the transition between
    /// the first and second stages (Apollo 11, KSC-69PC-397). Gemini flares until the foot of its adapter.
    /// </summary>
    public static (double HeightM, double DiameterM) Front(PartGraph parts)
    {
        double full = parts.MaximumDiameter;
        (double Height, double Diameter) front = (0.0, full);
        foreach (var (part, position) in parts.ComputePartLocalPositions())
        {
            double diameter = part.Definition.DiameterM;
            double foot = position.Y - part.Definition.LengthM * 0.5;
            if (part.Definition.HasVehicleRole("sic_sii_interstage")
                || part.Definition.HasVehicleRole("gemini_equipment_adapter")) return (foot, diameter);
            if (diameter > 0.99 * full && foot > front.Height) front = (foot, diameter);
        }
        return front;
    }

    private static double Rise(double from, double to, double value)
    {
        double t = System.Math.Clamp((value - from) / (to - from), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }
}
