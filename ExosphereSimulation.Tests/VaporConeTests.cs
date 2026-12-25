using Exosphere.Simulation.Visual;

namespace Exosphere.Simulation.Tests;

public class VaporConeTests
{
    [Theory]
    [InlineData(0.0, 0.0)]      // standing on the pad, whatever the planet does underneath
    [InlineData(0.6, 3_000.0)]
    [InlineData(1.6, 11_000.0)]
    [InlineData(1.0, 25_000.0)] // dry air
    public void NoCone_AwayFromHumidTransonicFlight(double mach, double altitudeM) =>
        Assert.Equal(0.0, VaporCone.Strength(mach, altitudeM, 1.0));

    [Fact]
    public void Cone_IsDenseAtTheSpeedOfSoundInHumidAir() =>
        Assert.InRange(VaporCone.Strength(1.0, 5_000.0, 1.0), 0.99, 1.0);

    [Fact]
    public void Cone_NeedsTheHullAlongTheFlow() =>
        Assert.Equal(0.0, VaporCone.Strength(1.0, 5_000.0, 0.3));

    [Theory]
    [InlineData(double.NaN, 0.0, 1.0)]
    [InlineData(1.0, double.PositiveInfinity, 1.0)]
    [InlineData(1.0, 0.0, double.NaN)]
    public void Cone_IsAbsentWithoutAirData(double mach, double altitudeM, double cosine) =>
        Assert.Equal(0.0, VaporCone.Strength(mach, altitudeM, cosine));
}
