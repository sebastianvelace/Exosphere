namespace Exosphere.Simulation.Flight;

/// <summary>
/// Event times (range time, s) that sequence a Saturn V ascent. Each vehicle flies its own:
/// AS-506 burned its S-IC eight seconds longer than AS-503 (heavier payload, more propellant),
/// and flying it on the AS-503 clock threw ~160 t of S-IC propellant away, which the S-IVB
/// then paid for and arrived at TLI dry. Where the flight evaluation gives it, the S-IC burns
/// down to its flown cutoff residual (its OECO was LOX depletion). The S-II separates at its scheduled time or as soon
/// as it burns out (its real cutoff was LOX depletion), whichever comes first, so the stack
/// never coasts and falls between stages.
/// </summary>
public sealed record SaturnVAscentSchedule(
    double SicCenterEngineCutoffSeconds,
    double SicOutboardCutoffSeconds,
    double SicSeparationSeconds,
    double EscapeTowerJettisonSeconds,
    double SiiCenterEngineCutoffSeconds,
    double SiiCutoffSeconds,
    double SiiSeparationSeconds,
    double PitchOverElevationDegrees,
    double SicCutoffResidualKg = 0.0,
    double SiiMixtureShiftSeconds = double.PositiveInfinity,
    double IgnitionRangeTimeSeconds = 0.0,
    double HoldDownReleaseRangeTimeSeconds = 0.0)
{
    /// <summary>
    /// True once the hold-down arms let go: at their flown time after ignition, with the shared
    /// thrust gate met. The F-1s burn some 39 t on the pad first, which the vehicle does not lift.
    /// </summary>
    public bool IsHoldDownReleaseDue(double secondsSinceIgnition, double thrustToWeight, double commandedThrottle) =>
        secondsSinceIgnition >= HoldDownReleaseRangeTimeSeconds - IgnitionRangeTimeSeconds
        && HoldDownReleasePolicy.CanRelease(thrustToWeight, commandedThrottle);

    /// <summary>
    /// S-IC outboard cutoff. With a flown residual (AS-506: LOX-depletion cutoff at 32.0 t
    /// in the tanks) the F-1s burn down to it; otherwise they stop on the clock. A residual
    /// cutoff also reacts to exhausted feed: leftover oxidizer cannot keep a fuel-starved
    /// stage burning. A final guard remains 15 s past the scheduled time.
    /// </summary>
    public bool IsSicCutoff(Vessel vessel, double elapsedSeconds)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        if (SicCutoffResidualKg <= 0.0) return elapsedSeconds >= SicOutboardCutoffSeconds;
        double fuel = 0.0, oxidizer = 0.0;
        foreach (var part in vessel.Parts.Parts)
            if (part.Definition.HasVehicleRole("sic_tank"))
            {
                fuel += part.LiquidFuel + part.HeaderLiquidFuel;
                oxidizer += part.Oxidizer + part.HeaderOxidizer;
            }
        return fuel <= 0.0 || oxidizer <= 0.0
            || SicPropellantKg(vessel) <= SicCutoffResidualKg
            || elapsedSeconds >= SicOutboardCutoffSeconds + 15.0;
    }

    /// <summary>Seconds from S-IC outboard cutoff to S-IC/S-II separation.</summary>
    public double SicSeparationDelaySeconds => SicSeparationSeconds - SicOutboardCutoffSeconds;

    /// <summary>
    /// Sequence around the first separation, Apollo Flight Journal, Apollo 11 launch chapter: the S-II
    /// ullage motors light a fifth of a second before the stages part and the J-2s are started 0.7 s after.
    /// </summary>
    public const double UllageLeadSeconds = 0.2;
    public const double SiiStartDelaySeconds = 0.7;

    /// <summary>End of the vertical rise.</summary>
    public const double PitchOverStartSeconds = 12.0;

    /// <summary>The schedule of the vehicle this stack was built as.</summary>
    public static SaturnVAscentSchedule For(Vessel vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        return vessel.Parts.Parts.Any(part => part.Definition.HasVehicleRole("sivb_tank")
            && part.Definition.Id.EndsWith("as506", StringComparison.Ordinal)) ? As506 : As503;
    }

    /// <summary>Lights the S-II ullage motors on the interstage when they are due.</summary>
    public void FireUllageMotorsWhenDue(Vessel vessel, double secondsSinceSicCutoff)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        if (!(secondsSinceSicCutoff >= SicSeparationDelaySeconds - UllageLeadSeconds)) return;
        foreach (var part in vessel.Parts.Parts)
            if (part.Definition.HasVehicleRole("sic_sii_interstage")) Vessel.StartStageClock(part);
    }

    public static double SicPropellantKg(Vessel vessel) =>
        vessel.Parts.Parts.Where(part => part.Definition.HasVehicleRole("sic_tank"))
            .Sum(part => part.LiquidFuel + part.Oxidizer + part.HeaderPropellantKg.Sum());

    /// <summary>
    /// S-IC pitch-over: vertical rise to T+12 s, then a linear kick to
    /// <see cref="PitchOverElevationDegrees"/> at <see cref="Apollo8FlightProfile.PitchOverEndSeconds"/>;
    /// the zero-AoA gravity turn that follows is calibrated per vehicle to the flown S-IC
    /// cutoff altitude (a stronger S-IC turns flatter on the same kick).
    /// </summary>
    public double PitchOverDegrees(double elapsedSeconds)
    {
        if (!double.IsFinite(elapsedSeconds))
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
        if (elapsedSeconds <= PitchOverStartSeconds) return 90.0;
        double fraction = System.Math.Clamp(
            (elapsedSeconds - PitchOverStartSeconds) / (Apollo8FlightProfile.PitchOverEndSeconds - PitchOverStartSeconds), 0.0, 1.0);
        return 90.0 - (90.0 - PitchOverElevationDegrees) * fraction;
    }

    /// <summary>
    /// Runs the S-II cluster on its clock: the centre engine out after its CECO, and the
    /// propellant-utilization valves stepped to the low mixture ratio where the flight stepped them.
    /// </summary>
    public void OperateSiiEngines(Vessel vessel, double elapsedSeconds)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        foreach (var part in vessel.Parts.Parts)
        {
            if (!part.Definition.HasVehicleRole("sii_engine_cluster")) continue;
            part.SelectEngineCount(SiiEngineCount(elapsedSeconds));
            part.LowMixture = elapsedSeconds >= SiiMixtureShiftSeconds;
        }
    }

    /// <summary>Engines lit on the S-II cluster at this time (five, four after its CECO).</summary>
    public int SiiEngineCount(double elapsedSeconds) => elapsedSeconds >= SiiCenterEngineCutoffSeconds ? 4 : 5;

    /// <summary>True once the S-II is due to separate: on schedule, or burned out early.</summary>
    public bool IsSiiSeparationDue(Vessel vessel, CelestialBody body, double elapsedSeconds)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(body);
        return elapsedSeconds >= SiiSeparationSeconds
            || elapsedSeconds > SicSeparationSeconds + 10.0 && vessel.ComputeThrust(body).Magnitude < 1.0;
    }

    /// <summary>Apollo 8 / AS-503.</summary>
    public static SaturnVAscentSchedule As503 { get; } = new(
        Apollo8FlightProfile.SicCenterEngineCutoffSeconds,
        Apollo8FlightProfile.SicOutboardCutoffSeconds,
        Apollo8FlightProfile.SicSeparationSeconds,
        Apollo8FlightProfile.EscapeTowerJettisonSeconds,
        double.PositiveInfinity,
        Apollo8FlightProfile.SiiCutoffSeconds,
        Apollo8FlightProfile.SiiSeparationSeconds,
        Apollo8FlightProfile.PitchOverElevationDegrees,
        Apollo8FlightProfile.SicCutoffResidualKg,
        Apollo8FlightProfile.SiiMixtureShiftSeconds,
        Apollo8FlightProfile.IgnitionRangeTimeSeconds,
        Apollo8FlightProfile.HoldDownReleaseRangeTimeSeconds);

    /// <summary>Apollo 11 / AS-506.</summary>
    public static SaturnVAscentSchedule As506 { get; } = new(
        Apollo11FlightProfile.SicCenterEngineCutoffSeconds,
        Apollo11FlightProfile.SicOutboardCutoffSeconds,
        Apollo11FlightProfile.SicSeparationSeconds,
        Apollo11FlightProfile.EscapeTowerJettisonSeconds,
        Apollo11FlightProfile.SiiCenterEngineCutoffSeconds,
        Apollo11FlightProfile.SiiCutoffSeconds,
        Apollo11FlightProfile.SiiSeparationSeconds,
        Apollo11FlightProfile.PitchOverElevationDegrees,
        Apollo11FlightProfile.SicCutoffResidualKg,
        Apollo11FlightProfile.SiiMixtureShiftSeconds,
        Apollo11FlightProfile.IgnitionRangeTimeSeconds,
        Apollo11FlightProfile.HoldDownReleaseRangeTimeSeconds);
}
