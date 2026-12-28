namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Data;
using Exosphere.Simulation.Propulsion;
using Exosphere.Simulation.Visual;
using Xunit;

/// <summary>The drawn flames follow the nozzle, the propellants and the air as documented.</summary>
public sealed class ExhaustFlameTests
{
    private const double SeaLevelPa = 101_325.0;
    private const double At28Km = 1_616.0, At45Km = 149.1;

    private static readonly DirectoryInfo Root = FindRepoRoot();
    private static readonly DataProvenanceRegistry Registry =
        DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Root.FullName, "data", "provenance"));
    private static readonly EngineDefinitionCatalog Catalog =
        EngineDefinitionCatalog.Load(Path.Combine(Root.FullName, "data", "engines"),
            Path.Combine(Root.FullName, "data", "engine_clusters"), Registry);

    public static TheoryData<string, string, double> CodeConstants()
    {
        var rows = new TheoryData<string, string, double>
        {
            { "exhaust-flame", "fullGlowPa", ExhaustFlame.FullGlowPa },
            { "exhaust-flame", "noGlowPa", ExhaustFlame.NoGlowPa },
            { "exhaust-flame", "vacuumLengthPerDiameter", ExhaustFlame.VacuumLengthPerDiameter },
            { "exhaust-flame", "airSlope", ExhaustFlame.AirSlope },
            { "exhaust-flame", "vacuumSlope", ExhaustFlame.VacuumSlope },
            { "exhaust-flame", "typicalChamberPa", ExhaustFlame.TypicalChamberPa },
            { "exhaust-flame", "separatedSlope", ExhaustFlame.SeparatedSlope },
            { "exhaust-flame", "separatedOpacity", ExhaustFlame.SeparatedOpacity },
            { "exhaust-flame", "separatedGlow", ExhaustFlame.SeparatedGlow },
        };
        foreach (var p in ExhaustFlame.All)
        {
            rows.Add("flame-" + p.Id, "lengthPerDiameter", p.LengthPerDiameter);
            rows.Add("flame-" + p.Id, "widthPerDiameter", p.WidthPerDiameter);
            rows.Add("flame-" + p.Id, "opacity", p.Opacity);
            rows.Add("flame-" + p.Id, "vacuumOpacity", p.VacuumOpacity);
            rows.Add("flame-" + p.Id, "diamondContrast", p.DiamondContrast);
        }
        return rows;
    }

    [Theory]
    [MemberData(nameof(CodeConstants))]
    public void CodeConstantMatchesItsProvenanceRecord(string dataId, string field, double codeValue) =>
        Assert.Equal(codeValue, Registry.Require(dataId, field).Value);

    [Fact]
    public void EveryEngineHasAFlame() =>
        Assert.All(Catalog.Models.Values, engine => Assert.Contains(ExhaustFlame.PropellantOf(engine), ExhaustFlame.All));

    /// <summary>Boeing D5-15796-1, 4.1.1: three quarters of a nozzle diameter of dark gas, on the F-1 only.</summary>
    [Fact]
    public void OnlyTheF1RunsDarkBeforeItsFlameFront()
    {
        Assert.All(Catalog.Models.Values, engine => Assert.Equal(
            engine.Id.StartsWith("f1-") ? Registry.Require(engine.Id, "flameFrontOffsetM").Value!.Value : 0.0,
            engine.FlameFrontOffsetM));
        var f1 = Catalog.Models["f1-as506-1969"];
        Assert.Equal(0.75, f1.FlameFrontOffsetM / f1.BellExitDiameterM!.Value, 3);
    }

    /// <summary>Boeing figure 4-2 at 45 s: at least 380 m long and up to 34 m wide.</summary>
    [Fact]
    public void TheSaturnFlameHasTheSizeOfTheTrackingPhotograph()
    {
        var flame = Flame("f1-five-as506-1969", 61_600.0);
        Assert.InRange(flame.LengthM, 370.0, 400.0);
        Assert.InRange(2.0 * flame.RadiusAt(150.0), 27.0, 35.0);
    }

    [Theory]
    [InlineData("falcon9-block5-octaweb-2025", 100.0, 160.0)]
    [InlineData("newglenn-7x2-be4-seven-2026", 50.0, 90.0)]
    public void BigClustersHaveLongerFlamesThanTheSixteenMetresOfBefore(string cluster, double least, double most) =>
        Assert.InRange(Flame(cluster, SeaLevelPa).LengthM, least, most);

    [Fact]
    public void ClearPlumesStopAtMostAQuarterOfTheLightThatTheF1Does()
    {
        double f1 = Opacity(Flame("f1-five-as506-1969", SeaLevelPa));
        Assert.True(Opacity(Flame("titan2-lr87-glv8-1966", SeaLevelPa)) <= 0.25 * f1);
        foreach (string cluster in new[] { "j2-five-sii-as506-1969", "apollo-sps-single-csm107-1969", "lm-dps-single-lm5-1969" })
        {
            Assert.True(Opacity(Flame(cluster, SeaLevelPa)) <= 0.25 * f1, cluster);
            Assert.True(Opacity(Flame(cluster, 0.0)) <= 0.25 * f1, cluster);
        }
    }

    [Fact]
    public void TheGlowLastsTo28KmAndIsGoneBy40Km()
    {
        Assert.Equal(1.0, ExhaustFlame.Glow(SeaLevelPa));
        Assert.InRange(ExhaustFlame.Glow(At28Km), 0.95, 1.0);
        Assert.InRange(ExhaustFlame.Glow(664.0), 0.3, 0.7);   // 34 km, half way through the graying
        Assert.Equal(0.0, ExhaustFlame.Glow(At45Km));
        Assert.Equal(0.0, ExhaustFlame.Glow(0.0));
    }

    [Fact]
    public void ThePlumeOpensAsTheAirThinsAndShrinksWithThrottle()
    {
        var engine = Catalog.Models["f1-as506-1969"];
        ExhaustFlame.Shape At(double pa, double throttle = 1.0) => ExhaustFlame.Of(engine, 5.0, 3.556, 6.4, pa, throttle);
        Assert.True(At(At45Km).FullRadiusM > 2.0 * At(SeaLevelPa).FullRadiusM);
        Assert.True(At(SeaLevelPa, 0.5).LengthM < 0.8 * At(SeaLevelPa).LengthM);
        Assert.Equal(6.4, At(0.0).RadiusAt(0.0), 6);
        Assert.True(double.IsFinite(At(0.0).FullRadiusM));
    }

    /// <summary>Deere et al. (NTRS 20110004015), table 1 and text: 3 m at 20 km, 15 m at 40 km, 33 m at 60 km.</summary>
    [Fact]
    public void ExhaustClimbsApollo11AsFarAsTheTrackingFilmShows()
    {
        var flow = Catalog.Clusters["f1-five-as506-1969"].SeparatedFlow!;
        Assert.Equal(0.0, flow.ReachM(15_000.0));
        Assert.Equal(3.0, flow.ReachM(20_000.0), 6);
        Assert.InRange(flow.ReachM(40_000.0), 13.5, 16.5);
        Assert.InRange(flow.ReachM(60_000.0), 29.7, 36.3);
        Assert.Equal(flow.ReachM(60_000.0), flow.ReachM(66_000.0));
    }

    [Fact]
    public void OnlyTheFilmedSaturnsHaveSeparatedFlow() => Assert.Equal(
        ["f1-five-as503-1968", "f1-five-as506-1969"],
        Catalog.Clusters.Values.Where(c => c.SeparatedFlow != null).Select(c => c.Id).Order());

    [Fact]
    public void SeparatedFlowHugsTheHullAtItsFrontAndOpensTowardsTheBase()
    {
        var flow = ExhaustFlame.Separated(5.05, 36.0);
        Assert.InRange(flow.RadiusAt(0.0), 5.05, 5.15);
        Assert.InRange((flow.RadiusAt(36.0) - flow.RadiusAt(0.0)) / 36.0, 0.15, 0.30);
        Assert.True(flow.LengthM > 36.0);
    }

    private static double Opacity(ExhaustFlame.Shape flame) => 1.0 - Math.Exp(-flame.OpticalDepth);

    private static ExhaustFlame.Shape Flame(string clusterId, double ambientPa)
    {
        var cluster = Catalog.Clusters[clusterId];
        var engine = Catalog.Models[cluster.EngineModelId];
        double exit = engine.BellExitDiameterM!.Value;
        double start = cluster.Engines.Max(e => e.Position.Magnitude) + 0.5 * exit;
        return ExhaustFlame.Of(engine, cluster.Engines.Count, exit, start, ambientPa, 1.0);
    }

    private static DirectoryInfo FindRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")))
            dir = dir.Parent;
        return dir ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
