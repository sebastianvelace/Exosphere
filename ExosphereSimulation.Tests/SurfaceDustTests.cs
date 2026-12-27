using Exosphere.Simulation.Visual;

namespace Exosphere.Simulation.Tests;

public class SurfaceDustTests
{
    private const double Thrust = SurfaceDust.ReferenceThrustN;

    [Theory] // Lane and Metzger, table 2: extinction is pi/2 times the second moment
    [InlineData(36.6, 0.171, 68.0)]
    [InlineData(21.3, 0.297, 43.5)]
    [InlineData(9.45, 2.55, 12.0)]
    [InlineData(1.83, 8.91, 5.0)]
    public void Dust_IsAsDenseAsInTheApollo12Film(double heightM, double secondMoment, double radiusM)
    {
        var (extinction, radius) = SurfaceDust.Evaluate(Thrust, heightM, 1.0);
        Assert.Equal(System.Math.PI / 2.0 * secondMoment, extinction, 3);
        Assert.Equal(radiusM, radius, 3);
    }

    [Fact] // LM-5 weighed 16,153 lb at touchdown (NASA SP-4029)
    public void Dust_StartsBetweenThirtyAndFiftyMetresUnderEagle()
    {
        double weight = 7_327.0 * 1.622;
        double onset = Enumerable.Range(0, 1000).Select(i => 100.0 - i * 0.1)
            .First(height => SurfaceDust.Evaluate(weight, height, 1.0).ExtinctionPerM > 0.0);
        Assert.InRange(onset, 30.0, 50.0);
    }

    [Fact]
    public void Dust_ThickensOnTheWayDown()
    {
        double[] extinction = new[] { 39.0, 30.0, 20.0, 10.0, 5.0, 2.0 }
            .Select(height => SurfaceDust.Evaluate(Thrust, height, 1.0).ExtinctionPerM).ToArray();
        Assert.Equal(extinction.Order(), extinction);
    }

    [Fact] // same pressure on the ground: four times the thrust at twice the height
    public void Dust_FollowsThePressureOfThePlume()
    {
        var (extinction, radius) = SurfaceDust.Evaluate(Thrust, 12.8, 1.0);
        var (stronger, wider) = SurfaceDust.Evaluate(4.0 * Thrust, 25.6, 1.0);
        Assert.Equal(extinction, stronger, 6);
        Assert.Equal(2.0 * radius, wider, 6);
    }

    [Theory]
    [InlineData(0.0, 5.0, 1.0)]         // engine off
    [InlineData(12_000.0, 5.0, -1.0)]   // firing at the sky
    [InlineData(12_000.0, 20.0, 0.5)]   // braking burn, almost along the ground
    [InlineData(double.NaN, 5.0, 1.0)]
    [InlineData(12_000.0, double.NaN, 1.0)]
    public void NoDust_WithoutAPlumeOnTheGround(double thrustN, double heightM, double cosine) =>
        Assert.Equal(0.0, SurfaceDust.Evaluate(thrustN, heightM, cosine).ExtinctionPerM);
}
