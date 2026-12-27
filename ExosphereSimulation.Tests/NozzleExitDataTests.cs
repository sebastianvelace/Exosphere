namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Data;
using Exosphere.Simulation.Propulsion;
using Xunit;

/// <summary>
/// The size of each engine's bell (nozzle_exit_diameter_m) comes from its record and agrees with
/// what else is known of the same nozzle: throat and area ratio, published thrust pairs, and the
/// thrust pair of the engine file within its recorded uncertainty.
/// </summary>
public sealed class NozzleExitDataTests
{
    private const double InchM = 0.0254;
    private const double SeaLevelPa = 101_325.0;
    private const double SeaLevelPsi = 14.696;

    private static readonly DirectoryInfo Root = FindRepoRoot();
    private static readonly DataProvenanceRegistry Registry =
        DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Root.FullName, "data", "provenance"));
    private static readonly IReadOnlyDictionary<string, EngineModelDefinition> Models =
        EngineDefinitionCatalog.Load(Path.Combine(Root.FullName, "data", "engines"),
            Path.Combine(Root.FullName, "data", "engine_clusters"), Registry).Models;

    [Fact]
    public void EveryBellExitMatchesItsRecord()
    {
        foreach (var model in Models.Values.Where(m => m.BellExitDiameterM.HasValue))
            Assert.Equal(Registry.Require(model.Id, "nozzleExitDiameterM").Value, model.BellExitDiameterM);

        // Blue Origin publishes no BE-3U dimension and no picture with a known size was found.
        Assert.Equal(["be3u-newglenn-public-2026"],
            Models.Values.Where(m => m.BellExitDiameterM is null).Select(m => m.Id));
        Assert.Equal(Models.Count - 1, Registry.Records.Count(r => r.Field == "nozzleExitDiameterM"));
    }

    [Fact]
    public void ABellExitWithoutARecordIsRejected()
    {
        var model = Models["be3u-newglenn-public-2026"];
        try
        {
            model.BellExitDiameterM = 2.5;
            var error = Assert.Throws<InvalidDataException>(() => model.Validate(Registry));
            Assert.Contains("be3u-newglenn-public-2026.nozzleExitDiameterM", error.Message);
        }
        finally
        {
            model.BellExitDiameterM = null;
        }
    }

    [Fact]
    public void TheBellExitLeavesTheFlightModelWithPointOutlets() =>
        Assert.All(Models.Values, m => Assert.Null(m.NozzleExitDiameterM));

    /// <summary>Throat diameter and area ratio of NASA SP-8120, table I.</summary>
    [Theory]
    [InlineData("lm-aps-lm5-1969", 4.578, 45.6)]
    [InlineData("lm-dps-lm5-1969", 8.320, 47.5)]
    [InlineData("apollo-sps-csm103-1968", 12.447, 62.5)]
    [InlineData("apollo-sps-csm107-1969", 12.447, 62.5)]
    [InlineData("titan2-lr91-glv8-1966", 9.12, 49.2)]
    [InlineData("titan2-lr87-glv8-1966", 15.25, 8.0)]
    [InlineData("atlas-lr89-ma6-1962", 16.2, 8.0)]
    [InlineData("j2-sii-as503-1968", 14.7, 27.5)]
    [InlineData("j2-sii-as506-1969", 14.7, 27.5)]
    [InlineData("j2-sivb-as503-1968", 14.7, 27.5)]
    [InlineData("j2-sivb-as506-1969", 14.7, 27.5)]
    [InlineData("f1-as503-1968", 35.0, 16.0)]
    [InlineData("f1-as506-1969", 35.0, 16.0)]
    public void ExitAreaIsTheThroatAreaTimesTheAreaRatio(string id, double throatIn, double areaRatio) =>
        AssertWithin(ExitAreaM2(id), Disk(throatIn * InchM) * areaRatio, 0.01);

    /// <summary>
    /// The same nozzle at full power loses ambient pressure times exit area at sea level. Published
    /// thrust in lbf: SP-8120 (F-1, LR87) and Rocket Propulsion Evolution (LR89, LR105, A-7). The last
    /// two diameters were derived from these pairs; the first three were printed.
    /// </summary>
    [Theory]
    [InlineData("f1-as503-1968", 1_522_000, 1_748_000)]
    [InlineData("titan2-lr87-glv8-1966", 214_400, 236_400)]
    [InlineData("atlas-lr89-ma6-1962", 163_211, 184_905)]
    [InlineData("atlas-lr105-ma6-1962", 60_473, 86_866)]
    [InlineData("redstone-a7-mr3-1961", 82_977, 93_565)]
    public void ExitAreaClosesThePublishedThrustPair(string id, double seaLevelLbf, double vacuumLbf) =>
        AssertWithin(ExitAreaM2(id), (vacuumLbf - seaLevelLbf) / SeaLevelPsi * InchM * InchM, 0.12);

    /// <summary>
    /// Engines that fire at sea level, with the uncertainty their records give the vacuum thrust.
    /// Left out: the AS-506 F-1, whose vacuum value is a flight endpoint, and the LR105, whose
    /// vacuum value is a trajectory calibration. Neither is a static thrust of the nozzle.
    /// </summary>
    [Theory]
    [InlineData("f1-as503-1968", 0.03)]
    [InlineData("merlin1d-block5-2025", 0.03)]
    [InlineData("be4-newglenn-public-2026", 0.05)]
    [InlineData("atlas-lr89-ma6-1962", 0.08)]
    [InlineData("redstone-a7-mr3-1961", 0.08)]
    [InlineData("titan2-lr87-glv8-1966", 0.08)]
    [InlineData("raptor2-starship-sl-flight7", 0.10)]
    [InlineData("raptor2-superheavy-flight7", 0.10)]
    [InlineData("raptor3-starship-sl-flight12", 0.15)]
    [InlineData("raptor3-starship-sl-flight15", 0.15)]
    [InlineData("raptor3-superheavy-flight12", 0.15)]
    public void ExitAreaExplainsTheEngineFilesVacuumThrust(string id, double vacuumUncertainty)
    {
        var model = Models[id];
        AssertWithin(model.RatedThrustSeaLevelN + SeaLevelPa * ExitAreaM2(id),
            model.RatedThrustVacuumN, vacuumUncertainty);
    }

    private static double ExitAreaM2(string id) => Disk(Models[id].BellExitDiameterM!.Value);

    private static double Disk(double diameterM) => Math.PI * diameterM * diameterM / 4.0;

    private static void AssertWithin(double actual, double reference, double relativeTolerance) =>
        Assert.InRange(actual / reference, 1.0 - relativeTolerance, 1.0 + relativeTolerance);

    private static DirectoryInfo FindRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")))
            dir = dir.Parent;
        return dir ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
