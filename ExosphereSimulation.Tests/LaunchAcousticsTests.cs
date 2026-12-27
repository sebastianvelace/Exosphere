namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Acoustics;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Propulsion;
using Xunit;

/// <summary>Launch noise against published sound powers, levels and vehicle differences.</summary>
public sealed class LaunchAcousticsTests
{
    private const double SeaLevelDensity = 1.225, SoundSpeed = 340.3, SeaLevelPa = 101_325.0;
    private const string Starship = "starship_flight7_block2_2025.json";
    private const string Falcon9 = "falcon9_block5_standard_2025.json";
    private const string Redstone = "mercury_redstone3_freedom7_1961.json";

    private static readonly string Data = Path.Combine(FindRepoRoot().FullName, "data");
    private static readonly PartCatalog Catalog = PartCatalog.LoadFromDirectory(Path.Combine(Data, "parts"));
    private static readonly DataProvenanceRegistry Registry =
        DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Data, "provenance"));

    private static double PowerLevelDb(double watts) => 10.0 * Math.Log10(watts / 1e-12);

    /// <summary>The first stage of a catalogue vehicle at full thrust on its pad.</summary>
    private static EngineExhaust Liftoff(string variantFile)
    {
        var vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(Data, "vehicles", variantFile))
            .Build(Catalog).ToVessel(variantFile);
        foreach (var engine in vessel.Parts.ActiveEngines)
            for (int i = 0; i < 200; i++) engine.AdvanceEngineRuntime(1.0, 0.05);
        return EngineExhaust.Sample(vessel.Parts, SeaLevelPa);
    }

    /// <summary>Loudest level at a microphone on the ground, with what the air absorbs on the way.</summary>
    private static double MaximumGroundLevelDb(EngineExhaust exhaust, double distanceM)
    {
        double loudest = LaunchAcoustics.Directivity(
            Math.Cos(LaunchAcoustics.PeakDirectivityAngleDeg * Math.PI / 180.0));
        double free = LaunchAcoustics.ReceivedMeanSquarePa2(exhaust.SoundPowerW, distanceM, loudest,
            SeaLevelDensity, SeaLevelDensity, SoundSpeed);
        double share = LaunchAcoustics.AbsorptionShare(
            LaunchAcoustics.PeakFrequencyHz(exhaust.ExhaustSpeedMps, exhaust.EffectiveDiameterM),
            LaunchAcoustics.AbsorptionCornerHz(distanceM));
        return LaunchAcoustics.LevelDb(free * share
            * LaunchAcoustics.GroundPressureFactor * LaunchAcoustics.GroundPressureFactor);
    }

    /// <summary>Kellison and Gee 2023: 202.4 dB re 1 pW. Thrust and speeds from AIAA 2024-3033, table 1.</summary>
    [Fact]
    public void SlsRadiatesItsMeasuredPower()
    {
        double watts = 2.0 * LaunchAcoustics.SoundPowerW(16.0e6, 2_400.0)
            + 4.0 * LaunchAcoustics.SoundPowerW(1.86e6, 3_590.0);
        Assert.InRange(PowerLevelDb(watts), 200.4, 204.4);
    }

    /// <summary>
    /// Falcon 9: 195.4 dB (AIAA 2026-3443). Saturn V at launch: 204.7 dB (Kellison and Gee 2023).
    /// </summary>
    [Theory]
    [InlineData(Falcon9, 195.4, 1.0)]
    [InlineData("apollo8_saturn5_as503_1968.json", 204.7, 1.0)]
    public void CatalogueVehiclesRadiateTheirPublishedPower(string variant, double publishedDb, double toleranceDb) =>
        Assert.InRange(PowerLevelDb(Liftoff(variant).SoundPowerW), publishedDb - toleranceDb, publishedDb + toleranceDb);

    /// <summary>Hart et al. 2025, figure 1: contours of the loudest level around the Starship pad.</summary>
    [Theory]
    [InlineData(1_000.0, 145.4)]
    [InlineData(2_000.0, 139.4)]
    [InlineData(5_000.0, 131.4)]
    public void StarshipReachesTheMappedLevels(double distanceM, double publishedDb) =>
        Assert.InRange(MaximumGroundLevelDb(Liftoff(Starship), distanceM), publishedDb - 1.0, publishedDb + 1.0);

    /// <summary>Gee et al. 2024, table 1: Falcon 9 measured 12.9 dB below Starship at 10 km.</summary>
    [Fact]
    public void StarshipIsLouderThanFalcon9ByTheMeasuredDifference() =>
        Assert.InRange(MaximumGroundLevelDb(Liftoff(Starship), 10_000.0)
            - MaximumGroundLevelDb(Liftoff(Falcon9), 10_000.0), 11.0, 15.0);

    [Fact]
    public void PowerFollowsThrustSpeedAndEngineCount()
    {
        double thirtyThree = LaunchAcoustics.SoundPowerW(33 * 2.25e6, 3_110.0);
        double three = LaunchAcoustics.SoundPowerW(3 * 2.25e6, 3_110.0);
        Assert.InRange(PowerLevelDb(thirtyThree) - PowerLevelDb(three), 9.9, 10.9);
        Assert.InRange(PowerLevelDb(Liftoff(Starship).SoundPowerW) - PowerLevelDb(Liftoff(Redstone).SoundPowerW),
            22.0, 28.0);
    }

    [Theory]
    [InlineData(186.0)]
    [InlineData(1_900.0)]
    [InlineData(9_800.0)]
    public void LevelFallsSixDecibelsPerDoubling(double distanceM)
    {
        double At(double r) => LaunchAcoustics.LevelDb(LaunchAcoustics.ReceivedMeanSquarePa2(
            1e8, r, 1.0, SeaLevelDensity, SeaLevelDensity, SoundSpeed));
        Assert.InRange(At(distanceM) - At(2.0 * distanceM), 5.5, 6.5);
    }

    [Fact]
    public void ThereIsNoSoundWithoutAirAtBothEnds()
    {
        Assert.Equal(0.0, LaunchAcoustics.ReceivedMeanSquarePa2(1e8, 100.0, 1.0, 0.0, 0.0, SoundSpeed));
        Assert.Equal(0.0, LaunchAcoustics.ReceivedMeanSquarePa2(1e8, 100.0, 1.0, 0.0, SeaLevelDensity, SoundSpeed));
        Assert.Equal(0.0, LaunchAcoustics.PlaybackGain(0.0, 0.0));
    }

    /// <summary>AIAA 2026-3443: the lobe peaks 5 dB above the mean at 64°, 3 dB down at 48° and 79°.</summary>
    [Fact]
    public void DirectivityHasTheMeasuredLobeAndCreatesNoPower()
    {
        double Db(double degrees) =>
            10.0 * Math.Log10(LaunchAcoustics.Directivity(Math.Cos(degrees * Math.PI / 180.0)));
        Assert.InRange(Db(64.0), 4.5, 5.5);
        Assert.InRange(Db(64.0) - Db(48.0), 1.5, 4.5);
        Assert.InRange(Db(64.0) - Db(79.0), 1.5, 4.5);

        double sum = 0.0;
        const int steps = 20_000;
        for (int i = 0; i < steps; i++) sum += LaunchAcoustics.Directivity(-1.0 + (i + 0.5) * 2.0 / steps);
        Assert.InRange(sum / steps, 0.97, 1.03);
    }

    /// <summary>ISO 9613-2, table 2, 15 °C: the range between 50 % and 80 % relative humidity, dB/km.</summary>
    [Theory]
    [InlineData(125.0, 0.3, 0.5)]
    [InlineData(1_000.0, 4.0, 4.3)]
    [InlineData(4_000.0, 23.7, 36.2)]
    public void AbsorptionLiesInsideTheStandardTable(double frequencyHz, double low, double high) =>
        Assert.InRange(LaunchAcoustics.AbsorptionDbPerM(frequencyHz) * 1_000.0, low, high);

    [Fact]
    public void AbsorptionCornerIsWhereThePathTakesThreeDecibels()
    {
        double corner = LaunchAcoustics.AbsorptionCornerHz(10_000.0);
        Assert.Equal(3.0, LaunchAcoustics.AbsorptionDbPerM(corner) * 10_000.0, 2);
        Assert.True(LaunchAcoustics.AbsorptionCornerHz(200.0) > 5.0 * corner);
    }

    [Fact]
    public void PlaybackKeepsTheOrderAndTheTotal()
    {
        for (double level = 30.0; level < 170.0; level += 5.0)
            Assert.True(LaunchAcoustics.PlaybackDbFs(level + 5.0) > LaunchAcoustics.PlaybackDbFs(level));
        double loud = LaunchAcoustics.MeanSquarePa2(140.0), quiet = LaunchAcoustics.MeanSquarePa2(120.0);
        double a = LaunchAcoustics.PlaybackGain(loud, loud + quiet), b = LaunchAcoustics.PlaybackGain(quiet, loud + quiet);
        Assert.Equal(LaunchAcoustics.PlaybackDbFs(LaunchAcoustics.LevelDb(loud + quiet)),
            10.0 * Math.Log10(a * a + b * b), 9);
        Assert.Equal(20.0, 20.0 * Math.Log10(a / b), 9);
    }

    public static TheoryData<string, double> CodeConstants() => new()
    {
        { "defaultAcousticEfficiency", LaunchAcoustics.DefaultAcousticEfficiency },
        { "peakDirectivityAngleDeg", LaunchAcoustics.PeakDirectivityAngleDeg },
        { "groundPressureFactor", LaunchAcoustics.GroundPressureFactor },
        { "peakStrouhal", LaunchAcoustics.PeakStrouhal },
    };

    [Theory]
    [MemberData(nameof(CodeConstants))]
    public void CodeConstantsMatchTheirRecords(string field, double codeValue) =>
        Assert.Equal(Registry.Require("launch-acoustics", field).Value, codeValue);

    [Fact]
    public void MeasuredEfficienciesMatchTheirRecords()
    {
        var models = EngineDefinitionCatalog.Load(Path.Combine(Data, "engines"),
            Path.Combine(Data, "engine_clusters"), Registry).Models;
        foreach (var model in models.Values.Where(m => m.AcousticEfficiency.HasValue))
            Assert.Equal(Registry.Require(model.Id, "acousticEfficiency").Value, model.AcousticEfficiency);
    }

    private static DirectoryInfo FindRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")))
            dir = dir.Parent;
        return dir ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
