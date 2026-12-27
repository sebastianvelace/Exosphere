namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Propulsion;

/// <summary>Falcon 9 and New Glenn against their published dimensions.</summary>
public sealed class CommercialLauncherGeometryTests
{
    /// <summary>
    /// Every declared bell clears its neighbours and stays within the stage plus 0.3 m, so the
    /// nozzles show apart from below. BE-3U declares no exit: nothing to check.
    /// </summary>
    [Theory]
    [InlineData("merlin1d_cluster9_block5", 9, 0.92, 3.7)]
    [InlineData("merlin1d_vac_block5", 1, 2.95, 3.7)]
    [InlineData("be4_cluster7_newglenn_2026", 7, 1.9, 7.0)]
    public void EngineBellsStandApartInsideTheStage(string partId, int engines, double exitM, double stageM)
    {
        var part = LoadCatalog()[partId];
        var cluster = Engines.Clusters[part.EngineClusterId];
        double exit = Engines.Models[cluster.EngineModelId].BellExitDiameterM!.Value;

        Assert.Equal(engines, cluster.Engines.Count);
        Assert.Equal(exitM, exit);
        for (int i = 0; i < engines; i++)
        {
            var mount = cluster.Engines[i].Position;
            Assert.True(2.0 * mount.Magnitude + exit <= stageM + 0.3);
            for (int j = i + 1; j < engines; j++)
                Assert.True((mount - cluster.Engines[j].Position).Magnitude > exit);
        }
    }

    private static readonly DirectoryInfo Root = FindRepoRoot();
    private static readonly EngineDefinitionCatalog Engines = EngineDefinitionCatalog.Load(
        Path.Combine(Root.FullName, "data", "engines"),
        Path.Combine(Root.FullName, "data", "engine_clusters"),
        DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Root.FullName, "data", "provenance")));

    private static PartCatalog LoadCatalog() =>
        PartCatalog.LoadFromDirectory(Path.Combine(Root.FullName, "data", "parts"));

    private static DirectoryInfo FindRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ExosphereSimulation.sln")))
            dir = dir.Parent;
        return dir ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
