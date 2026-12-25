namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Visual;
using Xunit;

public sealed class BroadcastCameraTests
{
    private static BroadcastSituation At(double altitude, double climb = 300.0, double range = 5_000.0,
        double staging = double.PositiveInfinity, bool payload = false) =>
        new(altitude, climb, range, staging, payload);

    [Theory]
    [InlineData(1_900.0)]
    [InlineData(9_000.0)]
    [InlineData(25_000.0)]
    public void TelephotoKeepsTheVehicleTheSameSize(double range)
    {
        const double length = 124.0, fill = 0.35;
        double fov = BroadcastCamera.TelephotoFov(range, length, fill, minimumDegrees: 0.1);
        double frameHeight = 2.0 * range * System.Math.Tan(fov * System.Math.PI / 360.0);
        Assert.Equal(fill, length / frameHeight, 6);
    }

    [Fact]
    public void ApparentLengthForeshortensToTheDiameter()
    {
        Assert.Equal(124.0, BroadcastCamera.ApparentLengthM(124.0, 9.0, 0.0), 9);
        Assert.Equal(9.0, BroadcastCamera.ApparentLengthM(124.0, 9.0, -1.0), 9);
        Assert.Equal(124.0 * System.Math.Sqrt(0.75) + 4.5, BroadcastCamera.ApparentLengthM(124.0, 9.0, 0.5), 9);
        Assert.Equal(124.0, BroadcastCamera.ApparentLengthM(124.0, 9.0, double.NaN), 9);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(0.0)]
    [InlineData(-10.0)]
    [InlineData(double.PositiveInfinity)]
    public void TelephotoFallsBackToTheWideEnd(double range) =>
        Assert.Equal(40.0, BroadcastCamera.TelephotoFov(range, 124.0, 0.35));

    [Theory]
    [InlineData(200.0, BroadcastShot.Chase)]
    [InlineData(1_000.0, BroadcastShot.Ground)]
    [InlineData(3_000.0, BroadcastShot.Onboard)]
    [InlineData(9_000.0, BroadcastShot.Ground)]
    [InlineData(24_000.0, BroadcastShot.Chase)]
    [InlineData(45_000.0, BroadcastShot.Onboard)]
    public void AscentCutsByAltitude(double altitude, BroadcastShot expected) =>
        Assert.Equal(expected, BroadcastCamera.Direct(BroadcastShot.Chase, 60.0, At(altitude)));

    [Fact]
    public void LandingEndsOnTheGroundCamera() =>
        Assert.Equal(BroadcastShot.Ground,
            BroadcastCamera.Direct(BroadcastShot.Chase, 60.0, At(2_000.0, climb: -90.0)));

    [Fact]
    public void AShotIsHeldLongEnoughToRead() =>
        Assert.Equal(BroadcastShot.Ground,
            BroadcastCamera.Direct(BroadcastShot.Ground, 2.0, At(3_000.0)));

    [Theory]
    [InlineData(BroadcastShot.Ground)]
    [InlineData(BroadcastShot.Onboard)]
    public void StagingAndPayloadsTakeTheChaseCameraAtOnce(BroadcastShot current)
    {
        Assert.Equal(BroadcastShot.Chase, BroadcastCamera.Direct(current, 0.5, At(65_000.0, staging: 0.1)));
        Assert.Equal(BroadcastShot.Chase, BroadcastCamera.Direct(current, 0.5, At(280_000.0, payload: true)));
    }

    [Fact]
    public void TheGroundCameraIsLeftWhenTheVehicleIsOutOfItsRange()
    {
        Assert.Equal(BroadcastShot.Chase,
            BroadcastCamera.Direct(BroadcastShot.Ground, 0.5, At(9_000.0, range: 80_000.0)));
        Assert.Equal(BroadcastShot.Chase,
            BroadcastCamera.Direct(BroadcastShot.Chase, 60.0, At(2_000.0, climb: -90.0, range: 900_000.0)));
    }

    [Fact]
    public void OrbitAlternatesBetweenWideAndHull()
    {
        var orbit = At(280_000.0, climb: 0.0, range: 5e6);
        Assert.Equal(BroadcastShot.Chase, BroadcastCamera.Direct(BroadcastShot.Chase, 10.0, orbit));
        Assert.Equal(BroadcastShot.Onboard, BroadcastCamera.Direct(BroadcastShot.Chase, 33.0, orbit));
        Assert.Equal(BroadcastShot.Chase, BroadcastCamera.Direct(BroadcastShot.Onboard, 19.0, orbit));
    }
}
