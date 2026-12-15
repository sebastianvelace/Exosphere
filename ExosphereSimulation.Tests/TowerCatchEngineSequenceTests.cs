namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Flight;
using Xunit;

/// <summary>
/// The single-burn catch keeps two Raptors between the arms: one off-axis Raptor cannot
/// translate the ship and spins it in roll, so the last engine flies alone only for the final
/// metres onto the pins (Flight 15: about one second), not while the ship still descends above
/// them. Flown from the V3 chapter entry.
/// </summary>
public sealed class TowerCatchEngineSequenceTests
{
    [Fact]
    public void TheLastRaptorFliesAloneOnlyNearThePinsOrOnceTheDescentHasStopped()
    {
        var definition = Flight15Mission.LoadCatchEstimate(SaturnVAscentFlight.DataDirectory());
        Assert.True(definition.SingleEngineMaximumClearanceM > 0.0);
        var bench = Flight15CatchBench.FromCandidateEntry(definition, northShiftM: 1_500);
        bench.PhysicalDescent = Flight15CatchBench.Flight15Descent();
        double clearanceAtStep = double.NaN, verticalSpeedAtStep = double.NaN;
        int engines = 3;
        bench.OnControlStep = b =>
        {
            if (b.Burn == null || b.Burn.EngineSteps.Count == 0) return;
            int now = b.Burn.EngineSteps[^1].EngineCount;
            if (engines == 2 && now == 1 && double.IsNaN(clearanceAtStep))
            {
                var up = b.Ship.CatchTargetUpWorld.Normalized;
                clearanceAtStep = TowerCatchBurn.UprightPinClearanceM(b.Ship, b.Universe.CurrentTime);
                verticalSpeedAtStep = (b.Ship.Velocity - b.Ship.CatchTargetVelocityWorld).Dot(up);
            }
            engines = now;
        };
        bench.Run(400.0);
        Assert.Equal(TowerCatchBurnPhase.Caught, bench.Burn?.Phase);
        Assert.False(double.IsNaN(clearanceAtStep), "never stepped from two engines to one");
        Assert.True(clearanceAtStep <= definition.SingleEngineMaximumClearanceM + 0.5
                || verticalSpeedAtStep >= -0.5 - 0.2,
            $"stepped to one engine {clearanceAtStep:F1} m above the pins while descending at {-verticalSpeedAtStep:F1} m/s");
    }
}
