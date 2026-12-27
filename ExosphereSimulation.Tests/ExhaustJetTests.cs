namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Data;
using Exosphere.Simulation.Propulsion;
using Exosphere.Simulation.Visual;
using Xunit;

/// <summary>Size of the exhaust jets that the plumes draw, from the chamber pressures in data/engines.</summary>
public sealed class ExhaustJetTests
{
    private const double SeaLevelPa = 101_325.0;

    private static readonly DirectoryInfo Root = FindRepoRoot();
    private static readonly DataProvenanceRegistry Registry =
        DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Root.FullName, "data", "provenance"));
    private static readonly IReadOnlyDictionary<string, EngineModelDefinition> Models =
        EngineDefinitionCatalog.Load(Path.Combine(Root.FullName, "data", "engines"),
            Path.Combine(Root.FullName, "data", "engine_clusters"), Registry).Models;

    [Fact]
    public void EveryChamberPressureMatchesItsRecord()
    {
        foreach (var model in Models.Values.Where(m => m.ChamberPressurePa.HasValue))
            Assert.Equal(Registry.Require(model.Id, "chamberPressurePa").Value, model.ChamberPressurePa);
        // Blue Origin publishes no BE-3U chamber pressure.
        Assert.Equal(["be3u-newglenn-public-2026"],
            Models.Values.Where(m => m.ChamberPressurePa is null).Select(m => m.Id));
    }

    [Theory]
    [InlineData("gamma", ExhaustJet.Gamma)]
    [InlineData("shockCellCoefficient", ExhaustJet.ShockCellCoefficient)]
    public void EveryConstantMatchesItsRecord(string field, double codeValue) =>
        Assert.Equal(codeValue, Registry.Require("exhaust-jet", field).Value);

    /// <summary>
    /// The jet from thrust and chamber pressure closes the same nozzle worked out from its throat:
    /// throat area times the isentropic area ratio at the jet's Mach number (SP-8120 throats).
    /// </summary>
    [Theory]
    [InlineData("f1-as503-1968", 35.0)]
    [InlineData("titan2-lr87-glv8-1966", 15.25)]
    [InlineData("atlas-lr89-ma6-1962", 16.2)]
    public void TheJetClosesTheThroatOfTheNozzle(string id, double throatIn)
    {
        double mach = ExhaustJet.Mach(Models[id].ChamberPressurePa!.Value, SeaLevelPa);
        const double g = ExhaustJet.Gamma;
        double areaRatio = Math.Pow((1.0 + (g - 1.0) / 2.0 * mach * mach) * 2.0 / (g + 1.0),
            (g + 1.0) / (2.0 * (g - 1.0))) / mach;
        double fromThroat = throatIn * 0.0254 * Math.Sqrt(areaRatio);
        Assert.InRange(ExhaustJet.DiameterM(Models[id], SeaLevelPa, 1.0) / fromThroat, 0.9, 1.1);
    }

    /// <summary>
    /// 1.25 beta D of a Raptor from its published geometry (1.3 m exit, area ratio 34.34) at 300 bar: 5.6 m.
    /// </summary>
    [Theory]
    [InlineData("raptor2-starship-sl-flight7")]
    [InlineData("raptor2-superheavy-flight7")]
    [InlineData("raptor3-starship-sl-flight15")]
    public void RaptorDiamondsAreFiveToSevenMetresApart(string id) =>
        Assert.InRange(ExhaustJet.ShockCellLengthM(Models[id], SeaLevelPa, 1.0) / 5.6, 0.8, 1.2);

    [Fact]
    public void CellsGrowAsTheAirThinsAndShrinkWithThrottle()
    {
        var raptor = Models["raptor2-starship-sl-flight7"];
        double Cell(double pressurePa, double throttle) => ExhaustJet.ShockCellLengthM(raptor, pressurePa, throttle);
        Assert.True(Cell(26_500.0, 1.0) > 1.5 * Cell(SeaLevelPa, 1.0));
        Assert.True(Cell(SeaLevelPa, 0.5) < 0.8 * Cell(SeaLevelPa, 1.0));
        Assert.Equal(0.0, Cell(SeaLevelPa, 0.0));
        Assert.Equal(0.0, ExhaustJet.ShockCellLengthM(Models["be3u-newglenn-public-2026"], SeaLevelPa, 1.0));
        Assert.True(double.IsFinite(Cell(0.0, 1.0)));
    }

    private static DirectoryInfo FindRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")))
            dir = dir.Parent;
        return dir ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
