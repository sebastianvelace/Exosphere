namespace Exosphere.Simulation.Visual;

using SysMath = System.Math;

/// <summary>
/// Flights without a date stand on the pad under a fixed Sun, whatever hour their epoch gives. As they climb
/// the drawn Sun goes over to the simulated one, and stays with it.
/// </summary>
public static class PadDaylight
{
    /// <summary>Clear of the tower.</summary>
    public const double BlendStartM = 150.0;
    /// <summary>The sky overhead is black from here up, so its colour no longer follows the Sun.</summary>
    public const double BlendEndM = 60_000.0;

    /// <summary>Share of the pad's Sun at the highest altitude reached: 1 on the pad, exactly 0 from <see cref="BlendEndM"/>.</summary>
    public static double Share(double altitudeM)
    {
        double t = SysMath.Clamp((altitudeM - BlendStartM) / (BlendEndM - BlendStartM), 0.0, 1.0);
        return 1.0 - t * t * (3.0 - 2.0 * t);
    }

    /// <summary>Elevation of the drawn Sun; its bearing is always that of the simulated Sun.</summary>
    public static double ElevationDegrees(double padElevationDegrees, double simulatedElevationDegrees, double share) =>
        simulatedElevationDegrees + (padElevationDegrees - simulatedElevationDegrees) * share;
}
