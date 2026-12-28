using Exosphere.Simulation.Math;

namespace Exosphere.Simulation.Tests;

/// <summary>
/// The dusty sky of Mars against an independent backward Monte Carlo of the same dust: spherical
/// exponential atmosphere, black ground, 300 000 paths per direction and colour. The values are
/// radiance over solar irradiance of the orders above the first.
/// </summary>
public sealed class AtmosphereDustScatteringTests
{
    private const double Radius = 3_389_500.0;
    private const double Top = 100_000.0;

    [Theory]
    [InlineData(40.0, 0.0, 50.0, 0.18598, 0.15511, 0.1188)]
    [InlineData(40.0, 0.0, 60.0, 0.06917, 0.04941, 0.02764)]
    [InlineData(40.0, 120.0, 8.0, 0.02533, 0.01235, 0.00549)]
    [InlineData(40.0, 120.0, 30.0, 0.01401, 0.0068, 0.00273)]
    [InlineData(40.0, 90.0, 80.0, 0.01654, 0.0093, 0.00457)]
    [InlineData(40.0, 180.0, 45.0, 0.0089, 0.00423, 0.00171)]
    [InlineData(5.0, 40.0, 5.0, 0.04261, 0.02805, 0.01407)]
    [InlineData(5.0, 120.0, 30.0, 0.00536, 0.00271, 0.00113)]
    [InlineData(1.5, 2.0, 3.0, 0.0735, 0.08726, 0.10565)]
    [InlineData(1.5, 5.0, 3.0, 0.06661, 0.07116, 0.0737)]
    [InlineData(1.5, 10.0, 3.0, 0.05256, 0.04729, 0.0376)]
    [InlineData(1.5, 40.0, 3.0, 0.01909, 0.01119, 0.00551)]
    [InlineData(1.5, 90.0, 3.0, 0.00516, 0.0024, 0.00078)]
    public void TheDustSkyAgreesWithAMonteCarloOfTheSameDust(
        double sunDegrees, double azimuthDegrees, double viewDegrees, double red, double green, double blue)
    {
        double sun = sunDegrees * System.Math.PI / 180.0, view = viewDegrees * System.Math.PI / 180.0;
        double mu = System.Math.Sin(sun) * System.Math.Sin(view) + System.Math.Cos(sun)
            * System.Math.Cos(view) * System.Math.Cos(azimuthDegrees * System.Math.PI / 180.0);
        // Measured limits: within 40 % by day (25 % away from the Sun), and up to 1.8 times too bright
        // in every colour next to a Sun on the horizon, where the plane layer and the eight Sun
        // heights of the table fail most.
        double tolerance = sunDegrees > 10.0 ? 1.4 : 1.8;
        var light = Sky.Value.Sample(30.0, System.Math.Sin(sun), System.Math.Sin(view), mu);
        Assert.True(new[] { light.X / red, light.Y / green, light.Z / blue }
            .All(ratio => ratio > 1.0 / tolerance && ratio < tolerance),
            $"{light.X / red:F2} {light.Y / green:F2} {light.Z / blue:F2}");
    }

    [Fact]
    public void TheGlowOfTheSettingSunIsBlueAndTheRestOfTheSkyRed()
    {
        double sun = System.Math.Sin(1.5 * System.Math.PI / 180.0), view = System.Math.Sin(3.0 * System.Math.PI / 180.0);
        var near = Sky.Value.Sample(30.0, sun, view, System.Math.Cos(3.0 * System.Math.PI / 180.0));
        var away = Sky.Value.Sample(30.0, sun, view, System.Math.Cos(40.0 * System.Math.PI / 180.0));
        Assert.True(near.Z > 1.2 * near.X, $"near the Sun {near}");
        Assert.True(away.X > 1.2 * away.Z, $"away from it {away}");
    }

    /// <summary>The table that the sky shader reads (SkyController).</summary>
    private static readonly Lazy<AtmosphereAngularMultipleScatteringLut> Sky = new(Build);

    private static AtmosphereAngularMultipleScatteringLut Build()
    {
        var optics = AtmosphereModel.Mars().Optics;
        return AtmosphereAngularMultipleScatteringLut.Build(optics,
            AtmosphereMultipleScatteringLut.Build(optics, Radius, Top, 8, 8),
            Radius, Top, 16, 8, 8, 16);
    }
}
