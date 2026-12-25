namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Propulsion;
using Xunit;

/// <summary>
/// What the Flight 15 catch asks of the actuators, checked on the ship as it flies the playable
/// profile in still air: engine order, gimbal allocation, flap pairs and accelerometers.
/// </summary>
public sealed class TowerCatchActuationTests
{
    /// <summary>The chapter's flight, stopped at the first control step that satisfies <paramref name="when"/>.</summary>
    private static Flight15CatchBench FlyUntil(Func<Flight15CatchBench, bool> when)
    {
        var bench = Flight15CatchBench.FromCandidateEntry(Flight15Mission.LoadCatchEstimate(SaturnVAscentFlight.DataDirectory()));
        bench.PhysicalDescent = Flight15CatchBench.Flight15Descent();
        bool reached = false;
        bench.OnControlStep = b => reached |= when(b);
        for (int i = 0; i < 400 * 60 && !reached; i++) bench.Universe.Tick(1.0 / 60.0);
        Assert.True(reached, "the flight never reached the wanted state");
        return bench;
    }

    private static Flight15CatchBench FlyUntilEngines(int count, double seconds) => FlyUntil(b =>
        b.Burn is { } burn && burn.EngineSteps.Count > 0 && burn.EngineSteps[^1].EngineCount == count
        && b.Universe.CurrentTime - b.IgnitionTime - burn.EngineSteps[^1].TimeS >= seconds);

    private static Part Engines(Flight15CatchBench bench) =>
        bench.Ship.Parts.Parts.Single(p => p.Definition.HasVehicleRole("ship_engines"));

    private static bool Burning(EngineInstanceState e) => e.State is EngineLifecycleState.Running or EngineLifecycleState.Ramp;

    private static string[] LitMounts(Part engines) => Enumerable.Range(0, engines.EngineStates.Count)
        .Where(i => Burning(engines.EngineStates[i])).Select(i => engines.Definition.ResolvedEngineCluster!.Engines[i].InstanceId).ToArray();

    [Fact]
    public void StepDownsKeepTheEnginesOfTheSelectionOrder()
    {
        var bench = FlyUntilEngines(1, 0.6);
        var engines = Engines(bench);
        Assert.Equal(["f15-ship-sl-03"], LitMounts(engines));
        // The pins lie on ±Z: the last engine has to lean the ship along the rails, not raise one pin.
        var mount = engines.Definition.ResolvedEngineCluster!.Engines.Single(e => e.InstanceId == "f15-ship-sl-03").Position;
        Assert.True(System.Math.Abs(mount.Z) <= System.Math.Abs(mount.X), $"mount {mount}");
    }

    [Fact]
    public void SelectionOrderIsAPermutationAndTheDefaultIsTheClusterOrder()
    {
        var engines = Engines(Flight15CatchBench.Restore("ignition_60hz"));
        int[] identity = Enumerable.Range(0, engines.EngineStates.Count).ToArray();
        int[] Order() => identity.Select(engines.EngineIndexInSelection).ToArray();
        Assert.Equal(identity, Order());
        string third = engines.Definition.ResolvedEngineCluster!.Engines[2].InstanceId;
        engines.SetEngineSelectionOrder([third]);
        Assert.Equal(2, engines.EngineIndexInSelection(0));
        Assert.Equal(identity, Order().Order());
        Assert.Throws<ArgumentException>(() => engines.SetEngineSelectionOrder(["no-such-mount"]));
        Assert.Throws<ArgumentException>(() => engines.SetEngineSelectionOrder([third, third]));
        engines.SetEngineSelectionOrder([]);
        Assert.Equal(identity, Order());
    }

    [Fact]
    public void TwoOffAxisEnginesGiveOnlyPartOfTheEnvelopeWithoutRoll()
    {
        var bench = FlyUntilEngines(2, 1.0);
        var parts = bench.Ship.Parts;
        double pressure = bench.Ship.GetAmbientPressure(bench.Universe.Bodies.First());
        double envelope = parts.GetDifferentialTVCAngularAccelerationEnvelope(pressure).X * parts.TransverseMomentOfInertia;
        foreach (var axis in new[] { new Vector3d(1.0, 0.0, 0.0), new Vector3d(0.0, 0.0, 1.0) })
        {
            double torque = parts.GetDecoupledGimbalTorque(axis, pressure);
            // Two engines of a centre trio cancel their roll with 5/8 of the push on the nearer one.
            Assert.Equal(0.8, torque / envelope, 0.03);
            // It is the largest one: the allocation reaches the gimbal range there and not before.
            Assert.Equal(1.0, LargestCommand(bench, axis * torque, pressure), 6);
            Assert.Equal(0.5, LargestCommand(bench, axis * (0.5 * torque), pressure), 6);
        }
        double lever = parts.GetGimbalLeverM(pressure);
        Assert.InRange(lever, 5.0, 30.0);
        // Pushing sideways at the gimbals and turning about the centre of mass cancel at I/(m l).
        Assert.InRange(parts.TransverseMomentOfInertia / (bench.Ship.TotalMass * lever), 5.0, 25.0);
    }

    [Fact]
    public void RollShareLeavesTheGimbalsToPitchAndYaw()
    {
        var bench = FlyUntilEngines(2, 1.0);
        var parts = bench.Ship.Parts;
        double pressure = bench.Ship.GetAmbientPressure(bench.Universe.Bodies.First());
        double roll = parts.GetDecoupledGimbalTorque(Vector3d.Up, pressure);
        parts.GimbalRollShare = 1.0;
        Assert.Equal(0.6, LargestCommand(bench, Vector3d.Up * (0.6 * roll), pressure), 6);
        parts.GimbalRollShare = 0.15;
        Assert.Equal(0.15, LargestCommand(bench, Vector3d.Up * (0.6 * roll), pressure), 6);
        Assert.Equal(0.1, LargestCommand(bench, Vector3d.Up * (0.1 * roll), pressure), 6);
        var pitch = new Vector3d(0.5 * parts.GetDecoupledGimbalTorque(Vector3d.Right, pressure), 0.0, 0.0);
        Assert.Equal(0.5, LargestCommand(bench, pitch, pressure), 6);
        Assert.Throws<ArgumentOutOfRangeException>(() => parts.GimbalRollShare = 1.1);
    }

    private static double LargestCommand(Flight15CatchBench bench, Vector3d torque, double pressure)
    {
        bench.Ship.Parts.SolveDifferentialGimbal(torque, pressure);
        return Engines(bench).EngineStates.Where(e => e.GimbalCommandOverride.HasValue && Burning(e))
            .Max(e => System.Math.Max(System.Math.Abs(e.GimbalCommandOverride!.Value.X), System.Math.Abs(e.GimbalCommandOverride.Value.Z)));
    }

    [Fact]
    public void FlapPairsMoveTogetherAndReachTheirStopsInTheFlip()
    {
        // The flip asks for more nose-up moment than the flaps have.
        var bench = FlyUntil(b => b.Burn is { } burn && b.Universe.CurrentTime - b.IgnitionTime > 3.4);
        var flaps = bench.Ship.Parts.GetBodyFlaps();
        var angle = bench.Ship.BodyFlapDeflectionsRad;
        double middle = flaps.Average(f => f.HingeLocal.Y);
        for (int i = 0; i < flaps.Count; i++)
        {
            int twin = Enumerable.Range(0, flaps.Count).Single(j => j != i && (flaps[j].HingeLocal.Y > middle) == (flaps[i].HingeLocal.Y > middle));
            Assert.Equal(angle[twin], angle[i], 9);
            double stop = flaps[i].HingeLocal.Y > middle ? flaps[i].MaxDeflectionRad : flaps[i].MinDeflectionRad;
            Assert.InRange(System.Math.Abs(angle[i] - stop) * MathUtils.RAD_TO_DEG, 0.0, 1.0);
        }
    }

    [Fact]
    public void FlapsStayStowedThroughTheBraking()
    {
        var bench = FlyUntilEngines(2, 1.0);
        Assert.Equal(BodyFlapStow.ForwardExtended, bench.Ship.BodyFlapStow);
        var flaps = bench.Ship.Parts.GetBodyFlaps();
        double middle = flaps.Average(f => f.HingeLocal.Y);
        for (int i = 0; i < flaps.Count; i++)
            Assert.Equal(flaps[i].HingeLocal.Y > middle ? flaps[i].MaxDeflectionRad : flaps[i].MinDeflectionRad,
                bench.Ship.BodyFlapDeflectionsRad[i], 6);
    }

    [Fact]
    public void AccelerometersReadTheForceTheShipFlies()
    {
        // Belly first at 15 km: the aggregate drag map read up to 40 % more than the distributed force.
        var earth = default(CelestialBody);
        var bench = FlyUntil(b => (earth ??= b.Universe.Bodies.First()).GetAltitude(b.Ship.Position) < 15_000.0);
        var before = bench.Ship.CenterOfMassVelocity;
        double time = bench.Universe.CurrentTime;
        var felt = bench.Ship.GetProperAcceleration(earth!);
        bench.Universe.Tick(1.0 / 60.0);
        double dt = bench.Universe.CurrentTime - time;
        var flown = (bench.Ship.CenterOfMassVelocity - before) / dt - earth!.GetGravityAt(bench.Ship.CenterOfMass);
        Assert.InRange((felt - flown).Magnitude / flown.Magnitude, 0.0, 0.03);
    }

    [Fact]
    public void AccelerometersReadTheTowerThatHoldsTheShip()
    {
        var bench = FlyUntil(b => b.Burn is { Phase: TowerCatchBurnPhase.Caught });
        double g = bench.Ship.GetProperAcceleration(bench.Universe.Bodies.First()).Magnitude / EntryLoadTracker.StandardGravity;
        Assert.InRange(g, 0.7, 1.3);
    }

    [Fact]
    public void TheEntryPredictionDoesNotDependOnTheMotionOfTheEarth()
    {
        // The bench holds the Earth still; the game flies it round the Sun at 30 km/s.
        var bench = FlyUntil(b => b.Universe.Bodies.First().GetAltitude(b.Ship.Position) < 45_000.0);
        var (ship, earth, time) = (bench.Ship, bench.Universe.Bodies.First(), bench.Universe.CurrentTime);
        (Vector3d Command, (double Along, double Across) Miss, Vector3d Handoff) Plan()
        {
            var glide = new TowerCatchPhysicalGlide();
            var command = glide.Command(ship, earth, Flight15CatchBench.Flight15Descent(), bench.Definition,
                bench.LastLiftReference, ship.GetCatchTargetPositionAt(time), 0.02);
            return (command, glide.EntryPredictor!.PredictedMissM, glide.EntryPredictor.PredictedHandoff.Velocity);
        }
        var still = Plan();
        var position = new Vector3d(-1.1e11, 3.0e9, 0.9e11);
        var velocity = new Vector3d(-17_000.0, 900.0, -24_500.0);
        earth.Position += position; earth.Velocity += velocity;
        ship.Position += position; ship.Velocity += velocity;
        ship.CatchTargetPositionWorld += position - velocity * (time - ship.CatchTargetEpochSeconds);
        ship.CatchTargetVelocityWorld += velocity;
        var moving = Plan();
        Assert.InRange(System.Math.Abs(moving.Miss.Along - still.Miss.Along), 0.0, 0.1);
        Assert.InRange(System.Math.Abs(moving.Miss.Across - still.Miss.Across), 0.0, 0.1);
        Assert.InRange((moving.Handoff - still.Handoff).Magnitude, 0.0, 0.01);
        Assert.InRange((moving.Command - still.Command).Magnitude, 0.0, 1e-3);
    }

    [Fact]
    public void StillAirKeepsTheSideTheShipComesFrom()
    {
        var bench = FlyUntil(b => b.Burn != null);
        var arms = bench.Ship.CatchTargetRails.ArmAxisWorld;
        var offset = bench.Ship.Position - bench.Ship.CatchTargetPositionWorld;
        var start = Flight15CatchBench.FromCandidateEntry();
        var entry = start.Ship.Position - start.Ship.CatchTargetPositionWorld;
        Assert.Equal(System.Math.Sign(entry.Dot(start.Ship.CatchTargetRails.ArmAxisWorld)), System.Math.Sign(offset.Dot(arms)));
    }
}
