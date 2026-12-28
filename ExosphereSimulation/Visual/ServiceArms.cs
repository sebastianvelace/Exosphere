namespace Exosphere.Simulation.Visual;

/// <summary>
/// One arm of the launch umbilical tower. <paramref name="StationIn"/> is the vehicle station of its
/// umbilical in inches; an arm without <paramref name="RetractSeconds"/> is back before T-10 s.
/// </summary>
public readonly record struct ServiceArm(
    int Number, string Umbilical, double StationIn, double SkinRadiusM, double? RetractSeconds = null)
{
    /// <summary>Metres above the F-1 exit plane, the datum of <see cref="SaturnVExterior"/>.</summary>
    public double HeightM => StationIn * 0.0254 + 2.93;
}

/// <summary>
/// The nine service arms of a Saturn V at LC-39 and how they leave it. Render only.
/// The pad countdown starts at T-10 s, so arms 1, 2, 3 and 9 already stand against the tower; arms 4
/// to 8 swing on the lift-off switch of the hold-down arms.
/// Sources and uncertainty: data/provenance/service_arms_2026.json.
/// </summary>
public static class ServiceArms
{
    public const double TipClearanceM = 0.6;
    public const double WidthM = 2.0;
    public const double DepthM = 2.0;

    public static IReadOnlyList<ServiceArm> SaturnV { get; } =
    [
        new(1, "S-IC intertank", 772.0, 5.05),
        new(2, "S-IC forward", 1516.6, 5.05),
        new(3, "S-II aft", 1606.2, 5.05),
        new(4, "S-II intermediate", 1771.0, 5.05, 6.4),
        new(5, "S-II forward", 2506.0, 5.05, 7.4),
        new(6, "S-IVB aft", 2760.0, 3.3, 7.7),
        new(7, "S-IVB forward and instrument unit", 3203.555, 3.3, 8.4),
        new(8, "Service module", 3721.552, 1.955, 9.0),
        new(9, "Command module access", 3797.5, 1.955),
    ];

    /// <summary>
    /// Fraction of the swing done <paramref name="secondsSinceFirstMotion"/> after the hold-downs let
    /// go (negative on the pad): a steady turn that takes a tenth of the time to start and to stop.
    /// </summary>
    public static double SwingFraction(ServiceArm arm, double secondsSinceFirstMotion)
    {
        if (arm.RetractSeconds is not { } duration) return 1.0;
        const double ramp = 0.1;
        double t = System.Math.Clamp(secondsSinceFirstMotion / duration, 0.0, 1.0);
        double rate = 1.0 / (1.0 - ramp);
        if (t < ramp) return 0.5 * rate * t * t / ramp;
        if (t > 1.0 - ramp) return 1.0 - 0.5 * rate * (1.0 - t) * (1.0 - t) / ramp;
        return rate * (t - 0.5 * ramp);
    }
}

/// <summary>
/// Hinge of an arm in the horizontal plane of the pad: <paramref name="DistanceM"/> from the vehicle
/// axis to the tower face and <paramref name="OffsetM"/> to one side of the line between them.
/// Joined to the vehicle the arm points at the axis; back, it lies along the tower face.
/// </summary>
public readonly record struct ServiceArmHinge(double DistanceM, double OffsetM)
{
    private double AxisM => System.Math.Sqrt(DistanceM * DistanceM + OffsetM * OffsetM);

    public double LengthM(ServiceArm arm) => AxisM - arm.SkinRadiusM - ServiceArms.TipClearanceM;

    /// <summary>Whole turn between the two positions, radians.</summary>
    public double SwingRad => 0.5 * System.Math.PI + System.Math.Atan2(System.Math.Abs(OffsetM), DistanceM);

    /// <summary>Distance from the vehicle axis to the nearest edge of the arm.</summary>
    public double AxisGapM(ServiceArm arm, double fraction)
    {
        double angle = fraction * SwingRad;
        double along = AxisM * System.Math.Cos(angle), across = AxisM * System.Math.Sin(angle);
        double past = System.Math.Max(0.0, System.Math.Max(along - LengthM(arm), -along));
        double beside = System.Math.Max(0.0, across - 0.5 * ServiceArms.WidthM);
        return System.Math.Sqrt(past * past + beside * beside);
    }
}
