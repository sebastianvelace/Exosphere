namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Flight;
using Xunit;

public sealed class LeanTrajectoryPlannerTests
{
    private static readonly LeanLimits Limits = new(0.55, 0.23, 0.19);
    private static readonly LeanWeights Weights = new(4.0, 11.0, 3300.0, 3300.0, 19.0, 0.9, 0.0, 1.7);
    private const double Gravity = 9.8, RestS = 1.6;

    /// <summary>Flies the chain of integrators on successive plans, as the burn does.</summary>
    private static (LeanState End, double PeakLean, double PeakDeflection, double PeakSlew, double Furthest) Fly(LeanState state, double arrivalS,
        double thrustStart, double thrustEnd, double offset = 0.0, double shutdownOffset = 0.0, double shutdownS = double.PositiveInfinity, double settleS = 2.0)
    {
        var planner = new LeanTrajectoryPlanner();
        const double dt = 0.01;
        double u = 0.0, lean = 0.0, deflection = 0.0, slew = 0.0, furthest = state.Position;
        for (int i = 0; i * dt < arrivalS + RestS + settleS; i++)
        {
            double t = i * dt, thrust = thrustStart + (thrustEnd - thrustStart) * System.Math.Min(1.0, t / arrivalS);
            bool shut = t >= shutdownS;
            if (i % 10 == 0)
                u = planner.Plan(state, System.Math.Max(arrivalS + RestS - t, 4.0), System.Math.Max(0.0, arrivalS - t),
                    new LeanDynamics(thrust, thrustEnd, Gravity, 80.0, 12.0, ThrustOffset: shut ? offset + shutdownOffset : offset,
                        ShutdownThrustOffset: shut ? 0.0 : shutdownOffset),
                    Limits with { ReductionS = shut ? double.PositiveInfinity : shutdownS - t }, Weights);
            double a = thrust * (state.Lean + offset + (shut ? shutdownOffset : 0.0));
            state = new(state.Position + dt * state.Velocity + 0.5 * dt * dt * a, state.Velocity + dt * a,
                state.Lean + dt * state.LeanRate, state.LeanRate + dt * state.LeanAcceleration, state.LeanAcceleration + dt * u);
            lean = System.Math.Max(lean, System.Math.Abs(state.Lean));
            deflection = System.Math.Max(deflection, System.Math.Abs(state.LeanAcceleration));
            slew = System.Math.Max(slew, System.Math.Abs(u));
            furthest = System.Math.Max(furthest, state.Position);
        }
        return (state, lean, deflection, slew, furthest);
    }

    [Theory]
    [InlineData(-190.0, 38.0, -0.05, -0.25)]
    [InlineData(-160.0, 33.0, 0.1, 0.0)]
    [InlineData(-130.0, 34.0, -0.2, 0.1)]
    [InlineData(40.0, 5.0, 0.0, 0.0)]
    public void Plan_BringsThrownShipToRestWithinItsLimits(double x, double v, double lean, double rate)
    {
        var (end, peakLean, peakDeflection, peakSlew, _) = Fly(new(x, v, lean, rate, 0.0), 10.0, 18.0, 12.0);
        Assert.InRange(end.Position, -1.2, 1.2);   // The along-arm error the profile accepts.
        Assert.InRange(end.Velocity, -0.5, 0.5);
        Assert.InRange(end.Lean, -0.03, 0.03);
        Assert.True(peakLean <= Limits.Lean * 1.05, $"lean {peakLean:F3}");
        Assert.True(peakDeflection <= Limits.Acceleration * 1.05, $"deflection {peakDeflection:F3}");
        Assert.True(peakSlew <= Limits.AccelerationRate * (1.0 + 1e-9), $"slew {peakSlew:F3}");
    }

    [Fact]
    public void Plan_LeansAgainstAnEngineOffTheAxis()
    {
        // The steady push of the offset engine needs the opposite lean, and no slew once it is there.
        const double offset = 0.04;
        var (end, _, _, _, _) = Fly(new(-20.0, 5.0, 0.0, 0.0, 0.0), 8.0, 14.0, 10.0, offset);
        Assert.InRange(end.Position, -0.5, 0.5);
        Assert.InRange(end.Lean, -offset - 0.01, -offset + 0.01);
        double u = new LeanTrajectoryPlanner().Plan(new(0.0, 0.0, -offset, 0.0, 0.0), 4.0, 0.0,
            new LeanDynamics(10.0, 10.0, Gravity, 0.0, 12.0, ThrustOffset: offset), Limits, Weights);
        Assert.InRange(u, -1e-3, 1e-3);
    }

    [Fact]
    public void Plan_PreparesTheLeanOfTheLastEngineBeforeTheOtherShutsDown()
    {
        var atRest = new LeanState(0.0, 0.0, 0.0, 0.0, 0.0);
        double u = new LeanTrajectoryPlanner().Plan(atRest, 4.0, 0.0,
            new LeanDynamics(10.0, 10.0, Gravity, 5.0, 12.0, ShutdownThrustOffset: 0.05), Limits with { ReductionS = 1.0 }, Weights);
        Assert.True(u < -0.01, $"slew {u:F4}");
        var (end, _, _, _, _) = Fly(atRest, 6.0, 10.0, 10.0, shutdownOffset: 0.05, shutdownS: 3.0);
        Assert.InRange(end.Position, -0.5, 0.5);
        Assert.InRange(end.Lean, -0.06, -0.04);
    }

    [Fact]
    public void Plan_ChangesTheSlewAtTheRateOfTheActuator()
    {
        // At rest nothing is left to do, so only the slew already flown can ask for more of it.
        var dynamics = new LeanDynamics(14.0, 10.0, Gravity, 40.0, 12.0);
        double Slew(double change) => new LeanTrajectoryPlanner().Plan(default, 7.6, 6.0, dynamics,
            Limits with { LastSlew = 0.15, SlewChange = change }, Weights);
        Assert.InRange(Slew(double.PositiveInfinity), -1e-3, 1e-3);
        Assert.InRange(Slew(1.0), 0.01, 0.15);
        Assert.InRange(Slew(0.05), Slew(1.0), 0.15);   // The slower the actuator, the more of it stays.
    }

    [Fact]
    public void Plan_LetsALateShipCloseIntoTheRestWindow()
    {
        // 75 m to go at 17 m/s with 4 s left: it cannot be at rest when the window opens. Asking
        // for full rest from that moment braked it late and carried it 0.7 m past the target.
        var (end, _, _, _, furthest) = Fly(new(-75.0, 17.0, 0.0, 0.0, 0.0), 4.0, 16.0, 12.0, settleS: 5.0);
        Assert.InRange(end.Position, -0.5, 0.5);
        Assert.InRange(end.Velocity, -0.2, 0.2);
        Assert.InRange(furthest, -0.5, 0.4);
    }

    [Theory]
    [InlineData(5.0)]
    [InlineData(200.0)]
    [InlineData(20_000.0)]
    public void Plan_StaysFiniteWhenTheAirOverpowersTheGimbals(double airMoment)
    {
        var state = new LeanState(-150.0, 40.0, 0.4, 0.3, 0.2);
        double u = new LeanTrajectoryPlanner().Plan(state, 8.0, 6.0,
            new LeanDynamics(16.0, 10.0, Gravity, 90.0, 12.0, AirMoment: airMoment, AirForce: 5.0), Limits, Weights);
        Assert.InRange(u, -Limits.AccelerationRate, Limits.AccelerationRate);
    }

    [Fact]
    public void Plan_RejectsImpossibleInputs()
    {
        var planner = new LeanTrajectoryPlanner();
        var dynamics = new LeanDynamics(14.0, 10.0, Gravity, 40.0, 12.0);
        Assert.Throws<ArgumentOutOfRangeException>(() => planner.Plan(default, 0.0, 0.0, dynamics, Limits, Weights));
        Assert.Throws<ArgumentOutOfRangeException>(() => planner.Plan(default, 4.0, 0.0, dynamics, Limits with { Acceleration = 0.0 }, Weights));
        Assert.Throws<ArgumentOutOfRangeException>(() => planner.Plan(default, 4.0, 0.0, dynamics with { DescentSpeed = -1.0 }, Limits, Weights));
    }
}
