namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Xunit.Abstractions;

/// <summary>An idle craft in low orbit with its attitude hold on can be warped, and stays where it points.</summary>
public sealed class AttitudeHoldWarpTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("falcon9_block5_standard_2025")]
    [InlineData("starship_flight7_block2_2025")]
    public void RateDampingHoldsAtX100AsAtX1(string variant)
    {
        var real = Coast(variant, 1.0, SasHoldMode.Stability);
        var warped = Coast(variant, 100.0, SasHoldMode.Stability);
        output.WriteLine($"{variant}, half an hour at 198 km: turned {real.ErrorDeg:F4} deg at x1 and {warped.ErrorDeg:F4} deg at x100; "
            + $"{real.MonopropellantKg:F3} and {warped.MonopropellantKg:F3} kg of thruster propellant; "
            + $"positions {(real.Position - warped.Position).Magnitude:F2} m apart.");
        Assert.InRange(warped.ErrorDeg - real.ErrorDeg, -1.0, 1.0);
        Assert.InRange((real.Position - warped.Position).Magnitude, 0.0, 10.0);
    }

    [Theory]
    [InlineData("falcon9_block5_standard_2025")]
    [InlineData("starship_flight7_block2_2025")]
    public void AProgradeHoldFollowsTheOrbitAtX50AsAtX1(string variant)
    {
        var real = Coast(variant, 1.0, SasHoldMode.Prograde);
        var warped = Coast(variant, 50.0, SasHoldMode.Prograde);
        output.WriteLine($"{variant}: worst prograde error over half an hour {real.ErrorDeg:F3} deg at x1, {warped.ErrorDeg:F3} deg at x50.");
        Assert.InRange(warped.ErrorDeg - real.ErrorDeg, -0.1, 0.1);
    }

    private static (double ErrorDeg, double MonopropellantKg, Vector3d Position) Coast(string variant, double warp, SasHoldMode mode)
    {
        string data = SaturnVAscentFlight.DataDirectory();
        var universe = Universe.LoadFromDataDirectory(data);
        var earth = universe.GetBody("earth")!;
        var vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(data, "vehicles", variant + ".json"))
            .Build(PartCatalog.LoadFromDirectory(Path.Combine(data, "parts"))).ToVessel(variant, "active");
        vessel.Stage();
        double radius = earth.EquatorialRadius + 198_000.0;
        vessel.IsGroundHeld = false;
        vessel.ReferenceBodyId = earth.Id;
        vessel.Position = earth.Position + Vector3d.Right * radius;
        vessel.Velocity = earth.Velocity + Vector3d.Forward * Math.Sqrt(earth.GM / radius);
        vessel.Orientation = Quaterniond.FromTo(Vector3d.Up, Vector3d.Forward);
        vessel.SASEnabled = true;
        universe.AddVessel(vessel);
        universe.ActiveVessel = vessel;
        if (mode != SasHoldMode.Stability) universe.PhysicsStepController = new Hold(vessel, earth, mode);

        double before = Monopropellant(vessel), worst = 0.0;
        var start = vessel.Orientation.Rotate(Vector3d.Up);
        universe.TimeScale = warp;
        double frame = SimulationFrameClock.FrameSeconds;
        for (int frames = (int)Math.Round(1_800.0 / (frame * warp)); frames > 0; frames--)
        {
            Assert.True(universe.IsOrbitalAttitudeControl(vessel));
            universe.Tick(frame);
            var reference = SasHold.Direction(vessel, earth, mode) ?? start;
            worst = Math.Max(worst, Math.Acos(Math.Clamp(vessel.Orientation.Rotate(Vector3d.Up).Dot(reference), -1.0, 1.0)));
        }
        return (worst * 180.0 / Math.PI, before - Monopropellant(vessel), vessel.CenterOfMass - earth.Position);
    }

    private static double Monopropellant(Vessel vessel) => vessel.Parts.Parts.Sum(part => part.Monopropellant);

    private sealed class Hold(Vessel vessel, CelestialBody earth, SasHoldMode mode) : IPhysicsStepController
    {
        public bool RequiresFixedCadence(Universe universe) => true;
        public void BeforePhysicsStep(Universe universe, double interval) =>
            vessel.PitchYawRoll = SasHold.Command(vessel, earth, SasHold.Direction(vessel, earth, mode)!.Value);
    }
}
