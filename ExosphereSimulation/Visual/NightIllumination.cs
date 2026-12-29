namespace Exosphere.Simulation.Visual;

using SysMath = System.Math;

/// <summary>
/// Light of the night side of the Earth as shares of direct sunlight, with one gain for all of it: the longer
/// exposure of a night photograph, which the tone mapping cannot span. The gain puts the brightest natural
/// night, a full Moon overhead, at 0.75 % of an overhead Sun, so moonlight, airglow and cities keep their true ratios.
/// </summary>
public static class NightIllumination
{
    // Illuminance of the ground, https://en.wikipedia.org/wiki/Daylight.
    public const double DirectSunLux = 120_000.0;
    public const double FullMoonLux = 0.25;
    public const double MoonlessSkyLux = 0.002;
    /// <summary>
    /// Luminance of a dense city centre from above, where the city map is white (cd/m²). An estimate: streets
    /// at 10 to 20 lux over ground that reflects 15 % give 0.5 to 1.
    /// </summary>
    public const double CityCentreLuminance = 0.7;

    public const double NightGain = 3600.0;
    public const double MoonlessSkyShare = MoonlessSkyLux / DirectSunLux * NightGain;
    /// <summary>City centre against a white surface in direct sunlight.</summary>
    public const double CityCentreShare = CityCentreLuminance * SysMath.PI / DirectSunLux * NightGain;

    /// <summary>
    /// Light of the Earth on the near side of the Moon for the angle Sun–Earth–Moon in radians. The full Earth is
    /// the brightest night of the Moon and takes the share of the full Moon on the Earth; its phase is that of a Lambert sphere.
    /// </summary>
    public static double EarthShare(double phaseAngle) =>
        MoonShare(0.0) * (SysMath.Sin(phaseAngle) + (SysMath.PI - phaseAngle) * SysMath.Cos(phaseAngle)) / SysMath.PI;

    /// <summary>
    /// Light of the Moon overhead for the angle Sun–Moon–Earth: Krisciunas and Schaefer (1991), eq. 20,
    /// https://doi.org/10.1086/132921.
    /// </summary>
    public static double MoonShare(double phaseAngleDegrees)
    {
        double a = SysMath.Abs(phaseAngleDegrees);
        return FullMoonLux / DirectSunLux * NightGain * SysMath.Pow(10.0, -0.4 * (0.026 * a + 4e-9 * a * a * a * a));
    }
}
