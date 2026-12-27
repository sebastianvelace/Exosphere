namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Visual;
using Xunit;

/// <summary>Skin and paint of the historical launchers against their parts and sources.</summary>
public sealed class HistoricalExteriorTests
{
    private static readonly string Data = Path.Combine(FindRepoRoot(), "data");
    private static readonly PartCatalog Catalog = PartCatalog.LoadFromDirectory(Path.Combine(Data, "parts"));

    private static PartDefinition Part(string id) =>
        Catalog.TryGet(id, out var part) ? part : throw new ArgumentException(id);

    private static readonly string[] SaturnParts =
    [
        "saturn5_f1_five_sic", "saturn5_sic_tank", "saturn5_sic_sii_interstage", "saturn5_j2_five_sii",
        "saturn5_sii_tank", "saturn5_sii_sivb_interstage", "saturn5_j2_sivb_engine", "saturn5_sivb_tank",
        "saturn5_instrument_unit",
    ];

    /// <summary>Bottom and top of a Saturn V part above the F-1 exit plane.</summary>
    private static (double Bottom, double Top) Station(string part, string vehicle)
    {
        double y = 0.0;
        foreach (string id in SaturnParts)
        {
            double length = Part($"{id}_{vehicle}").LengthM;
            if (id == part) return (y, y + length);
            y += length;
        }
        throw new ArgumentException(part);
    }

    [Theory]
    [InlineData("as503")]
    [InlineData("as506")]
    public void SivbSkirtMeetsTheInterstageAndLeavesTheEngineInViewAfterStaging(string vehicle)
    {
        var (joint, _) = Station("saturn5_j2_sivb_engine", vehicle);
        Assert.Equal(Station("saturn5_sii_sivb_interstage", vehicle).Top, joint, 9);
        Assert.InRange(joint + SaturnVExterior.SivbSkirtOffsetM(interstageAttached: true), 71.68, 71.72);
        // The J-2 exit plane is the bottom of the part, 0.9 m below the skin that stays with the stage.
        Assert.InRange(SaturnVExterior.SivbSkirtOffsetM(interstageAttached: false), 0.8, 1.1);
    }

    [Theory]
    [InlineData("as503")]
    [InlineData("as506")]
    public void SaturnPaintEdgesFallOnThePartsThatCarryThem(string vehicle)
    {
        void On(string part, double station)
        {
            var (bottom, top) = Station(part, vehicle);
            Assert.InRange(station, bottom, top);
        }
        On("saturn5_sic_tank", SaturnVExterior.FuelPanelTopM);
        On("saturn5_sic_tank", SaturnVExterior.ForwardPanelBottomM);
        On("saturn5_sic_tank", SaturnVExterior.FlagTopM);
        On("saturn5_sic_tank", SaturnVExterior.FairingApexM);
        On("saturn5_f1_five_sic", SaturnVExterior.FinTrailingEdgeM);
        On("saturn5_sic_sii_interstage", SaturnVExterior.FirstSeparationPlaneM);
        On("saturn5_j2_five_sii", SaturnVExterior.SecondSeparationPlaneM);
        On("saturn5_j2_five_sii", SaturnVExterior.AftRingBottomM);
        On("saturn5_j2_five_sii", SaturnVExterior.AftRingTopM);
        On("saturn5_sii_tank", SaturnVExterior.StageNameTopM);
        On("saturn5_sii_tank", SaturnVExterior.StageNameTopM - 11 * SaturnVExterior.StageNamePitchM
            - SaturnVExterior.StageNameWordGapM - SaturnVExterior.StageNameLetterM);
        On("saturn5_sii_sivb_interstage", Station("saturn5_sii_sivb_interstage", vehicle).Bottom
            + SaturnVExterior.ConePanelHeightM);
        On("saturn5_sivb_tank", Station("saturn5_sivb_tank", vehicle).Top
            - SaturnVExterior.BlackRingBelowInstrumentUnitM);
    }

    /// <summary>The five F-1 nozzles are 3.9 m long; the skin of the stage starts above them.</summary>
    [Theory]
    [InlineData("as503")]
    [InlineData("as506")]
    public void SaturnFirstStageSkinLeavesTheEnginesInTheOpen(string vehicle)
    {
        Assert.InRange(Station("saturn5_sic_tank", vehicle).Bottom, 5.5, 6.1);
        Assert.True(SaturnVExterior.FairingSkirtBottomM > 3.9);
    }

    [Fact]
    public void SaturnBlackPanelsRunFromEachPositionAxisToTheNextFin()
    {
        Assert.Equal(180.0, SaturnVExterior.PositionPanels.Sum(p => p.WidthDeg), 9);
        foreach (double fin in SaturnVExterior.FinAzimuthsDeg)
        {
            Assert.Contains(SaturnVExterior.PositionPanels, p => p.Contains(fin - 1.0));
            Assert.DoesNotContain(SaturnVExterior.PositionPanels, p => p.Contains(fin + 1.0));
        }
        Assert.All(SaturnVExterior.StageNameAzimuthsDeg,
            a => Assert.Contains(SaturnVExterior.PositionPanels, p => p.Contains(a)));
        Assert.All(SaturnVExterior.UsaAzimuthsDeg,
            a => Assert.DoesNotContain(SaturnVExterior.PositionPanels, p => p.Contains(a)));
    }

    /// <summary>What each quarter of the cone shows in the photographs that see it.</summary>
    [Theory]
    [InlineData(150.0, true, false)]  // GPN-2000-000630, left: lower half
    [InlineData(225.0, false, false)] // GPN-2000-000630, centre: white
    [InlineData(315.0, true, true)]   // S68-49405, right: full height
    [InlineData(45.0, false, true)]   // MSFC 48230193216, left: upper half
    [InlineData(120.0, true, false)]  // MSFC 48230193216, right: lower half
    public void ConePanelsFollowThePhotographs(double azimuth, bool lower, bool upper)
    {
        Assert.Equal(lower, SaturnVExterior.ConePanels(upperHalf: false).Any(p => p.Contains(azimuth)));
        Assert.Equal(upper, SaturnVExterior.ConePanels(upperHalf: true).Any(p => p.Contains(azimuth)));
    }

    public static TheoryData<string, string, double> SourcedConstants() => new()
    {
        { "saturn5-exterior", "finSpanM", SaturnVExterior.FinSpanM },
        { "saturn5-exterior", "fuelPanelTopM", SaturnVExterior.FuelPanelTopM },
        { "saturn5-exterior", "forwardPanelBottomM", SaturnVExterior.ForwardPanelBottomM },
        { "saturn5-exterior", "fairingApexM", SaturnVExterior.FairingApexM },
        { "saturn5-exterior", "firstSeparationPlaneM", SaturnVExterior.FirstSeparationPlaneM },
        { "saturn5-exterior", "secondSeparationPlaneM", SaturnVExterior.SecondSeparationPlaneM },
        { "saturn5-exterior", "aftRingBottomM", SaturnVExterior.AftRingBottomM },
        { "saturn5-exterior", "aftRingTopM", SaturnVExterior.AftRingTopM },
        { "saturn5-exterior", "conePanelHeightM", SaturnVExterior.ConePanelHeightM },
        { "saturn5-exterior", "blackRingBelowInstrumentUnitM", SaturnVExterior.BlackRingBelowInstrumentUnitM },
    };

    [Theory]
    [MemberData(nameof(SourcedConstants))]
    public void ExteriorConstantMatchesItsProvenanceRecord(string dataId, string field, double codeValue)
    {
        var record = DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Data, "provenance")).Require(dataId, field);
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
