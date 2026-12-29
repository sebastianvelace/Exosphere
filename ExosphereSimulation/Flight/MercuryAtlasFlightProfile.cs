namespace Exosphere.Simulation.Flight;

/// <summary>
/// Published MA-6 event sequence plus the simulator's smooth Atlas guidance program.
/// Event times come from the NASA MA-6 flight report; guidance between those points is
/// explicitly a calibrated reconstruction, not a claim about the original guidance tape.
/// </summary>
public static class MercuryAtlasFlightProfile
{
    public const string Id = "mercury-atlas6-three-orbit";
    public const double BoosterEngineCutoffSeconds = 129.6;
    public const double TowerJettisonSeconds = 153.3;
    public const double SustainerEngineCutoffSeconds = 301.4;
    public const double TailoffCompleteSeconds = 302.0;
    public const double SpacecraftSeparationSeconds = 303.6;
    public const double RetroSequenceSeconds = 16_388.0;
    public const double EntryInterfaceAltitudeM = 100_000.0;
    public const double DrogueDeployAltitudeM = 8_534.4;
    public const double MainDeployAltitudeM = 3_291.84;
    public const double HistoricalSplashdownSeconds = 17_723.0;
    public const double HistoricalOrbitalPeriodSeconds = 5_309.0;
    public const double HistoricalApogeeM = 261_140.0;
    public const double HistoricalPerigeeM = 161_000.0;
    public const double HistoricalInclinationDeg = 32.54;

    /// <summary>Friendship 7 after separation: it held the retro attitude in orbit and kept its pack for the entry.</summary>
    public static readonly MercuryFlightPlan Spacecraft = new(
        CoastPitchDegrees: MercurySpacecraftSequence.RetroPitchDegrees, RetroAttitudeSeconds: 0.0, RetroSequenceSeconds,
        KeepsRetroPack: true, DrogueDeployAltitudeM);

    /// <summary>Spacecraft separation after the sustainer cutoff, 301.4 to 303.6 s on the flight.</summary>
    public const double SeparationDelaySeconds = SpacecraftSeparationSeconds - SustainerEngineCutoffSeconds;

    /// <summary>Speed the posigrade rockets gave the spacecraft at separation: the orbit is reached with it.</summary>
    public const double PosigradeSpeedMps = 3.7;

    /// <summary>The Atlas rolled to its azimuth, then pitched over; the turn then follows the air-relative velocity.</summary>
    public const double PitchOverStartSeconds = 15.0;
    public const double PitchOverEndSeconds = 30.0;

    /// <summary>
    /// Pitch-over that starts the gravity turn: the one that leaves most propellant at the cutoff, in steps
    /// of two degrees. No flown value was fitted.
    /// </summary>
    public const double PitchOverDegrees = 28.0;
}
