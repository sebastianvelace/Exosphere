using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using ExosphereSimulation.Tests;

namespace Exosphere.Simulation.Tests;

/// <summary>Solid motors at the staging of a Saturn V, against data/provenance/separation_motors_2026.json.</summary>
public class SeparationMotorTests
{
    private const double Lbf = 4.4482216152605;
    private static readonly string Data = DataDirectory();
    private static readonly PartCatalog Catalog = PartCatalog.LoadFromDirectory(Path.Combine(Data, "parts"));

    [Theory]
    [InlineData("apollo8_saturn5_as503_1968.json", 8)]
    [InlineData("apollo11_saturn5_as506_1969.json", 4)]
    public void TheirImpulseMovesBothStages(string variant, int ullageMotors)
    {
        var fired = Separate(variant, motors: true);
        var bare = Separate(variant, motors: false);

        double ullage = ullageMotors * 22_700.0 * Lbf * 3.7 * System.Math.Cos(10.0 * MathUtils.DEG_TO_RAD);
        double retro = -8 * 88_600.0 * Lbf * 0.666;
        Assert.InRange((fired.UpperSpeed - bare.UpperSpeed) * fired.UpperMass / ullage, 0.99, 1.01);
        Assert.InRange((fired.LowerSpeed - bare.LowerSpeed) * fired.LowerMass / retro, 0.99, 1.01);
        Assert.False(fired.Burning);
    }

    [Fact] // Apollo Flight Journal: 0.5 s, 0.7 s and 1.4 s after the cutoff, and 30 s after the first separation
    public void As506PartsItsStagesInThePublishedSequence()
    {
        Vessel? flown = null;
        double cutoff = double.NaN, ullage = double.NaN, separation = double.NaN, start = double.NaN, ring = double.NaN;
        SaturnVAscentFlight.Fly(variantFile: "apollo11_saturn5_as506_1969.json", untilElapsedSeconds: 200.0,
            afterTick: (vessel, elapsed, _) =>
            {
                flown = vessel;
                var interstage = vessel.Parts.Parts.FirstOrDefault(p => p.Definition.HasVehicleRole("sic_sii_interstage"));
                bool sic = vessel.Parts.Parts.Any(p => p.Definition.HasVehicleRole("sic_tank"));
                void Mark(ref double time, bool now) { if (now && double.IsNaN(time)) time = elapsed; }
                Mark(ref cutoff, elapsed > 100.0 && vessel.Throttle == 0.0);
                Mark(ref ullage, interstage?.StageClockS != null);
                Mark(ref separation, !sic);
                Mark(ref start, !sic && vessel.Throttle > 0.0);
                Mark(ref ring, !sic && interstage == null);
            });
        Assert.DoesNotContain(flown!.Parts.Parts, p => p.StageClockS != null);
        Assert.InRange(ullage - cutoff, 0.3, 0.7);
        Assert.InRange(separation - cutoff, 0.5, 0.9);
        Assert.InRange(start - cutoff, 1.2, 1.6);
        Assert.InRange(ring - separation, 29.5, 30.5);
        // The S-IC burns down to its flown residual about 2 s after the flown 161.63 s, and all moves with it.
        Assert.InRange(cutoff, 161.63, 161.63 + 2.5);
    }

    private static (double UpperSpeed, double LowerSpeed, double UpperMass, double LowerMass, bool Burning) Separate(
        string variant, bool motors)
    {
        var universe = Universe.LoadFromDataDirectory(Data);
        var earth = universe.GetBody("earth")!;
        var vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(Data, "vehicles", variant))
            .Build(Catalog).ToVessel("Saturn V", "saturn-v");
        double radius = earth.Radius + 600_000.0;
        vessel.Position = earth.Position + new Vector3d(radius, 0.0, 0.0);
        vessel.Velocity = earth.Velocity + new Vector3d(0.0, 0.0, System.Math.Sqrt(earth.GM / radius));
        vessel.ReferenceBodyId = earth.Id;
        vessel.SASEnabled = false;
        universe.AddVessel(vessel);
        universe.ActiveVessel = vessel;
        universe.Tick(0.02);
        var axis = vessel.Orientation.Rotate(Vector3d.Up);
        var spent = vessel.Stage()!;
        universe.AddVessel(spent);
        if (!motors)
            foreach (var part in vessel.Parts.Parts.Concat(spent.Parts.Parts)) part.StageClockS = null;
        for (int i = 0; i < 220; i++) universe.Tick(0.02);
        return (vessel.Velocity.Dot(axis), spent.Velocity.Dot(axis), vessel.TotalMass, spent.TotalMass,
            vessel.Parts.Parts.Concat(spent.Parts.Parts).Any(p => p.SeparationMotorsBurning));
    }

    private static string DataDirectory()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "data", "parts"))) root = root.Parent;
        return Path.Combine(root!.FullName, "data");
    }
}
