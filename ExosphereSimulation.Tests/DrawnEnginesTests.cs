using Exosphere.Simulation.Data;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Propulsion;
using Exosphere.Simulation.Visual;
using Xunit;

namespace ExosphereSimulation.Tests;

public class DrawnEnginesTests
{
    private static (double, double) At(double radiusM, double angleDeg) =>
        (radiusM * System.Math.Cos(angleDeg * MathUtils.DEG_TO_RAD), radiusM * System.Math.Sin(angleDeg * MathUtils.DEG_TO_RAD));

    // Angles as VesselRenderer.AzimuthAngle turns the photographed clocking: 180 degrees less the azimuth.
    private static (double, double)[] DrawnBooster() =>
    [
        .. new[] { 0.0, 108.0, 252.0 }.Select(a => At(1.1, 180.0 - a)),
        .. Enumerable.Range(0, 10).Select(i => At(2.5, 162.0 - 36.0 * i)),
        .. Enumerable.Range(0, 20).Select(i => At(4.4, 171.0 - 18.0 * i)),
    ];

    private static EngineClusterDefinition Cluster(string id)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "project.godot"))) root = root.Parent;
        string data = Path.Combine(root!.FullName, "data");
        return EngineDefinitionCatalog.Load(Path.Combine(data, "engines"), Path.Combine(data, "engine_clusters"),
            DataProvenanceRegistry.LoadFromDirectory(Path.Combine(data, "provenance"))).Clusters[id];
    }

    [Theory]
    [InlineData("starship-flight12-superheavy-33")]
    [InlineData("starship-flight7-superheavy-33")]
    public void EachDrawnBoosterEngineTakesOneSimulatedEngineOfItsCircle(string id)
    {
        var mounts = Cluster(id).Engines.Select(e => (e.Position.X, e.Position.Z)).ToArray();
        var drawn = DrawnBooster();
        var pairs = DrawnEngines.Match(drawn, mounts)!;
        Assert.Equal(33, pairs.Distinct().Count());
        for (int i = 0; i < 33; i++)
        {
            double mountRadius = System.Math.Sqrt(mounts[pairs[i]].X * mounts[pairs[i]].X + mounts[pairs[i]].Z * mounts[pairs[i]].Z);
            Assert.Equal(i < 3 ? 0.55 : i < 13 ? 1.8 : 3.4, mountRadius, 2);
            double turn = System.Math.IEEERemainder(System.Math.Atan2(drawn[i].Item2, drawn[i].Item1)
                - System.Math.Atan2(mounts[pairs[i]].Z, mounts[pairs[i]].X), 2.0 * System.Math.PI);
            Assert.InRange(System.Math.Abs(turn) * MathUtils.RAD_TO_DEG, 0.0, i < 3 ? 61.0 : 18.1);
        }
    }

    [Fact]
    public void ShipEnginesPairByKind()
    {
        var cluster = Cluster("starship-flight12-ship-six");
        (double, double)[] drawn =
        [
            .. Enumerable.Range(0, 3).Select(i => At(StarshipAirframe.VacuumEngineRingM, 60.0 + 120.0 * i)),
            .. Enumerable.Range(0, 3).Select(i => At(StarshipAirframe.SeaLevelEngineRingM, 120.0 * i)),
        ];
        var pairs = DrawnEngines.Match(drawn, cluster.Engines.Select(e => (e.Position.X, e.Position.Z)).ToArray())!;
        for (int i = 0; i < 6; i++)
            Assert.Contains(i < 3 ? "vac" : "sl", cluster.Engines[pairs[i]].InstanceId);
    }

    [Fact]
    public void DifferentClustersDoNotPair() =>
        Assert.Null(DrawnEngines.Match([(1.0, 0.0), (0.0, 1.0)], [(1.0, 0.0), (0.0, 3.0)]));

    [Fact]
    public void ThrustAxisLeansWithTheGimbal()
    {
        var axis = DrawnEngines.ThrustAxis(new EngineInstanceState
            { InstanceId = "e", EngineModelId = "m", GimbalDeg = new Vector3d(10.0, 0.0, 0.0) });
        Assert.True(axis.X > 0.17 && System.Math.Abs(axis.Z) < 1e-12);
        Assert.Equal(1.0, axis.Magnitude, 12);
    }

    [Fact]
    public void DrawnShipEnginesClearEachOtherAndTheSkirt()
    {
        double seaLevelGap = StarshipAirframe.SeaLevelEngineRingM * System.Math.Sqrt(3.0) - 2.0 * StarshipAirframe.SeaLevelEngineExitRadiusM;
        Assert.InRange(seaLevelGap, 0.1, 1.0);
        Assert.True(StarshipAirframe.VacuumEngineRingM + StarshipAirframe.VacuumEngineExitRadiusM < StarshipAirframe.HullRadiusM - 0.2);
        Assert.True(StarshipAirframe.VacuumEngineExitM > 0.0 && StarshipAirframe.SeaLevelEngineExitM > 0.0);
    }
}
