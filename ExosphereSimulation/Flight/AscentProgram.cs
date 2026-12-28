namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;

/// <summary>The open-loop part of the [G] ascent: engine start, pitch-over and throttle bucket.</summary>
public static class AscentProgram
{
    /// <summary>
    /// Engine spool-up: thrust ramps over this many seconds while the hold-downs stay clamped;
    /// the vehicle only releases once it can actually lift its own weight (TWR above 1).
    /// </summary>
    public const double IgnitionSeconds = 3.0;

    /// <summary>Climb over which the pitch program turns from vertical to 5 degrees.</summary>
    public const double DefaultTurnHeightM = 64_000.0;

    /// <summary>
    /// Spools the engines of a clamped vehicle with its nose held up. True once the
    /// hold-downs may open; the caller releases them.
    /// </summary>
    public static bool StepIgnition(Vessel vessel, CelestialBody body, double elapsedSeconds,
        out double thrustToWeight)
    {
        var relative = vessel.Position - body.Position;
        var up = relative.Normalized;
        vessel.Throttle = System.Math.Clamp(elapsedSeconds / IgnitionSeconds, 0.0, 1.0);
        vessel.PitchYawRoll = AttitudeGuidance.ComputeAxisPointingCommand(
            vessel.Orientation, Vector3d.Up, up, vessel.AngularVelocity);
        double radius = relative.Magnitude;
        double gravity = body.GM / (radius * radius);
        thrustToWeight = vessel.ComputeThrust(body).Magnitude
            / System.Math.Max(vessel.TotalMass * gravity, 1.0);
        return vessel.IsGroundHeld
            && HoldDownReleasePolicy.CanRelease(thrustToWeight, vessel.Throttle);
    }

    /// <summary>
    /// Gravity-turn elevation above the local horizon (degrees) as a function of altitude.
    /// Vertical off the pad, then an aggressive pitch-over so horizontal velocity builds early
    /// instead of lofting to a high ballistic apoapsis: about 57 at 10 km, 43 at 20 km, 23 at
    /// 40 km and 5 by 65 km.
    /// </summary>
    /// <param name="altitudeM">Altitude above the reference surface.</param>
    /// <param name="turnHeightM">Climb over which the program turns; a taller one flies a steeper ascent.</param>
    public static double GravityTurnElevationDeg(double altitudeM, double turnHeightM = DefaultTurnHeightM)
    {
        if (altitudeM < 600.0) return 90.0;
        double f = System.Math.Sqrt(System.Math.Clamp((altitudeM - 600.0) / turnHeightM, 0.0, 1.0));
        return System.Math.Clamp(90.0 - 85.0 * f, 5.0, 90.0);
    }

    /// <summary>
    /// The gravity turn with a floor of 8 to 30 degrees while the apoapsis is below its target:
    /// a low-thrust upper stage flattens out first and would stall low without it.
    /// </summary>
    public static double LoftedElevationDeg(double altitudeM, double apoapsisM, double targetApoapsisM,
        double turnHeightM = DefaultTurnHeightM)
    {
        double elevation = GravityTurnElevationDeg(altitudeM, turnHeightM);
        if (apoapsisM < targetApoapsisM)
        {
            double need = System.Math.Clamp((targetApoapsisM - apoapsisM) / 40_000.0, 0.0, 1.0);
            elevation = System.Math.Max(elevation, 8.0 + need * 22.0);
        }
        return elevation;
    }

    /// <summary>Throttle bucket that eases the aerodynamic load through peak dynamic pressure.</summary>
    public static double DynamicPressureThrottle(double dynamicPressurePa) =>
        System.Math.Clamp(1.0 - (dynamicPressurePa - 22_000.0) / 18_000.0 * 0.4, 0.62, 1.0);
}
