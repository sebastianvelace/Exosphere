namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Navigation;

/// <summary>
/// Published Apollo 8 event schedule and bounded guidance reconstruction.
/// Times are range time (s; hold-down release at +0.27 s); distances, velocities and impulses are SI.
/// </summary>
public static class Apollo8FlightProfile
{
    public const string Id = "apollo8-lunar-orbit-return";

    /// <summary>First F-1 ignition and hold-down release, range time (NASA SP-4029, Apollo 8 timeline).</summary>
    public const double IgnitionRangeTimeSeconds = -6.585;
    public const double HoldDownReleaseRangeTimeSeconds = 0.27;
    public const double SicCenterEngineCutoffSeconds = 125.9;
    /// <summary>S-IC propellant at OECO, 46,065 lb LOX + 26,622 lb RP-1 (NASA SP-4029, propellant usage).</summary>
    public const double SicCutoffResidualKg = 32_970.0;
    public const double SicOutboardCutoffSeconds = 153.8;
    public const double SicSeparationSeconds = 154.5;
    public const double SiiIgnitionSeconds = 155.2;
    public const double EscapeTowerJettisonSeconds = 188.6;
    /// <summary>S-II mixture-ratio step at 7 min 23.45 s (Apollo Flight Journal, Apollo 8 launch and ascent).</summary>
    public const double SiiMixtureShiftSeconds = 443.45;
    public const double SiiCutoffSeconds = 524.0;
    public const double SiiSeparationSeconds = 524.9;
    public const double SivbFirstIgnitionSeconds = 525.0;
    public const double SivbFirstCutoffSeconds = 685.0;
    public const double ParkingOrbitInsertionSeconds = 695.0;
    public const double TliIgnitionSeconds = 10_237.1;
    public const double TliCutoffSeconds = 10_555.5;
    public const double CsmSivbSeparationSeconds = 12_059.3;

    /// <summary>The only translunar correction of any size, at 10:59:59 (NASA SP-4029, Apollo 8 timeline).</summary>
    public const double MidcourseIgnitionSeconds = 39_599.2;
    public const double LoiIgnitionSeconds = 248_900.4;
    public const double LoiCutoffSeconds = 249_147.3;
    public const double CircularizationIgnitionSeconds = 264_907.0;
    public const double CircularizationCutoffSeconds = 264_916.2;
    /// <summary>
    /// Coast from the insertion cutoff before the second burn looks for its perilune, two revolutions
    /// after the first: half an hour before the flown ignition.
    /// </summary>
    public const double CircularizationWaitSeconds = CircularizationIgnitionSeconds - LoiCutoffSeconds - 1_800.0;
    public const double TeiIgnitionSeconds = 321_556.6;
    public const double TeiCutoffSeconds = 321_760.3;
    public const double CsmSeparationSeconds = 527_328.0;
    public const double EntryInterfaceSeconds = 528_372.8;
    public const double DrogueDeploySeconds = 528_887.8;
    public const double MainDeploySeconds = 528_938.9;
    public const double SplashdownSeconds = 529_242.0;

    public const double ParkingOrbitAltitudeM = 191_310.0;
    public const double InitialLunarPeriluneAltitudeM = 111_120.0;
    public const double InitialLunarApoluneAltitudeM = 312_062.0;
    public const double CircularLunarOrbitAltitudeM = 111_120.0;
    public const double LoiDeltaVMps = 913.4856;
    public const double CircularizationDeltaVMps = 41.148;
    public const double TeiDeltaVMps = 1_071.9816;
    public const double EntryInterfaceAltitudeM = 121_920.0;
    public const int HistoricalLunarRevolutions = 10;

    /// <summary>Historical TEI cutoff to entry interface (s).</summary>
    public const double TransearthTimeOfFlightSeconds = EntryInterfaceSeconds - TeiCutoffSeconds;

    /// <summary>
    /// The future landing site the flight was aimed to pass over with the Sun 6.74° high, which fixes
    /// the plane of its lunar orbit (NASA SP-4029, Apollo 8 summary; the Sun is there at 82.3 h).
    /// </summary>
    public const double LandingSiteLatitudeDeg = 2.63;
    public const double LandingSiteLongitudeDeg = 34.03;
    public const double LandingSitePassSeconds = 82.3 * 3_600.0;

    /// <summary>Hour and plane of the flown arrival, for a launch at <paramref name="liftoffTime"/>.</summary>
    public static LunarArrivalTarget Arrival(CelestialBody moon, double liftoffTime) => LunarArrivalTarget.For(moon,
        LandingSiteLatitudeDeg, LandingSiteLongitudeDeg, liftoffTime + LandingSitePassSeconds,
        liftoffTime + 0.5 * (LoiIgnitionSeconds + LoiCutoffSeconds));

    /// <summary>
    /// The entry interface of the flight, geodetic, and the recovery point (NASA SP-4029, entry,
    /// splashdown and recovery).
    /// </summary>
    public const double EntryLatitudeDeg = 20.83;
    public const double EntryLongitudeDeg = -179.89;
    public const double EntryFlightPathAngleDeg = -6.50;
    public const double SplashdownLatitudeDeg = 8.10;
    public const double SplashdownLongitudeDeg = -165.00;

    /// <summary>The injection is looked for from this long before the flown one, over one revolution (s).</summary>
    public const double TeiWindowSeconds = 3_600.0;

    /// <summary>Hour, place and steepness of the flown return, for a launch at <paramref name="liftoffTime"/>.</summary>
    public static EarthReturnTarget Return(CelestialBody earth, double liftoffTime) => EarthReturnTarget.For(earth,
        EntryLatitudeDeg, EntryLongitudeDeg, EntryInterfaceAltitudeM, EntryFlightPathAngleDeg, liftoffTime + EntryInterfaceSeconds);

    /// <summary>Longest transearth coast the TEI planner may trade for a smaller burn (s).</summary>
    public const double MaximumTransearthTimeOfFlightSeconds = 1.5 * TransearthTimeOfFlightSeconds;

    /// <summary>
    /// Vacuum-perigee altitude of a lunar-return conic crossing the 121.92 km entry interface
    /// at ~11 km/s and −6.5° flight-path angle (the centre of the Apollo entry corridor).
    /// </summary>
    public const double EntryCorridorVacuumPerigeeAltitudeM = 38_000.0;

    /// <summary>End of the S-IC pitch-over; afterwards the boost flies a zero-AoA gravity turn.</summary>
    public const double PitchOverEndSeconds = 42.0;

    /// <summary>Elevation reached at <see cref="PitchOverEndSeconds"/> (degrees).</summary>
    public const double PitchOverElevationDegrees = 76.0;

    /// <summary>
    /// S-IC pitch-over: vertical rise to T+12 s, then a linear kick to
    /// <see cref="PitchOverElevationDegrees"/>. Simulator calibration for the gravity turn
    /// that follows (S-IC cutoff ~59 km / 2.56 km/s; flight: 67 km / 2.75 km/s).
    /// </summary>
    public static double PitchOverDegrees(double elapsedSeconds)
    {
        if (!double.IsFinite(elapsedSeconds))
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
        if (elapsedSeconds <= 12.0) return 90.0;
        double fraction = System.Math.Clamp(
            (elapsedSeconds - 12.0) / (PitchOverEndSeconds - 12.0), 0.0, 1.0);
        return 90.0 - (90.0 - PitchOverElevationDegrees) * fraction;
    }

    /// <summary>Apollo range-safety launch azimuth limits from LC-39 (degrees from north).</summary>
    public const double MinimumLaunchAzimuthDegrees = 72.0;
    public const double MaximumLaunchAzimuthDegrees = 108.0;

    /// <summary>
    /// Saturn V pointing damping for the live pitch/yaw authority on every stage (ζ ≈ 0.7 at
    /// Kp 2.3, floored at 1.2). With the per-part inertia tensor the S-IC carries roughly 2.3×
    /// the authority the old envelope estimate gave it, so a fixed 1.2 no longer matched its
    /// dynamics. ζ 0.7 is the measured optimum: 0.6 tumbles the disturbed S-IVB separation and
    /// 0.8+ slows tracking enough to cost 4–20 t of TLI propellant.
    /// </summary>
    public static double AscentDampingGain(double pitchYawAuthorityRadPerS2) =>
        System.Math.Max(1.2, AttitudeGuidance.DampingGainFor(
            2.3, pitchYawAuthorityRadPerS2, dampingRatio: 0.7));

    public static double ElevationDegrees(double elapsedSeconds)
    {
        if (!double.IsFinite(elapsedSeconds))
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
        if (elapsedSeconds <= 12.0) return 90.0;
        if (elapsedSeconds <= SicOutboardCutoffSeconds)
            return SmoothStep(90.0, 18.0, 12.0,
                SicOutboardCutoffSeconds, elapsedSeconds);
        if (elapsedSeconds <= 360.0)
            return SmoothStep(18.0, 2.5,
                SicOutboardCutoffSeconds, 360.0, elapsedSeconds);
        return SmoothStep(2.5, -4.0, 360.0,
            SiiCutoffSeconds, elapsedSeconds);
    }

    private static double SmoothStep(
        double startValue,
        double endValue,
        double startTime,
        double endTime,
        double time)
    {
        double fraction = System.Math.Clamp(
            (time - startTime) / (endTime - startTime), 0.0, 1.0);
        double smooth = fraction * fraction * (3.0 - 2.0 * fraction);
        return startValue + (endValue - startValue) * smooth;
    }
}
