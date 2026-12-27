using Exosphere.Simulation.Visual;

namespace Exosphere.Simulation.Tests;

public class CapsuleShockTests
{
    [Fact]
    public void StandOff_MatchesTheApollo4Measurement() =>
        Assert.InRange(CapsuleShock.StandOffM(3.91), 0.12, 0.27);

    [Theory]
    [InlineData(2.10)] // Mercury
    [InlineData(2.32)] // Gemini, as drawn
    [InlineData(3.91)] // Apollo
    public void Layer_StaysCloseToTheCapsule(double diameterM)
    {
        Assert.InRange(CapsuleShock.StandOffM(diameterM), 0.1, 0.3);
        for (double along = 0.0; along <= 1.0; along += 0.05)
            Assert.InRange(CapsuleShock.Section(along).Radius, 0.0, 1.2);
    }

    [Fact]
    public void Layer_StartsOnTheAxisAndRunsBackwards()
    {
        Assert.Equal((0.0, 0.0), CapsuleShock.Section(0.0));
        var previous = CapsuleShock.Section(0.0);
        for (double along = 0.05; along <= 1.0; along += 0.05)
        {
            var next = CapsuleShock.Section(along);
            Assert.True(next.Radius >= previous.Radius && next.Behind > previous.Behind);
            previous = next;
        }
    }
}
