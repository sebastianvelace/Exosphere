namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Math;
using Xunit.Abstractions;

/// <summary>A craft destroyed in flight falls like any other body instead of stopping in space.</summary>
public sealed class WreckFallTests(ITestOutputHelper output)
{
    private const double Hour = 3_600.0;

    [Theory]
    [InlineData(1.0, 70_000.0)]
    [InlineData(10.0, 70_000.0)]
    [InlineData(1_000.0, 70_000.0)]
    [InlineData(10_000.0, 70_000.0)]
    [InlineData(1.0, 6_000.0)]
    public void AWreckFallsAsFreeFallAndDragSay(double warp, double altitude)
    {
        var (universe, earth, wreck) = Lose(altitude);
        var (control, controlEarth, body) = Lose(altitude);
        var start = wreck.CenterOfMass - earth.Position;
        double worst = 0.0, travelled = 0.0;
        universe.TimeScale = warp;
        // The reference: every body pulls, each where the ephemeris puts it, in steps of 10 ms.
        double time = 0.0;
        var position = body.CenterOfMass;
        var velocity = body.CenterOfMassVelocity;
        bool aloft = true;
        while (universe.CurrentTime < Hour)
        {
            universe.Tick(SimulationFrameClock.FrameSeconds);
            while (aloft && time < universe.CurrentTime - 1e-9)
            {
                double step = Math.Min(0.01, universe.CurrentTime - time);
                velocity += Pull() * (0.5 * step);
                position += velocity * step;
                time += step;
                control.Environment.Ephemeris.PropagateAll(control.Bodies, time);
                velocity += Pull() * (0.5 * step);
                aloft = controlEarth.GetAltitude(position) > 0.0;
            }
            Assert.InRange(earth.GetAltitude(wreck.Position), -0.01, 1e9);
            if (!aloft || wreck.IsSurfaceSettled) break;
            var flown = wreck.CenterOfMass - earth.Position;
            var expected = position - controlEarth.Position;
            travelled = Math.Max(travelled, (expected - start).Magnitude);
            worst = Math.Max(worst, (flown - expected).Magnitude);
        }
        for (int i = 0; i < 100; i++) universe.Tick(SimulationFrameClock.FrameSeconds);

        output.WriteLine($"from {altitude / 1000:F0} km at x{warp}: {travelled / 1000:F1} km flown to the ground in "
            + $"{universe.CurrentTime:F0} s, at most {worst:F1} m from the reference; wreck at {earth.GetAltitude(wreck.Position):F2} m.");
        Assert.True(wreck.IsSurfaceSettled);
        Assert.InRange(earth.GetAltitude(wreck.Position), 0.0, 2.0);
        Assert.InRange(worst, 0.0, 0.01 * travelled);

        Vector3d Pull() => body.ComputeGravityAt(position, control.Bodies)
            + body.ComputeDragAt(position, velocity, body.Orientation, controlEarth) / body.TranslationalMassKg;
    }

    private static (Universe, CelestialBody, Vessel) Lose(double altitude)
    {
        string data = SaturnVAscentFlight.DataDirectory();
        var universe = Universe.LoadFromDataDirectory(data);
        var earth = universe.GetBody("earth")!;
        var vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(data, "vehicles", "falcon9_block5_standard_2025.json"))
            .Build(PartCatalog.LoadFromDirectory(Path.Combine(data, "parts"))).ToVessel("falcon9", "active");
        vessel.IsGroundHeld = false;
        vessel.ReferenceBodyId = earth.Id;
        vessel.Position = earth.GetSurfacePoint(earth.Position + Vector3d.Right * earth.Radius, altitude);
        var climb = Vector3d.Right * Math.Sqrt(0.5) + Vector3d.Forward * Math.Sqrt(0.5);
        vessel.Velocity = earth.Velocity + earth.GetSurfaceVelocity(vessel.Position) + climb * (altitude > 50_000.0 ? 2_000.0 : 250.0);
        vessel.Orientation = Quaterniond.FromTo(Vector3d.Up, climb);
        vessel.IsDestroyed = true;
        vessel.DestructionCause = VesselDestructionCause.StructuralBreakup;
        universe.AddVessel(vessel);
        universe.ActiveVessel = vessel;
        return (universe, earth, vessel);
    }
}
