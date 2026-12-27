namespace Exosphere.Simulation.Visual;

/// <summary>A painted sector of a stage, in degrees of azimuth.</summary>
public readonly record struct PaintSector(double StartDeg, double EndDeg)
{
    public double WidthDeg => EndDeg - StartDeg;

    public bool Contains(double azimuthDeg)
    {
        double offset = (azimuthDeg - StartDeg) % 360.0;
        return (offset < 0.0 ? offset + 360.0 : offset) <= WidthDeg;
    }
}

/// <summary>
/// Exterior layout of the AS-503 and AS-506 Saturn V, which carried the same paint: where each
/// stage's skin, paint and lettering starts and ends. Render only.
///
/// Heights are metres above the F-1 exit plane, the datum of the stacked parts; a drawing station in
/// inches is station x 0.0254 + 2.93 m. Azimuths are degrees around the vehicle seen from outside,
/// positive to the right, from the umbilical tower side: position axes at 90k, fins at 45 + 90k. The
/// edges were read on NASA GPN-2000-000630 (AS-506 from 210 degrees), MSFC 48230193216 (AS-506 from
/// 79), NASA S68-49405 (AS-503 from 276) and Ap8-KSC-68PC-329 (AS-503 at launch).
/// Sources and uncertainty: data/provenance/historical_exteriors_2026.json.
/// </summary>
public static class SaturnVExterior
{
    /// <summary>S-IC base including fins, 63.0 ft: Saturn V Flight Manual SA-507, figure 1-3.</summary>
    public const double FinSpanM = 63.0 * 0.3048;
    public const double FinTrailingEdgeM = 5.40;
    public const double FinTipTopM = 6.60;
    public const double FinRootTopM = 8.40;

    /// <summary>Outboard F-1 fairings: a cone on each fin azimuth over a bare metal skirt.</summary>
    public const double FairingAxisRadiusM = 4.62;
    public const double FairingApexM = 11.90;
    public const double FairingPaintBottomM = 5.90;
    public const double FairingSkirtBottomM = 4.40;

    /// <summary>Black panels of the S-IC: thrust structure and fuel tank below, forward skirt above.</summary>
    public const double FuelPanelTopM = 18.30;
    public const double ForwardPanelBottomM = 39.00;

    /// <summary>White rings over the two planes where the S-IC/S-II interstage separates.</summary>
    public const double FirstSeparationPlaneM = 42.66;
    public const double SecondSeparationPlaneM = 47.63;

    /// <summary>Black ring around the S-II aft skirt, broken by the propellant line fairings.</summary>
    public const double AftRingBottomM = 48.55;
    public const double AftRingTopM = 49.75;
    public const double LineFairingBottomM = 46.60;
    public const double LineFairingTopM = 53.70;

    public const double ConePanelHeightM = 2.84;
    public const double BlackRingBelowInstrumentUnitM = 1.50;

    /// <summary>
    /// The interstage carries the skin up to the S-IVB separation plane, which the part stack puts
    /// this far above the joint: it comes off with the interstage and leaves the J-2 in view.
    /// </summary>
    public const double SivbSkirtAboveJointM = 0.90;

    public const double StageNameTopM = 63.35;
    public const double StageNameLetterM = 0.71;
    public const double StageNamePitchM = 0.91;
    public const double StageNameWordGapM = 0.60;
    public const double UsaTopM = 17.55;
    public const double UsaLetterM = 1.45;
    public const double UsaPitchM = 2.05;
    public const double FlagTopM = 33.60;
    public const double FlagHeightM = 2.10;
    public const double FlagWidthDeg = 41.0;

    public static IReadOnlyList<double> FinAzimuthsDeg { get; } = [45.0, 135.0, 225.0, 315.0];

    /// <summary>Black panels run from each position axis to the next fin.</summary>
    public static IReadOnlyList<PaintSector> PositionPanels { get; } =
        [new(0.0, 45.0), new(90.0, 135.0), new(180.0, 225.0), new(270.0, 315.0)];

    /// <summary>UNITED STATES stands above the middle of the black panels.</summary>
    public static IReadOnlyList<double> StageNameAzimuthsDeg { get; } = [22.5, 112.5, 202.5, 292.5];

    /// <summary>USA and the flag stand in the middle of the white panels.</summary>
    public static IReadOnlyList<double> UsaAzimuthsDeg { get; } = [67.5, 157.5, 247.5, 337.5];

    public static IReadOnlyList<double> LineFairingAzimuthsDeg { get; } = [5.0, 45.0, 135.0, 155.0, 225.0, 315.0];

    /// <summary>Black quarter panels of the conical S-II/S-IVB interstage, below and above its half height.</summary>
    public static IReadOnlyList<PaintSector> ConePanels(bool upperHalf) =>
        upperHalf ? [new(-90.0, 90.0)] : [new(-90.0, 0.0), new(90.0, 180.0)];

    /// <summary>Height of the lowest S-IVB skin above the bottom of its aft part.</summary>
    public static double SivbSkirtOffsetM(bool interstageAttached) =>
        interstageAttached ? 0.0 : SivbSkirtAboveJointM;

    /// <summary>
    /// Mesh azimuth (radians, x = cos, z = sin) of a paint azimuth: the umbilical side is -X of the
    /// vehicle. The simulator does not set the roll on the pad, so the drawn tower can stand elsewhere.
    /// </summary>
    public static double MeshAngleRad(double azimuthDeg) => (180.0 - azimuthDeg) * System.Math.PI / 180.0;
}
