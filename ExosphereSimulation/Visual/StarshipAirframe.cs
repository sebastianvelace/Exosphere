namespace Exosphere.Simulation.Visual;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;

/// <summary>
/// Drawn geometry of Starship and Super Heavy, in metres. The ship is measured from the lower
/// edge of its aft skirt and the booster from the exit plane of its outer engines, both up
/// (+Y). Azimuths start at the tiled (−X) side and grow toward +Z. The numbers come from
/// docs/research/starship_aero/data/v3_ship_geometry_photogrammetry.json and
/// v3_booster_geometry_photogrammetry.json; what those files do not measure is registered as an
/// estimate in data/provenance/starship_drawn_geometry_2026.json.
/// </summary>
public static class StarshipAirframe
{
    public const double HullRadiusM = 4.5;

    // ── Ship ──────────────────────────────────────────────────────────────
    public const double ShipHeightM = 52.1;
    public const double NoseBaseM = 38.4;
    public const double NoseLengthM = ShipHeightM - NoseBaseM;
    public const double AftSectionTopM = 7.3;

    /// <summary>Edges of the heat shield, each side of the windward centreline.</summary>
    public const double AftSkirtTileLineDeg = 108.0;
    public const double BarrelTileLineDeg = 105.0;
    public const double NoseTileLineDeg = 128.0;
    /// <summary>Station where the tile edge steps out from the barrel line to the nose line.</summary>
    public const double NoseTileStepM = 39.5;

    /// <summary>
    /// The forward hinge was photographed at 98 ± 5° and is simulated at 90°. This value lies in
    /// the measured band and keeps the drawn hinge within 0.3 m of the simulated one.
    /// </summary>
    public const double ForwardHingeAzimuthDeg = 94.5;

    /// <summary>
    /// Forward flap: hinge on the nose from 43.3 m to 48.6 m, tip edge 2 m long and parallel to the
    /// hull axis at 42.4–44.4 m, 3.7 m from the hinge.
    /// </summary>
    public static readonly StarshipFlap ForwardFlap = new(ForwardHingeAzimuthDeg,
        PivotStationM: 44.88, HingeBottomM: 43.3, HingeBottomRadiusM: 4.0, HingeTopM: 48.6, HingeTopRadiusM: 2.2,
        TipBottom: new(3.40, -2.02), TipTop: new(4.00, -0.10), RootThicknessM: 0.4, TipThicknessM: 0.4);

    /// <summary>
    /// Aft flap: the leading edge leaves the hull at 15.0 m and reaches the tip at 8.6 m. The lower
    /// edge is level with the skirt edge in the Flight 14 ascent photograph.
    /// </summary>
    public static readonly StarshipFlap AftFlap = new(90.0,
        PivotStationM: 9.9, HingeBottomM: 0.3, HingeBottomRadiusM: HullRadiusM, HingeTopM: 15.0, HingeTopRadiusM: HullRadiusM,
        TipBottom: new(3.85, 0.0), TipTop: new(3.85, 8.3), RootThicknessM: 0.7, TipThicknessM: 0.35);

    // Ship engines: circle of the axes, exit plane above the skirt edge and exit radius. One vacuum engine
    // stands on the tiled side and one sea-level engine on the leeward side.
    public const double VacuumEngineRingM = 2.95, VacuumEngineExitM = 0.55, VacuumEngineExitRadiusM = 1.16;
    public const double SeaLevelEngineRingM = 0.85, SeaLevelEngineExitM = 1.55, SeaLevelEngineExitRadiusM = 0.65;

    /// <summary>Outer radius of the ship's skin at a station above the skirt edge.</summary>
    public static double ShipRadiusAt(double stationM) =>
        VehicleVisualPhysics.TangentOgiveRadius((stationM - NoseBaseM) / NoseLengthM, HullRadiusM, NoseLengthM);

    /// <summary>
    /// Station of the drawn skirt edge above the datum of a ship without its booster. The noses
    /// coincide, which is how the simulated flaps and catch pins were placed: the simulated V3
    /// ship is 54.0 m long against the flown 52.1 m, and a separated ship keeps the 3.5 m
    /// hot-stage part below its engines.
    /// </summary>
    public static double SkirtStationM(PartGraph ship)
    {
        foreach (var part in ship.Parts)
            if (part.Definition.HasVehicleRole("command") && ship.TryGetPartLocalPosition(part, out var centre))
                return System.Math.Max(0.0, centre.Y + 0.5 * part.Definition.LengthM - ShipHeightM);
        return 0.0;
    }

    /// <summary>Horizontal unit vector that leaves the hull axis at an azimuth.</summary>
    public static Vector3d Radial(double azimuthDeg)
    {
        double a = azimuthDeg * MathUtils.DEG_TO_RAD;
        return new Vector3d(-System.Math.Cos(a), 0.0, System.Math.Sin(a));
    }

    // ── Super Heavy ───────────────────────────────────────────────────────
    public static readonly SuperHeavyAirframe SuperHeavyV3 = new(
        TopM: 72.3, BarrelTopM: 69.3, FinStationM: 65.35, FinAzimuthsDeg: [0.0, 90.0, 270.0],
        FinReachM: 4.2, FinWidthM: 3.5, FinDepthM: 0.5,
        ChineOuterRadiusM: 5.85, Chines: [(160.0, 36.8), (200.0, 36.8), (59.0, 28.8), (301.0, 28.8)],
        RacewayBottomM: 34.0, RacewayTopM: 68.0);

    /// <summary>
    /// Four fins in two pairs 60° apart under the separate 1.8 m vented ring. The V3 fins are
    /// "50% larger", read as area; the station, the clocking and the chines are estimates.
    /// </summary>
    public static readonly SuperHeavyAirframe SuperHeavyFlight7 = new(
        TopM: 71.0, BarrelTopM: 69.2, FinStationM: 66.5, FinAzimuthsDeg: [60.0, 120.0, 240.0, 300.0],
        FinReachM: 3.43, FinWidthM: 2.86, FinDepthM: 0.4,
        ChineOuterRadiusM: 5.05, Chines: [(45.0, 23.8), (135.0, 23.8), (225.0, 23.8), (315.0, 23.8)],
        RacewayBottomM: 14.3, RacewayTopM: 60.5);
}

/// <summary>Drawn Super Heavy above the exit plane of its outer engines.</summary>
public sealed record SuperHeavyAirframe(double TopM, double BarrelTopM, double FinStationM,
    double[] FinAzimuthsDeg, double FinReachM, double FinWidthM, double FinDepthM,
    double ChineOuterRadiusM, (double AzimuthDeg, double TopM)[] Chines,
    double RacewayBottomM, double RacewayTopM);

/// <summary>
/// One flap planform in its own plane: X from the hinge toward the tip, Y along the hinge from its
/// lower end. <paramref name="PivotStationM"/> is the point of the hinge line where the simulated
/// V3 plate hinges; the drawn blade turns about it.
/// </summary>
public sealed record StarshipFlap(double HingeAzimuthDeg, double PivotStationM,
    double HingeBottomM, double HingeBottomRadiusM, double HingeTopM, double HingeTopRadiusM,
    (double X, double Y) TipBottom, (double X, double Y) TipTop,
    double RootThicknessM, double TipThicknessM)
{
    public double HingeTiltRad =>
        System.Math.Atan2(HingeBottomRadiusM - HingeTopRadiusM, HingeTopM - HingeBottomM);

    public double HingeLengthM => (HingeTopM - HingeBottomM) / System.Math.Cos(HingeTiltRad);

    /// <summary>Distance along the hinge from its lower end to the pivot.</summary>
    public double PivotAlongHingeM => (PivotStationM - HingeBottomM) / System.Math.Cos(HingeTiltRad);

    /// <summary>
    /// Frame of the blade in the ship: the pivot, the hinge line, the direction from hinge to tip
    /// and the normal of the tiled face. The deflection has the sense of
    /// <see cref="Physics.BodyFlapGeometry"/>: 0 lies along the leeward (+X) side, 90° stands out.
    /// </summary>
    public StarshipFlapPose Pose(int side, double deflectionRad)
    {
        var outward = StarshipAirframe.Radial(side * HingeAzimuthDeg);
        double tilt = HingeTiltRad;
        var hinge = Vector3d.Up * System.Math.Cos(tilt) - outward * System.Math.Sin(tilt);
        double radius = HingeBottomRadiusM - (PivotStationM - HingeBottomM) * System.Math.Tan(tilt);
        var leeward = (Vector3d.Right - hinge * Vector3d.Right.Dot(hinge)).Normalized;
        var lateral = leeward.Cross(hinge) * side;
        var span = leeward * System.Math.Cos(deflectionRad) + lateral * System.Math.Sin(deflectionRad);
        return new StarshipFlapPose(Vector3d.Up * PivotStationM + outward * radius,
            hinge, span, span.Cross(hinge) * side);
    }
}

public readonly record struct StarshipFlapPose(Vector3d Pivot, Vector3d Hinge, Vector3d Span, Vector3d TiledNormal);
