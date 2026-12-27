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

    private static readonly string[] AtlasParts =
        ["atlas_lr89_booster_package_ma6", "atlas_lr105_sustainer_ma6", "atlas_109d_propellant_stage_ma6", "mercury_atlas_adapter_ma6"];

    [Fact]
    public void AtlasSkinFollowsThePublishedWidthsAndMeetsTheAdapter()
    {
        var tank = Part("atlas_109d_propellant_stage_ma6");
        double bottom = AtlasParts.Take(2).Sum(id => Part(id).LengthM);
        // The tank is drawn at its published 10 ft; the simulated cylinder rounds it to 3.0 m.
        Assert.InRange(AtlasExterior.TankRadiusM * 2.0 - tank.DiameterM, 0.0, 0.1);
        Assert.InRange(AtlasExterior.TankTopM, bottom, bottom + tank.LengthM);
        Assert.InRange(AtlasExterior.TankBottomM, bottom, bottom + tank.LengthM);
        // The tank narrows over the last 4.3 m (+-0.2) to the 1.8 m opening under the adapter.
        Assert.InRange(AtlasExterior.TankTopM - AtlasExterior.ConeBottomM, 4.1, 4.5);
        var outline = AtlasExterior.TankOutline;
        Assert.InRange(outline[^1].RadiusM * 2.0, 1.7, 1.9);
        Assert.True(outline[^1].RadiusM < AtlasExterior.AdapterRadiusM);
        Assert.Equal(AtlasExterior.TankTopM, outline[^1].HeightM, 9);
        for (int i = 1; i < outline.Count; i++)
        {
            Assert.True(outline[i].HeightM > outline[i - 1].HeightM);
            Assert.True(outline[i].RadiusM <= outline[i - 1].RadiusM);
        }
    }

    [Fact]
    public void TitanPaintStaysOnTheTanksThatCarryIt()
    {
        double engine = Part("titan2_lr87_engine_glv8").LengthM;
        double stageOneTop = engine + Part("titan2_stage1_tank_glv8").LengthM;
        double interstageTop = stageOneTop + Part("titan2_interstage_glv8").LengthM;
        double stageTwoBottom = interstageTop + Part("titan2_lr91_engine_glv8").LengthM;
        double stageTwoTop = stageTwoBottom + Part("titan2_stage2_tank_glv8").LengthM;
        double[] heights =
        [
            engine, TitanExterior.SkirtBottomM, TitanExterior.LowerBarBottomM, TitanExterior.LowerRingBottomM,
            TitanExterior.LowerRingTopM, TitanExterior.WhiteTopM, stageOneTop, interstageTop,
            TitanExterior.HoleCentreM, TitanExterior.VentBottomM, stageTwoBottom, TitanExterior.UpperBarBottomM,
            TitanExterior.UpperRingBottomM, TitanExterior.UpperRingTopM, TitanExterior.UpperSerialM, stageTwoTop,
        ];
        Assert.Equal(heights.Order(), heights);
        // The published 63 ft of stage I plus the raise is where the parts put the stage joint.
        Assert.InRange(63.0 * 0.3048 + TitanExterior.StageTwoRaiseM, stageTwoBottom - 0.1, stageTwoBottom + 0.1);
    }

    [Fact]
    public void TitanExhaustOpeningsStandUnderTheWhitePanels()
    {
        Assert.Equal(180.0, TitanExterior.Bars.Sum(b => b.WidthDeg), 9);
        Assert.Equal(16, TitanExterior.Vents.Count);
        foreach (double middle in new[] { 45.0, 135.0, 225.0, 315.0 })
        {
            Assert.DoesNotContain(TitanExterior.Bars, b => b.Contains(middle));
            Assert.Equal(4, TitanExterior.Vents.Count(v => Math.Abs(v.StartDeg + 6.0 - middle) < 27.0));
        }
        foreach (double middle in new[] { 0.0, 90.0, 180.0, 270.0 })
            Assert.DoesNotContain(TitanExterior.Vents, v => v.Contains(middle));
    }

    public static TheoryData<string, string, double> SourcedConstants() => new()
    {
        { "titan2-glv8-exterior", "skirtBottomM", TitanExterior.SkirtBottomM },
        { "titan2-glv8-exterior", "lowerBarBottomM", TitanExterior.LowerBarBottomM },
        { "titan2-glv8-exterior", "lowerRingBottomM", TitanExterior.LowerRingBottomM },
        { "titan2-glv8-exterior", "lowerRingTopM", TitanExterior.LowerRingTopM },
        { "titan2-glv8-exterior", "whiteTopM", TitanExterior.WhiteTopM },
        { "titan2-glv8-exterior", "stageTwoRaiseM", TitanExterior.StageTwoRaiseM },
        { "atlas-ma6-exterior", "tankRadiusM", AtlasExterior.TankRadiusM },
        { "atlas-ma6-exterior", "boosterWidthM", AtlasExterior.BoosterWidthM },
        { "atlas-ma6-exterior", "bulkheadM", AtlasExterior.BulkheadM },
        { "atlas-ma6-exterior", "coneBottomM", AtlasExterior.ConeBottomM },
        { "atlas-ma6-exterior", "tankTopM", AtlasExterior.TankTopM },
        { "atlas-ma6-exterior", "tankBottomM", AtlasExterior.TankBottomM },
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
