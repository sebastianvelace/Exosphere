namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Xunit;

public sealed class TowerCatchTerminalGuidanceTests
{
    [Theory]
    [InlineData(800.0, 90.0)]
    [InlineData(300.0, 40.0)]
    [InlineData(60.0, 15.0)]
    public void GateBrakingReachesTheGateSpeedAtTheGateInTheGateTime(double clearance, double descent)
    {
        var definition = TowerCatchBurnTests.Bench.Definition();
        double gate = definition.TerminalProfileClearanceM;
        double gateSpeed = definition.TargetDescentSpeedMps(gate);
        double deceleration = TowerCatchTerminalGuidance.GateDecelerationMps2(definition, clearance, descent);
        double expectedTime = TowerCatchTerminalGuidance.TimeToGateS(definition, clearance, descent);

        // Integrate the uniform deceleration from the state to the gate.
        double h = clearance, d = descent, t = 0.0;
        const double dt = 1e-4;
        while (h > gate) { d -= deceleration * dt; h -= d * dt; t += dt; }

        Assert.Equal(gateSpeed, d, 1);
        Assert.Equal(expectedTime, t, 2);
    }

    [Fact]
    public void BelowTheGateOrSlowerThanItNoGateBrakingIsAsked()
    {
        var definition = TowerCatchBurnTests.Bench.Definition();
        double gate = definition.TerminalProfileClearanceM;
        Assert.Equal(0.0, TowerCatchTerminalGuidance.GateDecelerationMps2(definition, gate - 1.0, 20.0));
        Assert.Equal(0.0, TowerCatchTerminalGuidance.GateDecelerationMps2(definition, 200.0, 1.0));
        Assert.Equal(0.0, TowerCatchTerminalGuidance.TimeToGateS(definition, gate - 1.0, 20.0));
        Assert.Equal(double.PositiveInfinity, TowerCatchTerminalGuidance.TimeToGateS(definition, 200.0, -50.0));
    }

    [Theory]
    [InlineData(300.0, 68.0)]
    [InlineData(50.0, 20.0)]
    public void StoppingCommandBrakesTheClosingSpeedToRestOverTheCradle(double distance, double closing)
    {
        var offset = new Vector3d(distance, 0.0, 0.0);
        var velocity = new Vector3d(-closing, 0.0, 0.0);
        var command = TowerCatchTerminalGuidance.StoppingCommand(offset, velocity, Vector3d.Zero, 1.0, 0.5);
        // Constant deceleration v²/2d, pointing away from the cradle (against the approach).
        Assert.Equal(closing * closing / (2.0 * distance), command.X, 9);
        Assert.Equal(0.0, command.Y, 12);
        // Flown at that deceleration the ship stops after exactly d.
        double stopTime = closing / command.X;
        Assert.Equal(distance, closing * stopTime - 0.5 * command.X * stopTime * stopTime, 6);
    }

    [Fact]
    public void StoppingCommandDampsTheSpeedAcrossTheLine()
    {
        var command = TowerCatchTerminalGuidance.StoppingCommand(new Vector3d(100.0, 0.0, 0.0),
            new Vector3d(-20.0, 0.0, 4.0), Vector3d.Zero, 1.0, 0.5);
        Assert.Equal(-2.0, command.Z, 12);
    }

    [Fact]
    public void StoppingDecelerationCountsTheWholeSideSpeedEvenPastTheCradle()
    {
        // 47 m short, closing at 26 m/s: 26²/(2·47) = 7.19 m/s², above two Raptors' ~5.8.
        Assert.Equal(26.0 * 26.0 / 94.0,
            TowerCatchTerminalGuidance.StoppingDecelerationMps2(new Vector3d(47, 0, 0), new Vector3d(-26, 0, 0)), 9);
        // Past the cradle and sliding away the need does not vanish: it is at least as large.
        Assert.Equal(26.0 * 26.0 / 94.0,
            TowerCatchTerminalGuidance.StoppingDecelerationMps2(new Vector3d(-47, 0, 0), new Vector3d(-26, 0, 0)), 9);
        // Over the cradle the distance is floored at 1 m.
        Assert.Equal(2.0, TowerCatchTerminalGuidance.StoppingDecelerationMps2(Vector3d.Zero, new Vector3d(0, 0, 2)), 9);
    }

    [Fact]
    public void StoppingCommandLeavesThePlanWhenNotClosingCloseInOrAlreadyBrakingHarder()
    {
        var plan = new Vector3d(-1.0, 0.0, 0.0);
        Assert.Equal(plan, TowerCatchTerminalGuidance.StoppingCommand(new Vector3d(100.0, 0.0, 0.0),
            new Vector3d(5.0, 0.0, 0.0), plan, 1.0, 0.5));
        Assert.Equal(plan, TowerCatchTerminalGuidance.StoppingCommand(new Vector3d(4.0, 0.0, 0.0),
            new Vector3d(-10.0, 0.0, 0.0), plan, 1.0, 0.5));
        var harder = new Vector3d(50.0, 0.0, 0.0);
        Assert.Equal(harder, TowerCatchTerminalGuidance.StoppingCommand(new Vector3d(100.0, 0.0, 0.0),
            new Vector3d(-20.0, 0.0, 0.0), harder, 1.0, 0.5));
    }
}
