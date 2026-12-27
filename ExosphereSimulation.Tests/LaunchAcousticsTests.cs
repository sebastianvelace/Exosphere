namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Acoustics;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Math;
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

    private static double PowerLevelDb(double watts) => 10.0 * System.Math.Log10(watts / 1e-12);

    /// <summary>The first stage of a catalogue vehicle at full thrust on its pad.</summary>
    internal static EngineExhaust Liftoff(string variantFile)
    {
        var vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(Data, "vehicles", variantFile))
            .Build(Catalog).ToVessel(variantFile);
        foreach (var engine in vessel.Parts.ActiveEngines)
            for (int i = 0; i < 200; i++) engine.AdvanceEngineRuntime(1.0, 0.05);
        return EngineExhaust.Sample(vessel.Parts, SeaLevelPa);
    }

    /// <summary>The loudest moment of a launch at a microphone on the ground: the lobe points at it.</summary>
    internal static Roar LoudestOnGround(EngineExhaust exhaust, double distanceM)
    {
        double angle = LaunchAcoustics.PeakDirectivityAngleDeg * System.Math.PI / 180.0;
        var plume = new PlumeState(0.0, Vector3d.Zero, Vector3d.Zero,
            new Vector3d(System.Math.Cos(angle), System.Math.Sin(angle), 0.0), 0.0, SeaLevelDensity, exhaust);
        return plume.HeardAt(new Vector3d(distanceM, 0.0, 0.0), SeaLevelDensity, SoundSpeed, microphoneOnGround: true);
    }

    private static double MaximumGroundLevelDb(EngineExhaust exhaust, double distanceM) =>
        LaunchAcoustics.LevelDb(LoudestOnGround(exhaust, distanceM).MeanSquarePa2);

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
            10.0 * System.Math.Log10(LaunchAcoustics.Directivity(System.Math.Cos(degrees * System.Math.PI / 180.0)));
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
        // Strong sound keeps its highs over the same path.
        Assert.Equal(corner, LaunchAcoustics.PathCornerHz(10_000.0, 1.0));
        Assert.Equal(480.0, LaunchAcoustics.PathCornerHz(10_000.0, 40.0));
    }

    [Fact]
    public void PlaybackKeepsTheOrderAndTheTotal()
    {
        for (double level = 30.0; level < 170.0; level += 5.0)
            Assert.True(LaunchAcoustics.PlaybackDbFs(level + 5.0) > LaunchAcoustics.PlaybackDbFs(level));
        double loud = LaunchAcoustics.MeanSquarePa2(140.0), quiet = LaunchAcoustics.MeanSquarePa2(120.0);
        double a = LaunchAcoustics.PlaybackGain(loud, loud + quiet), b = LaunchAcoustics.PlaybackGain(quiet, loud + quiet);
        Assert.Equal(LaunchAcoustics.PlaybackDbFs(LaunchAcoustics.LevelDb(loud + quiet)),
            10.0 * System.Math.Log10(a * a + b * b), 9);
        Assert.Equal(20.0, 20.0 * System.Math.Log10(a / b), 9);
    }

    /// <summary>What a vehicle climbing straight up sounds like, near sea level.</summary>
    private static Soundscape Ascent(EngineExhaust exhaust, ListenerPlace place, double lengthM, double heightM,
        double speedMps)
    {
        var plume = PlumeState.At(0.0, Vector3d.Up * heightM, Vector3d.Up * speedMps, -Vector3d.Up, heightM,
            SeaLevelDensity, exhaust);
        double mach = speedMps / SoundSpeed;
        var roar = Soundscape.Aboard(
            plume.HeardAt(Vector3d.Up * (heightM + lengthM), SeaLevelDensity, SoundSpeed), place, mach);
        return Soundscape.Hear(place, roar, exhaust.SoundPowerW, 0.5 * SeaLevelDensity * speedMps * speedMps,
            mach, 0.0, SeaLevelDensity, heightM);
    }

    private static double PlaybackDb(Soundscape sound) =>
        LaunchAcoustics.PlaybackDbFs(LaunchAcoustics.LevelDb(sound.Total));

    /// <summary>
    /// Apollo 11's crew reported severe noise until the tower was clear, about 12 s, and quiet after it.
    /// Heights and speeds are those of each vehicle 15 s after liftoff.
    /// </summary>
    [Theory]
    [InlineData(Starship, 123.0, 640.0, 86.0)]
    [InlineData("apollo11_saturn5_as506_1969.json", 110.0, 250.0, 40.0)]
    public void TheCabinQuietensOnceTheTowerIsClear(string variant, double lengthM, double heightM, double speedMps)
    {
        var exhaust = Liftoff(variant);
        double liftoff = PlaybackDb(Ascent(exhaust, ListenerPlace.Cabin, lengthM, 5.0, 0.0));
        double later = PlaybackDb(Ascent(exhaust, ListenerPlace.Cabin, lengthM, heightM, speedMps));
        Assert.True(liftoff - later >= 6.0, $"{liftoff:F1} to {later:F1} dBFS");

        // In orbit the fans remain, 20 to 40 dB under the launch.
        double orbit = PlaybackDb(Soundscape.Hear(ListenerPlace.Cabin, default, 0.0, 0.0, 0.0, 0.0, 0.0, 300_000.0));
        Assert.InRange(liftoff - orbit, 20.0, 40.0);
    }

    [Fact]
    public void AVacuumIsSilentOutsideWithEnginesOnOrOff()
    {
        var exhaust = Liftoff(Starship);
        var plume = PlumeState.At(0.0, Vector3d.Zero, Vector3d.Zero, -Vector3d.Up, 100_000.0, 0.0, exhaust);
        var roar = plume.HeardAt(new Vector3d(100.0, 0.0, 0.0), 0.0, 0.0);
        foreach (double watts in new[] { 0.0, exhaust.SoundPowerW })
        {
            var outside = Soundscape.Hear(ListenerPlace.Outside, roar, watts, 0.0, 0.0, 0.0, 0.0, 2.0);
            Assert.Equal(0.0, outside.Total);
            Assert.Equal(0.0, outside.Gain(outside.Engine));
        }
        var hull = Soundscape.Hear(ListenerPlace.Hull, roar, exhaust.SoundPowerW, 0.0, 0.0, 0.0, 0.0, 2.0);
        Assert.True(hull.Structure > 0.0 && hull.Engine == 0.0 && hull.Ambience == 0.0);
    }

    /// <summary>The flow along the skin fades with distance from outside, and a microphone on the skin has all of it.</summary>
    [Fact]
    public void AirflowNoiseBelongsToTheVehicle()
    {
        double At(ListenerPlace place, double lengths) => LaunchAcoustics.LevelDb(Soundscape.Hear(
            place, default, 0.0, 30_000.0, 0.8, 0.0, SeaLevelDensity, 5_000.0, lengths).Airflow);
        Assert.InRange(At(ListenerPlace.Hull, 0.0), 135.0, 145.0);
        Assert.Equal(6.0, At(ListenerPlace.Outside, 80.0) - At(ListenerPlace.Outside, 160.0), 0.2);
        // Close by, only what the boundary layer radiates: 0.4 against 2.6 wall shear stresses at Mach 2.5.
        Assert.Equal(20.0 * System.Math.Log10(2.6 / 0.4),
            At(ListenerPlace.Hull, 0.0) - At(ListenerPlace.Outside, 0.0), 0.5);
    }

    [Fact]
    public void TheVehicleOutrunsItsOwnRoarAtMachOne()
    {
        Assert.Equal(1.0, Soundscape.CaughtUpShare(0.0));
        Assert.InRange(10.0 * System.Math.Log10(Soundscape.CaughtUpShare(0.9)), -20.1, -19.9);
        Assert.Equal(0.0, Soundscape.CaughtUpShare(1.0));
        Assert.Equal(0.0, Soundscape.CaughtUpShare(3.0));
    }

    /// <summary>Apollo 11: a quiet entry. Peak load of a lunar return, about 25 kPa at Mach 25.</summary>
    [Fact]
    public void ACapsuleEntryStaysNearTheCabinFans()
    {
        var entry = Soundscape.Hear(ListenerPlace.Cabin, default, 0.0, 25_000.0, 25.0, 1.0, 1e-4, 60_000.0);
        Assert.InRange(LaunchAcoustics.LevelDb(entry.Total) - Soundscape.MachineryDb, 0.0, 12.0);
    }

    public static TheoryData<string, double> CodeConstants() => new()
    {
        { "defaultAcousticEfficiency", LaunchAcoustics.DefaultAcousticEfficiency },
        { "peakDirectivityAngleDeg", LaunchAcoustics.PeakDirectivityAngleDeg },
        { "groundPressureFactor", LaunchAcoustics.GroundPressureFactor },
        { "peakStrouhal", LaunchAcoustics.PeakStrouhal },
        { "sourceRegionDiameters", PlumeState.SourceRegionDiameters },
        { "shockCornerHzPerPa", LaunchAcoustics.ShockCornerHzPerPa },
        { "maximumShockShare", LaunchAcoustics.MaximumShockShare },
        { "crackleOnset", LaunchAcoustics.CrackleOnset },
        { "crackleSaturation", LaunchAcoustics.CrackleSaturation },
        { "shocksPerPeakPeriod", RocketNoiseSynth.ShocksPerPeakPeriod },
        { "audibleFloorHz", LaunchAcoustics.AudibleFloorHz },
        { "radiatedAirflowRatio", Soundscape.RadiatedAirflowRatio },
        { "structurePeakHz", Soundscape.StructurePeakHz },
        { "structureCornerHz", Soundscape.StructureCornerHz },
        { "hullLossDb", Soundscape.HullLossDb },
        { "structurePathLossDb", Soundscape.StructurePathLossDb },
        { "machineryDb", Soundscape.MachineryDb },
        { "siteAmbienceDb", Soundscape.SiteAmbienceDb },
        { "plasmaRoarDb", Soundscape.PlasmaRoarDb },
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
