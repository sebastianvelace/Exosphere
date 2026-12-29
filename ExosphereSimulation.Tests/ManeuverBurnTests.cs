namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Xunit.Abstractions;

/// <summary>A planned burn in orbit: when the engine lights, what it delivers, and the same at any warp.</summary>
public sealed class ManeuverBurnTests(ITestOutputHelper output)
{
    private const double NodeSeconds = 600.0;

    [Theory]
    [InlineData("falcon9_block5_standard_2025", 1, 100.0)]
    [InlineData("falcon9_block5_standard_2025", 1, 1_500.0)]
    [InlineData("starship_flight7_block2_2025", 1, 100.0)]
    [InlineData("apollo11_saturn5_as506_1969", 2, 100.0)]
    public void ABurnIsTheSameAtX1AndX10(string variant, int stagings, double deltaV)
    {
        var real = Fly(variant, stagings, deltaV, 1.0);
        var warped = Fly(variant, stagings, deltaV, 10.0);
        foreach (var (name, burn) in new[] { ("x1", real), ("x10", warped) })
            output.WriteLine($"{variant} {name}: node {NodeSeconds} s, {burn.Duration:F2} s long; thrust at "
                + $"{burn.ThrustSeconds:F3} s for {burn.IgnitionSeconds:F3} s planned; {burn.DeltaV:F3} m/s of {deltaV}; "
                + $"apoapsis {burn.ApoapsisKm:F3} km; {burn.TurnPropellantKg:F1} kg of monopropellant to turn a quarter and hold.");
        foreach (var burn in new[] { real, warped })
        {
            Assert.InRange(burn.ThrustSeconds - burn.IgnitionSeconds, -2.0, 2.0);
            Assert.InRange(burn.DeltaV - deltaV, -0.1, 0.1);
        }
        Assert.InRange(warped.DeltaV - real.DeltaV, -0.1, 0.1);
        // 1,500 m/s leave the apoapsis at 9,900 km, where a tenth of a metre per second is over a kilometre.
        if (deltaV <= 100.0) Assert.InRange(warped.ApoapsisKm - real.ApoapsisKm, -0.2, 0.2);
    }

    private readonly record struct Flown(double IgnitionSeconds, double Duration, double ThrustSeconds,
        double DeltaV, double ApoapsisKm, double TurnPropellantKg);

    private static Flown Fly(string variant, int stagings, double deltaV, double warp)
    {
        string data = SaturnVAscentFlight.DataDirectory();
        var universe = Universe.LoadFromDataDirectory(data);
        var earth = universe.GetBody("earth")!;
        var vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(data, "vehicles", variant + ".json"))
            .Build(PartCatalog.LoadFromDirectory(Path.Combine(data, "parts"))).ToVessel(variant, "active");
        for (int i = 0; i < stagings; i++) vessel.Stage();
        double radius = earth.Radius + 250_000.0, speed = Math.Sqrt(earth.GM / radius);
        vessel.IsGroundHeld = false;
        vessel.ReferenceBodyId = earth.Id;
        vessel.Position = earth.Position + Vector3d.Right * radius;
        vessel.Velocity = earth.Velocity + Vector3d.Forward * speed;
        // Nose up: a quarter of a turn from the burn attitude.
        vessel.Orientation = Quaterniond.FromTo(Vector3d.Up, Vector3d.Right);
        universe.AddVessel(vessel);
        universe.ActiveVessel = vessel;

        double angle = NodeSeconds * speed / radius;
        var along = Vector3d.Forward * Math.Cos(angle) - Vector3d.Right * Math.Sin(angle);
        var burn = new ManeuverBurn(NodeSeconds, along * deltaV);
        burn.Plan(vessel, earth);
        universe.PhysicsStepController = new Pilot(burn, vessel, earth);

        universe.TimeScale = warp;
        double thrustAt = double.NaN, monopropellant = Monopropellant(vessel), turned = 0.0;
        for (double shown = 0.0; shown * warp < NodeSeconds + 900.0; shown += SimulationFrameClock.FrameSeconds)
        {
            universe.Tick(SimulationFrameClock.FrameSeconds);
            if (burn.Phase < ManeuverBurnPhase.Burning) turned = monopropellant - Monopropellant(vessel);
            if (double.IsNaN(thrustAt) && vessel.ComputeThrust(earth).Magnitude > 0.5 * vessel.GetMaximumThrust(earth))
                thrustAt = universe.CurrentTime;
        }
        Assert.Equal(ManeuverBurnPhase.Complete, burn.Phase);
        var orbit = OrbitalElements.FromStateVector(vessel.CenterOfMass - earth.Position,
            vessel.CenterOfMassVelocity - earth.Velocity, earth.GM, earth.Id, universe.CurrentTime);
        return new Flown(burn.IgnitionEpoch, burn.DurationSeconds, thrustAt, burn.GainedDeltaVMps, (orbit.Apoapsis - earth.Radius) / 1000.0, turned);
    }

    private static double Monopropellant(Vessel vessel) => vessel.Parts.Parts.Sum(part => part.Monopropellant);

    /// <summary>What the game's autopilot does with a burn.</summary>
    private sealed class Pilot(ManeuverBurn burn, Vessel vessel, CelestialBody earth) : IPhysicsStepController
    {
        public bool RequiresFixedCadence(Universe universe) => burn.Controls(universe.CurrentTime);
        public double NextControlIntervalSeconds(Universe universe) => burn.NextIntervalSeconds;
        public void BeforePhysicsStep(Universe universe, double interval) =>
            burn.Advance(vessel, earth, universe.Bodies, universe.CurrentTime);
    }
}
