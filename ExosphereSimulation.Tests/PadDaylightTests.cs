namespace Exosphere.Tests;

using Exosphere.Simulation.Visual;
using Xunit;

public sealed class PadDaylightTests
{
    [Fact]
    public void ThePadKeepsItsDaylightAndTheSkyAboveIsTheSimulatedOne()
    {
        Assert.Equal(1.0, PadDaylight.Share(0.0));
        Assert.Equal(1.0, PadDaylight.Share(PadDaylight.BlendStartM));
        Assert.Equal(0.0, PadDaylight.Share(PadDaylight.BlendEndM));
        Assert.Equal(0.0, PadDaylight.Share(400_000.0));
        Assert.Equal(28.0, PadDaylight.ElevationDegrees(28.0, -17.0, 1.0));
        Assert.Equal(-17.0, PadDaylight.ElevationDegrees(28.0, -17.0, 0.0));
    }

    [Fact]
    public void TheSunNeverJumpsWhileTheVehicleClimbs()
    {
        double last = 28.0;
        for (double altitude = 0.0; altitude <= 70_000.0; altitude += 100.0)
        {
            double elevation = PadDaylight.ElevationDegrees(28.0, -17.0, PadDaylight.Share(altitude));
            Assert.InRange(last - elevation, 0.0, 0.12);
            last = elevation;
        }
    }
}
