namespace Exosphere.Simulation.Flight;

/// <summary>
/// Traceable event schedule and pitch program for the Freedom 7 reconstruction. The schedule
/// is separate from the Godot adapter so it can be tested and replayed headless.
/// </summary>
public static class MercuryRedstoneFlightProfile
{
    public const string Id = "mercury-redstone3-suborbital";
    public const double MainEngineCutoffSeconds = 142.0;
    public const double SpacecraftSeparationSeconds = 152.5;
    public const double EscapeTowerJettisonSeconds = 142.5;
    public const double TowerJettisonDelaySeconds = EscapeTowerJettisonSeconds - MainEngineCutoffSeconds;
    public const double SeparationDelaySeconds = SpacecraftSeparationSeconds - MainEngineCutoffSeconds;
    public const double RetroAttitudeSeconds = 284.0;
    public const double RetrofireSeconds = 315.0;
    public const double DrogueDeployAltitudeM = 6_705.6;
    public const double MainDeployAltitudeM = 3_048.0;
    public const double HistoricalSplashdownSeconds = 922.0;

    /// <summary>Freedom 7 after separation: 14 degrees nose down on the coast, then the retro attitude at 4:44.</summary>
    public static readonly MercuryFlightPlan Spacecraft = new(
        CoastPitchDegrees: 14.0, RetroAttitudeSeconds, RetrofireSeconds, KeepsRetroPack: false, DrogueDeployAltitudeM);

    /// <summary>Pitch program of the flight: from the pad's vertical at T+24 s to its last angle at T+132 s.</summary>
    public const double PitchProgramStartSeconds = 24.0;
    public const double PitchProgramEndSeconds = 132.0;

    /// <summary>Last angle of the pitch program above the pad's horizon, space-fixed.</summary>
    public const double FinalElevationDegrees = 45.0;

    /// <summary>Commanded elevation above the pad's horizon during the A-7 burn.</summary>
    public static double ElevationDegrees(double elapsedSeconds)
    {
        if (!double.IsFinite(elapsedSeconds))
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
        double fraction = System.Math.Clamp((elapsedSeconds - PitchProgramStartSeconds)
            / (PitchProgramEndSeconds - PitchProgramStartSeconds), 0.0, 1.0);
        return 90.0 - (90.0 - FinalElevationDegrees) * fraction;
    }
}
