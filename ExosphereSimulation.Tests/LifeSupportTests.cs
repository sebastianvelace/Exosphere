namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Persistence;
using Exosphere.Simulation.Systems;
using System.IO;

/// <summary>
/// Crew consumables against the NASA baseline values (NASA/TP-2015-218570 Rev 2, table 3-31) and
/// against the loads the historical cabins declare.
/// </summary>
public sealed class LifeSupportTests
{
    private const double Day = 86_400.0;
    private const double Hour = 3_600.0;

    /// <summary>A roomy cabin whose loads no short test exhausts.</summary>
    internal static LifeSupportStores RoomyCabin { get; } = new(
        CabinVolumeM3: 10.0, OxygenKg: 200.0, WaterKg: 500.0, WaterProductionKgPerDay: 0.0,
        FoodKg: 300.0, Co2SorbentKg: 200.0);

    private static readonly string DataPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "../../../../data"));

    private static Vessel Build(params string[] partIds)
    {
        var catalog = PartCatalog.LoadFromDirectory(Path.Combine(DataPath, "parts"));
        var vessel = new Vessel("craft");
        foreach (string id in partIds) vessel.Parts.AddPart(new Exosphere.Simulation.Parts.Part(catalog.Parts[id]));
        return vessel;
    }

    private static Vessel ApolloCsm() => Build(
        "apollo11_command_module_csm107", "apollo11_service_module_csm107", "apollo11_sps_engine_csm107");

    private static LifeSupportSystem Aboard(Vessel vessel)
    {
        var system = new LifeSupportSystem();
        system.SetStores(LifeSupportStores.Of(vessel));
        return system;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void OneDayUsesTheBaselineAmountsPerPerson(int crew)
    {
        var system = new LifeSupportSystem();
        system.SetStores(RoomyCabin);
        for (int minute = 0; minute < 1_440; minute++) system.Tick(60.0, crew);

        double co2 = system.CO2Kg + RoomyCabin.Co2SorbentKg - system.Co2SorbentKg;
        AssertWithin(0.895, (RoomyCabin.OxygenKg - system.OxygenKg) / crew);
        AssertWithin(1.085, co2 / crew);
        AssertWithin(3.217 + 0.760, (RoomyCabin.WaterKg - system.WaterKg) / crew);
        AssertWithin(0.800, (RoomyCabin.FoodKg - system.FoodKg) / crew);
        Assert.False(system.CO2Alert);

        static void AssertWithin(double published, double used) =>
            Assert.InRange(used, 0.8 * published, 1.2 * published);
    }

    [Fact]
    public void ApolloStoresKeepThreeAliveForTheFlightOfApollo11()
    {
        var system = Aboard(ApolloCsm());
        double highest = 0.0;
        for (int minute = 0; minute < 195 * 60; minute++)
        {
            system.Tick(60.0, crewCount: 3);
            highest = System.Math.Max(highest, system.CO2PressurePa);
            Assert.False(system.CO2Alert || system.OxygenAlert, $"alert at {minute / 60.0:F1} h");
        }
        Assert.True(system.CrewAlive);
        // SP-368: the reading seldom passed 3 mm Hg in flight.
        Assert.InRange(highest, 50.0, 400.0);
        Assert.True(system.WaterFraction > 0.9, "the fuel cells keep the potable tank full");
        Assert.True(system.FoodKg > 0.0);
    }

    [Fact]
    public void WithoutLithiumHydroxideTheCabinReachesTheAlertInAboutAnHourAndThenKills()
    {
        var spent = LifeSupportStores.Of(ApolloCsm()) with { Co2SorbentKg = 0.0 };
        var system = new LifeSupportSystem();
        system.SetStores(spent);
        double expected = system.GetNextAlertDeadlineSeconds(crewCount: 3)!.Value;
        double alert = 0.0, death = 0.0;
        for (int second = 1; second < 24 * Hour && system.CrewAlive; second++)
        {
            system.Tick(1.0, crewCount: 3);
            if (alert == 0.0 && system.CO2Alert) alert = second;
            if (!system.CrewAlive) death = second;
        }
        Assert.InRange(alert, expected - 1.0, expected + 2.0);
        Assert.InRange(alert, 0.5 * Hour, 2.0 * Hour);
        Assert.InRange(death, 9.0 * alert, 11.0 * alert);
    }

    [Fact]
    public void TheResultDoesNotDependOnTheLengthOfTheStep()
    {
        var fine = Aboard(ApolloCsm());
        var coarse = Aboard(ApolloCsm());
        for (int second = 0; second < 12 * Hour; second++) fine.Tick(1.0, crewCount: 3);
        coarse.Tick(12 * Hour, crewCount: 3);
        Assert.Equal(fine.OxygenKg, coarse.OxygenKg, 9);
        Assert.Equal(fine.CO2Kg, coarse.CO2Kg, 9);
        Assert.Equal(fine.Co2SorbentKg, coarse.Co2SorbentKg, 9);
    }

    [Fact]
    public void AnEmptyCabinAndAnUncrewedStageUseNothing()
    {
        var csm = Aboard(ApolloCsm());
        LifeSupportState before = csm.CaptureState();
        csm.Tick(30.0 * Day, crewCount: 0);
        Assert.Equal(before.OxygenKg, csm.OxygenKg);
        Assert.Equal(before.FoodKg, csm.FoodKg);
        Assert.Equal(0.0, csm.CO2Kg);
        Assert.Null(csm.GetNextAlertDeadlineSeconds(crewCount: 0));

        Vessel starship = Build("starship_v3_command_flight12");
        CabinCrew.Seat(starship);
        Assert.Empty(starship.Crew);
        Assert.Equal(default, LifeSupportStores.Of(starship));
        Assert.Equal(default, LifeSupportStores.Of(Build("apollo11_service_module_csm107")));
    }

    [Theory]
    [InlineData("apollo8_command_module_csm103", 3)]
    [InlineData("apollo11_command_module_csm107", 3)]
    [InlineData("apollo11_lm5_ascent_stage", 2)]
    [InlineData("gemini8_reentry_module", 2)]
    [InlineData("mercury_capsule_friendship7", 1)]
    [InlineData("mercury_capsule_freedom7", 1)]
    [InlineData("command_pod_mk1", 1)]
    public void AFreeFlightCabinCarriesItsCrewOnce(string part, int seats)
    {
        Vessel vessel = Build(part);
        CabinCrew.Seat(vessel);
        CabinCrew.Seat(vessel);
        Assert.Equal(seats, vessel.Crew.Count);
        Assert.Equal(seats, vessel.Crew.Select(member => member.Id).Distinct().Count());
    }

    /// <summary>The hours each crew really spent on the stores its cabin declares.</summary>
    [Theory]
    [InlineData(147.0, 3, "apollo8_command_module_csm103", "apollo8_service_module_csm103")]
    [InlineData(22.0, 2, "apollo11_lm5_ascent_stage", "apollo11_lm5_descent_stage")]
    [InlineData(10.7, 2, "gemini8_reentry_module")]
    [InlineData(4.93, 1, "mercury_capsule_friendship7")]
    public void EachCabinOutlastsItsFlight(double hours, int crew, params string[] parts)
    {
        var system = Aboard(Build(parts));
        for (int minute = 0; minute < hours * 60.0; minute++) system.Tick(60.0, crew);
        Assert.True(system.CrewAlive);
        Assert.False(system.CO2Alert || system.OxygenAlert);
    }

    [Fact]
    public void TheEntryIsFlownOnWhatTheCommandModuleKeeps()
    {
        var system = Aboard(ApolloCsm());
        system.Tick(195.0 * Hour, crewCount: 3);
        double sorbent = system.Co2SorbentKg;
        var alone = LifeSupportStores.Of(Build("apollo11_command_module_csm107"));
        system.SetStores(alone);
        Assert.Equal(alone.OxygenKg, system.OxygenKg);
        Assert.Equal(sorbent, system.Co2SorbentKg);
        system.Tick(1.0 * Hour, crewCount: 3);
        Assert.False(system.OxygenAlert);
    }

    [Fact]
    public void CrewLossReachesTheMissionEvidence()
    {
        Vessel vessel = ApolloCsm();
        CabinCrew.Seat(vessel);
        string[] crew = vessel.Crew.Select(member => member.Id).ToArray();
        Assert.True(CabinCrew.AreAlive(crew, [vessel]));

        var system = new LifeSupportSystem();
        system.SetStores(LifeSupportStores.Of(vessel) with { OxygenKg = 1.0 });
        system.Tick(12.0 * Hour, vessel.Crew.Count);
        Assert.False(system.CrewAlive);
        CabinCrew.RecordLoss(vessel);

        Assert.False(CabinCrew.AreAlive(crew, [vessel]));
        var evidence = new MissionEvidence();
        evidence.Observe(new MissionTelemetrySnapshot { Phase = "ORBIT", CrewAlive = CabinCrew.AreAlive(crew, [vessel]) });
        Assert.Equal(0.0, evidence.MetricValue(MissionMetric.CrewAlive));
    }

    [Fact]
    public void ASaveWithTheOldFixedStoresLoadsWithTheCabinsOwn()
    {
        // Schema 1 as the game wrote it, with the crew it had killed in 9 h.
        const string legacy = """
            {"SchemaVersion":1,"VesselId":"craft","SimulationTime":30.0,
             "LifeSupport":{"OxygenKg":115.7,"CO2Kg":50.0,"WaterKg":470.0,"FoodKg":291.0,"CrewAlive":false}}
            """;
        var state = System.Text.Json.JsonSerializer.Deserialize<VesselSystemsState>(legacy)!;
        state.Validate();
        var runtime = new VesselSystemsRuntime("craft");
        runtime.RestoreState(state);
        runtime.LifeSupport.SetStores(LifeSupportStores.Of(ApolloCsm()));
        Assert.Equal(30.0, runtime.SimulationTime);
        Assert.True(runtime.LifeSupport.CrewAlive);
        Assert.Equal(78.29 + 3.039, runtime.LifeSupport.OxygenKg, 9);

        var rewritten = System.Text.Json.JsonSerializer.Deserialize<VesselSystemsState>(
            System.Text.Json.JsonSerializer.Serialize(runtime.CaptureState()))!;
        rewritten.Validate();
        Assert.Equal(VesselSystemsState.CurrentSchemaVersion, rewritten.SchemaVersion);
        Assert.Equal(runtime.LifeSupport.Stores, rewritten.LifeSupport.Stores);
    }

    [Theory]
    [InlineData("oxygenKgPerCrewDay", LifeSupportSystem.OxygenKgPerCrewDay)]
    [InlineData("co2KgPerCrewDay", LifeSupportSystem.CO2KgPerCrewDay)]
    [InlineData("waterKgPerCrewDay", LifeSupportSystem.WaterKgPerCrewDay)]
    [InlineData("foodKgPerCrewDay", LifeSupportSystem.FoodKgPerCrewDay)]
    [InlineData("scrubberFlowM3PerCrewS", LifeSupportSystem.ScrubberFlowM3PerCrewS)]
    [InlineData("co2AlertPressurePa", LifeSupportSystem.CO2AlertPressurePa)]
    [InlineData("co2LethalPressurePa", LifeSupportSystem.CO2LethalPressurePa)]
    public void EveryConstantMatchesItsRecord(string field, double value)
    {
        var registry = DataProvenanceRegistry.LoadFromDirectory(Path.Combine(DataPath, "provenance"));
        Assert.Equal(registry.Require("life-support", field).Value, value);
    }
}
