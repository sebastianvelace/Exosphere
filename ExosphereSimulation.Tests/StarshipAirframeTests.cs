namespace ExosphereSimulation.Tests;

using System.Text.Json;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Visual;
using Xunit;

/// <summary>The drawn Starship against its photogrammetry and against the flaps the physics flies.</summary>
public sealed class StarshipAirframeTests
{
    private static readonly DirectoryInfo Root = FindRepoRoot();
    private static readonly JsonElement ShipData = Dataset("v3_ship_geometry_photogrammetry.json");
    private static readonly JsonElement BoosterData = Dataset("v3_booster_geometry_photogrammetry.json");

    [Fact]
    public void ForwardFlapMatchesThePhotographedPlanform()
    {
        var measured = ShipData.GetProperty("forward_flaps");
        var hinge = measured.GetProperty("hinge_line");
        var tip = measured.GetProperty("tip_edge");
        var flap = StarshipAirframe.ForwardFlap;
        Assert.InRange(flap.HingeAzimuthDeg - measured.GetProperty("hinge_azimuth_deg")[0].GetDouble(), -5.0, 5.0);
        Assert.Equal(hinge.GetProperty("length_along_slope_m").GetDouble(), flap.HingeLengthM, 0.1);
        // The hinge lies on the drawn nose.
        Assert.Equal(StarshipAirframe.ShipRadiusAt(flap.HingeBottomM), flap.HingeBottomRadiusM, 0.1);
        Assert.Equal(StarshipAirframe.ShipRadiusAt(flap.HingeTopM), flap.HingeTopRadiusM, 0.1);
        // Photographed with the planes 136° apart, which is 68° of deflection.
        Assert.Equal(tip.GetProperty("z_bottom_m").GetDouble(), Corner(flap, flap.TipBottom, 68.0).Y, 0.1);
        Assert.Equal(tip.GetProperty("z_top_m").GetDouble(), Corner(flap, flap.TipTop, 68.0).Y, 0.1);
        Assert.Equal(tip.GetProperty("distance_from_hinge_m").GetDouble(), 0.5 * (flap.TipBottom.X + flap.TipTop.X), 0.1);
    }

    [Fact]
    public void AftFlapMatchesThePhotographedPlanform()
    {
        var measured = ShipData.GetProperty("aft_flaps");
        var flap = StarshipAirframe.AftFlap;
        Assert.Equal(measured.GetProperty("hinge_azimuth_deg").GetProperty("value")[0].GetDouble(), flap.HingeAzimuthDeg);
        Assert.Equal(measured.GetProperty("leading_edge_root_z_m").GetDouble(), flap.HingeTopM, 1);
        Assert.Equal(measured.GetProperty("leading_edge_to_tip_top_z_m").GetDouble(), Corner(flap, flap.TipTop, 90.0).Y, 0.1);
        double span = 2.0 * Corner(flap, flap.TipTop, 90.0).Z;
        Assert.InRange(span, 16.0, 18.0);
    }

    [Theory]
    [InlineData(false, 1.9)]
    [InlineData(true, 5.4)]
    public void DrawnFlapsHingeAndTurnWhereTheSimulatedOnesDo(bool hotStageAttached, double skirtStationM)
    {
        var graph = V3Ship(hotStageAttached);
        Assert.Equal(skirtStationM, StarshipAirframe.SkirtStationM(graph), 9);
        var flaps = graph.GetBodyFlaps();
        Assert.Equal(4, flaps.Count);
        foreach (var simulated in flaps)
        {
            var drawn = simulated.Owner.Definition.HasVehicleRole("command")
                ? StarshipAirframe.ForwardFlap : StarshipAirframe.AftFlap;
            for (int degrees = 0; degrees <= 90; degrees += 15)
            {
                double deflection = degrees * MathUtils.DEG_TO_RAD;
                var pose = drawn.Pose(simulated.Side, deflection);
                var pivot = pose.Pivot + Vector3d.Up * skirtStationM;
                Assert.True((pivot - simulated.HingeLocal).Magnitude < 0.3, $"hinge {pivot} against {simulated.HingeLocal}");
                Assert.True(AngleDeg(pose.Span, simulated.SpanDirection(deflection)) < 2.0);
                Assert.True(AngleDeg(pose.Hinge, simulated.HingeDirection) < 2.0);
                Assert.True(AngleDeg(pose.TiledNormal, simulated.Normal(deflection) * -simulated.Side) < 2.0);
                Assert.Equal(1.0, pose.Span.Cross(pose.Hinge).Dot(pose.TiledNormal) * simulated.Side, 9);
            }
        }
    }

    [Fact]
    public void GridFinsAndTrussMatchTheBoosterMeasurements()
    {
        var v3 = StarshipAirframe.SuperHeavyV3;
        var fins = BoosterData.GetProperty("grid_fins");
        Assert.Equal(BoosterData.GetProperty("height_m").GetProperty("value").GetDouble(), v3.TopM);
        Assert.Equal(BoosterData.GetProperty("hot_staging_truss").GetProperty("tank_wall_top_below_truss_top_m")
            .GetProperty("value").GetDouble(), v3.TopM - v3.BarrelTopM, 9);
        Assert.Equal(fins.GetProperty("azimuth_deg").GetProperty("value").EnumerateArray().Select(a => a.GetDouble()),
            v3.FinAzimuthsDeg);
        var stations = fins.GetProperty("z_m").GetProperty("centred_depth");
        Assert.InRange(v3.FinStationM, stations[0].GetDouble(), stations[1].GetDouble());
        Assert.Equal(fins.GetProperty("reach_from_hull_m").GetProperty("value").GetDouble(), v3.FinReachM);
        Assert.Equal(fins.GetProperty("width_m").GetProperty("value").GetDouble(), v3.FinWidthM);
        Assert.Equal(fins.GetProperty("depth_m").GetDouble(), v3.FinDepthM);
        // "50% larger" than the four fins of the earlier boosters.
        var flight7 = StarshipAirframe.SuperHeavyFlight7;
        Assert.Equal(1.5, v3.FinReachM * v3.FinWidthM / (flight7.FinReachM * flight7.FinWidthM), 0.02);
        Assert.Equal(4, flight7.FinAzimuthsDeg.Length);
    }

    [Fact]
    public void DrawnEstimatesAreRegistered()
    {
        var registry = DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Root.FullName, "data", "provenance"));
        foreach (var (field, value) in new[]
        {
            ("forwardHingeAzimuthDeg", StarshipAirframe.ForwardHingeAzimuthDeg),
            ("aftFlapLowerEdgeM", StarshipAirframe.AftFlap.HingeBottomM),
            ("flight7FinStationM", StarshipAirframe.SuperHeavyFlight7.FinStationM),
        })
            Assert.Equal(registry.Require("starship-drawn-geometry", field).Value, value);
    }

    private static Vector3d Corner(StarshipFlap flap, (double X, double Y) corner, double deflectionDeg)
    {
        var pose = flap.Pose(1, deflectionDeg * MathUtils.DEG_TO_RAD);
        return pose.Pivot + pose.Span * corner.X + pose.Hinge * (corner.Y - flap.PivotAlongHingeM);
    }

    private static double AngleDeg(Vector3d a, Vector3d b) =>
        System.Math.Acos(System.Math.Clamp(a.Normalized.Dot(b.Normalized), -1.0, 1.0)) * MathUtils.RAD_TO_DEG;

    private static PartGraph V3Ship(bool hotStageAttached)
    {
        Part Load(string id) => new(PartDefinition.LoadFromJson(Path.Combine(Root.FullName, "data", "parts", id + ".json")));
        Part command = Load("starship_v3_command_flight12"), tank = Load("starship_v3_tank_flight12"),
            engines = Load("starship_v3_engines_flight12");
        var graph = new PartGraph();
        graph.SetRoot(command);
        graph.AddJoint(new Joint(command, tank, "bottom", "top"));
        graph.AddJoint(new Joint(tank, engines, "bottom", "top"));
        if (hotStageAttached)
            graph.AddJoint(new Joint(engines, Load("starship_v3_hotstage_flight12"), "bottom", "top"));
        return graph;
    }

    private static JsonElement Dataset(string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            Root.FullName, "docs", "research", "starship_aero", "data", file)));
        return document.RootElement.Clone();
    }

    private static DirectoryInfo FindRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CLAUDE.md"))) dir = dir.Parent;
        return dir ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
