namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Visual;
using Xunit;

/// <summary>Frost spans of the launchers against the tanks of their parts.</summary>
public sealed class CryogenicFrostTests
{
    private static readonly string Data = Path.Combine(FindRepoRoot(), "data");
    private static readonly PartCatalog Catalog = PartCatalog.LoadFromDirectory(Path.Combine(Data, "parts"));

    private static IReadOnlyList<FrostSpan> Spans(string id) =>
        Catalog.TryGet(id, out var part) ? CryogenicFrost.Spans(part) : throw new ArgumentException(id);

    /// <summary>
    /// Bottom and top of the oxygen tank skin in metres from the part centre: photographed edge on
    /// the Atlas and the S-IC, drawing station on the S-II, tank data of the part on the S-IVB.
    /// </summary>
    [Theory]
    [InlineData("atlas_109d_propellant_stage_ma6", -2.77, 8.35)]
    [InlineData("saturn5_sic_tank_as503", 2.07, 15.05)]
    [InlineData("saturn5_sic_tank_as506", 2.07, 15.05)]
    [InlineData("saturn5_sii_tank_as503", -10.40, -9.08)]
    [InlineData("saturn5_sii_tank_as506", -10.40, -9.08)]
    [InlineData("saturn5_sivb_tank_as503", -5.42, -2.92)]
    [InlineData("saturn5_sivb_tank_as506", -5.42, -2.92)]
    public void FrostCoversTheOxygenTankAndStopsAtItsBulkheads(string part, double bottom, double top)
    {
        var span = Assert.Single(Spans(part));
        Assert.True(span.Oxidizer);
        Assert.InRange(span.BottomM, bottom - 0.5, bottom + 0.5);
        Assert.InRange(span.TopM, top - 0.5, top + 0.5);
    }

    /// <summary>Falcon 9 loads 2.56 kg of oxygen per kg of RP-1, 64.4 % of the volume, in the forward tank.</summary>
    [Theory]
    [InlineData("falcon9_first_stage_tank")]
    [InlineData("falcon9_second_stage_tank")]
    public void Falcon9FrostStopsAtTheKeroseneTank(string id)
    {
        Catalog.TryGet(id, out var part);
        var span = Assert.Single(Spans(id));
        Assert.True(span.Oxidizer);
        Assert.InRange(span.TopM - span.BottomM, 0.644 * part!.LengthM - 0.5, 0.644 * part.LengthM + 0.5);
        Assert.Equal(part.LengthM * 0.5, span.TopM, 9);
    }

    [Theory]
    [InlineData("newglenn_first_stage_tank")]
    [InlineData("newglenn_second_stage_tank")]
    public void BothCryogenicTanksOfNewGlennFrostOver(string id)
    {
        Catalog.TryGet(id, out var part);
        var spans = Spans(id);
        Assert.Equal([true, false], spans.Select(s => s.Oxidizer));
        Assert.Equal(-part!.LengthM * 0.5, spans[0].BottomM, 9);
        Assert.Equal(spans[0].TopM, spans[1].BottomM, 9);
        Assert.Equal(part.LengthM * 0.5, spans[1].TopM, 9);
    }

    [Theory]
    [InlineData("titan2_stage1_tank_glv8")]
    [InlineData("titan2_stage2_tank_glv8")]
    [InlineData("apollo11_service_module_csm107")]
    [InlineData("apollo11_lm5_descent_stage")]
    public void StorablePropellantTanksCarryNoFrost(string part) => Assert.Empty(Spans(part));

    [Fact]
    public void FrostFollowsTheLiquidLevelDownToNothing()
    {
        var span = Spans("saturn5_sic_tank_as506")[0];
        Assert.Equal(span.TopM, span.LevelM(1.0), 9);
        Assert.Equal((span.BottomM + span.TopM) * 0.5, span.LevelM(0.5), 9);
        Assert.Equal(span.BottomM, span.LevelM(0.0), 9);
    }

    [Fact]
    public void InsulatedTanksCarryLessFrostThanBareOnes()
    {
        double Coverage(string part) => Spans(part)[0].Coverage;
        Assert.Equal(Coverage("atlas_109d_propellant_stage_ma6"), Coverage("saturn5_sic_tank_as506"));
        Assert.True(Coverage("saturn5_sic_tank_as506") > Coverage("falcon9_first_stage_tank"));
        Assert.True(Coverage("falcon9_first_stage_tank") > Coverage("saturn5_sii_tank_as506"));
        Assert.True(Coverage("saturn5_sii_tank_as506") > Coverage("saturn5_sivb_tank_as506"));
    }

    [Theory]
    [InlineData("sicOxygenBottomM", CryogenicFrost.SicOxygenBottomM)]
    [InlineData("siiOxygenEquatorM", CryogenicFrost.SiiOxygenEquatorM)]
    [InlineData("bareSteelCoverage", CryogenicFrost.BareSteelCoverage)]
    [InlineData("paintedTankCoverage", CryogenicFrost.PaintedTankCoverage)]
    [InlineData("compositeOrFoamCoverage", CryogenicFrost.CompositeOrFoamCoverage)]
    [InlineData("internallyInsulatedCoverage", CryogenicFrost.InternallyInsulatedCoverage)]
    public void FrostConstantMatchesItsProvenanceRecord(string field, double codeValue)
    {
        var record = DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Data, "provenance"))
            .Require("cryogenic-frost", field);
        Assert.Equal(record.Value!.Value, codeValue, 9);
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "data", "parts")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("data/parts");
    }
}
