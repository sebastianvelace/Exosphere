namespace Exosphere.Tests;

using Exosphere.Simulation.Visual;
using Xunit;

public sealed class NightIlluminationTests
{
    [Fact]
    public void UnlitGroundStaysAtOnePercentOfDaylightUnderTheBrightestMoon()
    {
        Assert.InRange(NightIllumination.MoonShare(0.0), 0.0, 0.01);
        // The full Earth lights the Moon no more than that, the new Earth not at all.
        Assert.Equal(NightIllumination.MoonShare(0.0), NightIllumination.EarthShare(0.0), 12);
        Assert.Equal(0.0, NightIllumination.EarthShare(System.Math.PI), 12);
        // New-moon scenes are about 100 times fainter than full moon: Miller et al. (2012), PNAS 109, 15706.
        Assert.InRange(NightIllumination.MoonShare(0.0) / NightIllumination.MoonlessSkyShare, 50.0, 200.0);
    }

    [Fact]
    public void AHalfMoonGivesATenthOfAFullOne()
    {
        // Allen: the quarter Moon is 2.6 to 2.8 magnitudes fainter than the full Moon.
        Assert.InRange(NightIllumination.MoonShare(0.0) / NightIllumination.MoonShare(90.0), 9.0, 13.0);
        Assert.True(NightIllumination.MoonShare(180.0) < 0.1 * NightIllumination.MoonlessSkyShare);
    }

    [Fact]
    public void ACityCentreOutshinesMoonlitLand()
    {
        Assert.InRange(NightIllumination.CityCentreShare / (0.3 * NightIllumination.MoonShare(0.0)), 10.0, 100.0);
    }
}
