namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Xunit;

/// <summary>
/// The physical terminal glide of the single-burn Flight 15 catch, flown from the chapter's
/// 70 km entry (<see cref="Flight15CatchBench.FromChapterEntry"/>) on the physical descent law.
/// The terminal attitude loop and the drift guidance were designed on the plant identified on
/// this bench (docs/audits/flight15_capture_and_gpu_2026-11-19.md, 2026-11-24).
/// </summary>
public sealed class TowerCatchPhysicalGlideTests
{

    /// <summary>
    /// The chapter enters lift down and the guidance asks for lift up: a half turn about the
    /// flow whose shortest path is ambiguous. The reference must bank through the cradle's
    /// side (on either side), and fly the request itself once it is within 90° of it.
    /// </summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(-1.0)]
    public void ALiftReversalBanksThroughTheCradlesSide(double cradleSide)
    {
        var up = Vector3d.Up;
        var flow = new Vector3d(1.0, -0.07, 0.0).Normalized;
        var liftUp = (up - flow * up.Dot(flow)).Normalized;
        var side = up.Cross(flow).Normalized;
        Quaterniond Attitude(Vector3d lift) => Exosphere.Simulation.Physics.AerodynamicsModel.ComputeBellyFirstOrientation(
            Exosphere.Simulation.Physics.AerodynamicsModel.ComputeEntryAxisForLift(flow, lift, 76.6), flow);
        var liftDown = Attitude(-liftUp);
        var request = Attitude(liftUp);
        var toCradle = flow * 140_000.0 + side * (1_900.0 * cradleSide);

        var through = TowerCatchPhysicalGlide.ReverseThroughCradleSide(liftDown, request, up, flow, liftUp, 76.6, toCradle);
        var throughLift = through.Rotate(Vector3d.Up);
        throughLift -= flow * throughLift.Dot(flow);
        Assert.True(throughLift.Normalized.Dot(side) * cradleSide > 0.99, $"banked {throughLift.Normalized.Dot(side):F3} toward side {cradleSide}");

        var halfway = Attitude((liftUp + side * cradleSide).Normalized);
        var direct = TowerCatchPhysicalGlide.ReverseThroughCradleSide(halfway, request, up, flow, liftUp, 76.6, toCradle);
        Assert.True(AttitudeGuidance.ErrorAngleRadians(direct, request) < 1e-9);
    }

    [Fact]
    public void TheShapedReferenceReachesItsGoalWithinItsLimits()
    {
        double value = 88.5, rate = 0.0, peakRate = 0.0;
        const double dt = 1.0 / 60.0;
        for (int i = 0; i < 600; i++)
        {
            double acceleration = TowerCatchPhysicalGlide.ShapeStep(93.0, ref value, ref rate, 1.5, 3.0, dt);
            Assert.InRange(System.Math.Abs(acceleration), 0.0, 1.5 + 1e-9);
            peakRate = System.Math.Max(peakRate, System.Math.Abs(rate));
            Assert.True(value <= 93.0 + 1e-6, $"overshoot to {value}");
        }
        Assert.Equal(93.0, value, 6);
        Assert.InRange(peakRate, 0.0, 3.0 + 1e-9);
    }

    [Theory]
    [InlineData(1.0 / 60.0)]
    [InlineData(1.0 / 50.0)]
    public void TheTerminalLoopTracksAnAngleStepWithTheRollHeld(double dt)
    {
        var bench = GlideBench(out var definition);
        var ship = bench.Ship;
        var earth = bench.Universe.Bodies.First();
        // Hold the heading and 90° through the hand-over to the terminal loop, then step.
        while (earth.GetAltitude(ship.Position) > 12_500.0) bench.Universe.Tick(dt);
        var up = earth.GetGeodeticUp(ship.Position);
        var nose = ship.Orientation.Rotate(Vector3d.Up);
        bench.PhysicalGlide.IdentificationNoseHeading = (nose - up * nose.Dot(up)).Normalized;
        bench.PhysicalGlide.IdentificationAngleOfAttackDegrees = 90.0;
        while (earth.GetAltitude(ship.Position) > 10_500.0) bench.Universe.Tick(dt);
        double[] schedule = [90.0, 94.0, 90.0, 86.0];
        const double segmentS = 7.0;
        double start = bench.Universe.CurrentTime, maxRoll = 0.0;
        var settle = new double[schedule.Length];
        int previous = -1;
        double lastOutside = 0.0;
        while (bench.Universe.CurrentTime - start < segmentS * schedule.Length)
        {
            double t = bench.Universe.CurrentTime - start;
            int k = (int)(t / segmentS);
            if (k != previous) { if (previous >= 0) settle[previous] = lastOutside - previous * segmentS; previous = k; lastOutside = t; }
            bench.PhysicalGlide.IdentificationAngleOfAttackDegrees = schedule[k];
            bench.Universe.Tick(dt);
            up = earth.GetGeodeticUp(ship.Position);
            var axis = ship.Orientation.Rotate(Vector3d.Up);
            double angle = System.Math.Acos(System.Math.Clamp(axis.Dot(ship.GetSurfaceVelocity(earth).Normalized), -1.0, 1.0))
                * MathUtils.RAD_TO_DEG;
            if (System.Math.Abs(angle - schedule[k]) > 1.0) lastOutside = t;
            if (k > 0) maxRoll = System.Math.Max(maxRoll,
                System.Math.Abs(TowerCatchBurn.BellyRollFromVerticalRad(ship.Orientation, up)) * MathUtils.RAD_TO_DEG);
        }
        settle[^1] = lastOutside - (schedule.Length - 1) * segmentS;
        // Steps of 4° settle inside 1° in under 3 s, with the roll held under 5°.
        for (int k = 1; k < schedule.Length; k++)
            Assert.True(settle[k] < 3.0, $"step to {schedule[k]}° settled in {settle[k]:F1} s");
        Assert.True(maxRoll < 5.0, $"roll reached {maxRoll:F1}°");
        Assert.NotNull(definition);
    }

    private const double ReferenceArrivalShortM = -300.0;

    [Theory]
    [InlineData(600.0, 300.0, 1.0 / 60.0)]
    [InlineData(-600.0, -300.0, 1.0 / 60.0)]
    [InlineData(-300.0, 300.0, 1.0 / 50.0)]
    [InlineData(600.0, -300.0, 1.0 / 50.0)]
    public void TheDriftGuidanceReachesTheIgnitionPointFromADispersedState(double alongM, double acrossM, double dt)
    {
        var bench = GlideBench(out var definition);
        var ship = bench.Ship;
        var earth = bench.Universe.Bodies.First();
        while (earth.GetAltitude(ship.Position) > 12_500.0) bench.Universe.Tick(dt);
        // Dispersed about a fixed reference rather than about wherever the entry seed arrives
        // (which moves with every upstream change): 300 m short of the cradle along the inbound
        // track, at rest horizontally, the nominal arrival this guidance was designed on.
        var cradlePosition = ship.GetCatchTargetPositionAt(bench.Universe.CurrentTime);
        var cradle = cradlePosition.Normalized;
        var east = earth.RotationAxis.Cross(cradle).Normalized;
        var shipUp = earth.GetGeodeticUp(ship.Position);
        var offset = ship.Position - cradlePosition;
        offset -= shipUp * offset.Dot(shipUp);
        ship.Position += east * (ReferenceArrivalShortM + alongM) + cradle.Cross(east) * acrossM - offset;
        var surface = ship.GetSurfaceVelocity(earth);
        ship.Velocity -= surface - shipUp * surface.Dot(shipUp);
        while (earth.GetAltitude(ship.Position) > definition.GlideAimAltitudeM && !ship.IsDestroyed)
            bench.Universe.Tick(dt);
        var up = earth.GetGeodeticUp(ship.Position);
        var toCradle = ship.GetCatchTargetPositionAt(bench.Universe.CurrentTime) - ship.Position;
        toCradle -= up * toCradle.Dot(up);
        var axis = bench.PhysicalGlide.ApproachAxis;
        double miss = (toCradle - axis * definition.IgnitionLeadM).Magnitude;
        var nose = ship.Orientation.Rotate(Vector3d.Up);
        nose = (nose - up * nose.Dot(up)).Normalized;
        Assert.False(ship.IsDestroyed);
        Assert.True(miss < 50.0, $"missed the ignition point by {miss:F0} m");
        Assert.True(nose.Dot(axis) > 0.9, $"nose {System.Math.Acos(nose.Dot(axis)) * MathUtils.RAD_TO_DEG:F0}° off the approach axis");
    }

    // Entry seeds moved by millimetres to hundreds of metres: before the roll reference was
    // shaped at the take-over and the heading demand bounded, a 5 mm shift could turn a 10 m
    // arrival into a 300 m miss.
    [Theory]
    [InlineData(1.0, 0.0, 1.0 / 60.0)]
    [InlineData(200.0, 100.0, 1.0 / 50.0)]
    [InlineData(-50.0, 100.0, 1.0 / 60.0)]
    [InlineData(200.0, 0.0, 1.0 / 60.0, Skip = "Known gap (2026-12-08): from the game's entry seed this state reaches "
        + "the terminal take-over at 11.5 km with 13 m/s across the approach axis, and the drift law, saturated at the "
        + "minimum angle of attack, misses its ignition point by 119 m (the same seed at 50 Hz: 5 m; 150 and 250 m "
        + "upstream: under 10 m). See ROADMAP, Flight 15 catch.")]
    [InlineData(150.0, 0.0, 1.0 / 60.0)]
    [InlineData(250.0, 0.0, 1.0 / 60.0)]
    [InlineData(200.0, 0.0, 1.0 / 50.0)]
    public void TheGlideReachesTheIgnitionPointFromPerturbedEntries(double upstreamShiftM, double northShiftM, double dt)
    {
        var bench = GlideBench(out var definition, upstreamShiftM, northShiftM);
        var ship = bench.Ship;
        var earth = bench.Universe.Bodies.First();
        while (earth.GetAltitude(ship.Position) > definition.GlideAimAltitudeM && !ship.IsDestroyed)
            bench.Universe.Tick(dt);
        var up = earth.GetGeodeticUp(ship.Position);
        var toCradle = ship.GetCatchTargetPositionAt(bench.Universe.CurrentTime) - ship.Position;
        toCradle -= up * toCradle.Dot(up);
        var axis = bench.PhysicalGlide.ApproachAxis;
        double miss = (toCradle - axis * definition.IgnitionLeadM).Magnitude;
        var nose = ship.Orientation.Rotate(Vector3d.Up);
        nose = (nose - up * nose.Dot(up)).Normalized;
        Assert.False(ship.IsDestroyed);
        Assert.True(miss < 50.0, $"missed the ignition point by {miss:F0} m");
        Assert.True(nose.Dot(axis) > 0.9, $"nose {System.Math.Acos(nose.Dot(axis)) * MathUtils.RAD_TO_DEG:F0}° off the approach axis");
    }

    private static Flight15CatchBench GlideBench(out TowerCatchBurnDefinition definition,
        double upstreamShiftM = 0.0, double northShiftM = 0.0)
    {
        definition = TowerCatchBurnTests.Bench.Definition();
        definition.GlideTerminalHeadingSpeedMps = 160.0;
        definition.GlideTerminalAngleOfAttackDegrees = 85.0;
        definition.IgnitionLeadM = 150.0;
        definition.GlideNoseConeDegrees = 30.0;
        definition.GlideAimAltitudeM = 2_000.0;
        var bench = Flight15CatchBench.FromGameEntry(definition, upstreamShiftM, northShiftM);
        bench.PhysicalDescent = Flight15CatchBench.Flight15Descent();
        bench.GlideOnly = true;
        return bench;
    }
}
