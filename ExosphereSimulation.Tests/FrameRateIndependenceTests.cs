namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;

/// <summary>
/// The frame rate is a property of the display: the same ascent, flown by the controller [G] uses on
/// the simulation's control clock, passes through the same states whatever the screen shows.
/// </summary>
public sealed class FrameRateIndependenceTests
{
    private const double FlightSeconds = 300.0;

    [Theory]
    [InlineData("falcon9_block5_standard_2025", "kennedy")]
    [InlineData("newglenn_7x2_public_2026", "cape_canaveral_lc36")]
    public void AnAscentIsTheSameAtEveryFrameRate(string variant, string site)
    {
        var reference = Fly(variant, site, _ => SimulationFrameClock.FrameSeconds);
        Assert.Equal(reference, Fly(variant, site, _ => 1.0 / 30.0));
        Assert.Equal(reference, Fly(variant, site, _ => 1.0 / 144.0));
        // A display that loses frames now and then.
        Assert.Equal(reference, Fly(variant, site, frame => frame % 7 == 0 ? 0.051 : 0.0172));
    }

    [Fact]
    public void ADisplayNear60HertzGetsOneSimulationFrameEachTime()
    {
        var clock = new SimulationFrameClock();
        for (int frame = 0; frame < 100_000; frame++)
            Assert.Equal(1, clock.Advance(SimulationFrameClock.FrameSeconds + (frame % 2 == 0 ? 0.0009 : -0.0009)));
        Assert.Equal(0, clock.Advance(0.0));
        Assert.Equal(0, clock.Advance(double.NaN));
        Assert.Equal(3, clock.Advance(0.05));
    }

    /// <summary>State every simulated minute, for a display whose n-th frame lasts what is given.</summary>
    private static List<(double Epoch, Vector3d Position, Vector3d Velocity, Quaterniond Attitude, double Mass)> Fly(
        string variant, string site, Func<int, double> display)
    {
        string data = SaturnVAscentFlight.DataDirectory();
        var universe = Universe.LoadFromDataDirectory(data);
        var earth = universe.GetBody("earth")!;
        var vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(data, "vehicles", variant + ".json"))
            .Build(PartCatalog.LoadFromDirectory(Path.Combine(data, "parts"))).ToVessel(variant, "active");
        var pad = LaunchSite.LoadFromJson(Path.Combine(data, "launch_sites", site + ".json"));
        vessel.Position = pad.GetPosition(earth, 0.0);
        vessel.Velocity = earth.Velocity + earth.GetSurfaceVelocity(vessel.Position);
        vessel.Orientation = Quaterniond.FromTo(Vector3d.Up, earth.GetGeodeticUp(vessel.Position));
        vessel.ReferenceBodyId = earth.Id;
        vessel.IsGroundHeld = true;
        vessel.GroundNormal = (vessel.Position - earth.Position).Normalized;
        vessel.GroundOffset = pad.Altitude;
        vessel.SASEnabled = false;
        universe.AddVessel(vessel);
        universe.ActiveVessel = vessel;
        universe.PhysicsStepController = new Guidance(vessel, earth, CommercialAscentDefinition.LoadFor(vessel, data)!);

        var clock = new SimulationFrameClock();
        var states = new List<(double, Vector3d, Vector3d, Quaterniond, double)>();
        for (int shown = 0, simulated = 0; ; shown++)
            for (int frame = clock.Advance(display(shown)); frame > 0; frame--)
            {
                universe.Tick(SimulationFrameClock.FrameSeconds);
                if (++simulated % 3600 != 0) continue;
                states.Add((universe.CurrentTime, vessel.Position, vessel.Velocity, vessel.Orientation, vessel.TotalMass));
                if (simulated * SimulationFrameClock.FrameSeconds >= FlightSeconds - 1e-6) return states;
            }
    }

    private sealed class Guidance(Vessel vessel, CelestialBody earth, CommercialAscentDefinition definition)
        : IPhysicsStepController
    {
        private readonly CommercialAscentController _ascent = new(definition, 150_000.0, 143_000.0);
        private double _ignition;

        public bool RequiresFixedCadence(Universe universe) => true;

        public void BeforePhysicsStep(Universe universe, double interval)
        {
            if (vessel.IsGroundHeld || vessel.GetAltitude(earth) < 40.0)
            {
                if (AscentProgram.StepIgnition(vessel, earth, _ignition += interval, out _)) vessel.ReleaseGroundHold();
                return;
            }
            var events = _ascent.Step(vessel, earth, universe.CurrentTime);
            if (events.HasFlag(CommercialAscentEvents.StageSeparation)) universe.AddVessel(vessel.Stage()!);
            if (events.HasFlag(CommercialAscentEvents.FairingRelease))
                foreach (var half in FairingSeparation.Release(vessel, definition.FairingHalfSpeedMps)) universe.AddVessel(half);
        }
    }
}
