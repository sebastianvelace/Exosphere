namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Physics;
using Exosphere.Simulation.Propulsion;
using Xunit;

public sealed class MercuryFriendship7Tests
{
    private static readonly DirectoryInfo Root = FindRepoRoot();

    [Fact]
    public void HistoricalVariantClosesAtlasAndSpacecraftPublishedMasses()
    {
        var variant = LoadVariant();
        var catalog = LoadParts();
        var assembly = variant.Build(catalog);
        var metrics = assembly.ComputeMetrics();
        var parts = assembly.Parts;

        Assert.Equal("Mercury-Atlas", variant.Family);
        Assert.Equal(new DateOnly(1962, 2, 20), variant.AsOfDate);
        Assert.Equal(8, parts.Count);
        Assert.True(assembly.ValidateForLaunch().CanLaunch);
        Assert.Equal(119_913.7, metrics.WetMass, 5);
        Assert.Equal(1_934.7, parts
            .Where(part => part.DefinitionId is
                "mercury_capsule_friendship7"
                or "mercury_retro_pack_friendship7"
                or "mercury_escape_tower_friendship7"
                or "mercury_atlas_separation_ring_ma6")
            .Sum(part =>
            {
                var definition = catalog[part.DefinitionId];
                return definition.MassDry
                    + definition.FuelCapacityLF
                    + definition.FuelCapacityOx
                    + definition.FuelCapacitySolid
                    + definition.FuelCapacityMono;
            }), 5);
        Assert.Equal(117_979.0, parts
            .Where(part => part.DefinitionId is
                "mercury_atlas_adapter_ma6"
                or "atlas_109d_propellant_stage_ma6"
                or "atlas_lr105_sustainer_ma6"
                or "atlas_lr89_booster_package_ma6")
            .Sum(part =>
            {
                var definition = catalog[part.DefinitionId];
                return definition.MassDry
                    + definition.FuelCapacityLF
                    + definition.FuelCapacityOx
                    + definition.FuelCapacitySolid
                    + definition.FuelCapacityMono;
            }), 5);
        Assert.Equal(1_641_380.0, metrics.SeaLevelThrust, 5);
        Assert.InRange(metrics.SeaLevelTwr, 1.39, 1.40);
        Assert.Equal(29.03, assembly.ToPartGraph().VehicleLength, 8);

        var engines = LoadEngines();
        Assert.Equal(
            687_250.0,
            engines.Models["atlas-lr89-ma6-1962"].RatedThrustSeaLevelN);
        Assert.Equal(
            266_880.0,
            engines.Models["atlas-lr105-ma6-1962"].RatedThrustSeaLevelN);
    }

    [Fact]
    public void StageAndHalfJettisonLeavesSustainerAndConservesMass()
    {
        var vessel = LoadVariant().Build(LoadParts()).ToVessel("Friendship 7");
        double initialMass = vessel.TotalMass;
        var package = vessel.Parts.Parts.Single(part =>
            part.Definition.HasVehicleRole("booster_engine_package"));

        Vessel? boosterPackage = vessel.DeployPayload(
            package.InstanceId,
            "Atlas booster package",
            new Vector3d(0.0, -0.8, 0.0));

        Assert.NotNull(boosterPackage);
        Assert.Equal(initialMass, vessel.TotalMass + boosterPackage!.TotalMass, 8);
        Assert.DoesNotContain(
            vessel.Parts.Parts,
            part => part.Definition.HasVehicleRole("booster_engine_package"));
        Assert.Contains(
            vessel.Parts.ActiveEngines,
            part => part.Definition.HasVehicleRole("sustainer_engine"));
        Assert.Single(vessel.Parts.ActiveEngines);
    }

    [Fact]
    public void MissionCrewSiteScheduleAndProvenanceAreHistorical()
    {
        var mission = LoadMission();
        var crew = CrewDefinition.LoadFromJson(Path.Combine(
            Root.FullName, "data", "crew", "john_h_glenn_jr_1962.json"));
        var sites = LaunchSite.LoadAllFromDirectory(
            Path.Combine(Root.FullName, "data", "launch_sites"));
        var provenance = DataProvenanceRegistry.LoadFromDirectory(
            Path.Combine(Root.FullName, "data", "provenance"));

        Assert.Equal(2, mission.Sequence);
        Assert.Equal(["mission-freedom7-1961"], mission.PrerequisiteMissionIds);
        Assert.Equal("John H. Glenn Jr.", crew.CreateMember().FullName);
        Assert.Equal(28.4911, sites["cape_canaveral_lc14"].Latitude, 4);
        Assert.Equal(-80.5465, sites["cape_canaveral_lc14"].Longitude, 4);
        Assert.Equal(129.6, MercuryAtlasFlightProfile.BoosterEngineCutoffSeconds);
        Assert.Equal(153.3, MercuryAtlasFlightProfile.TowerJettisonSeconds);
        Assert.Equal(301.4, MercuryAtlasFlightProfile.SustainerEngineCutoffSeconds);
        Assert.Equal(303.6, MercuryAtlasFlightProfile.SpacecraftSeparationSeconds);
        Assert.Equal(16_388.0, MercuryAtlasFlightProfile.RetroSequenceSeconds);
        Assert.Equal(17_723.0, MercuryAtlasFlightProfile.HistoricalSplashdownSeconds);

        provenance.RequireFields(
            "mercury-atlas6-friendship7-1962-02-20",
            "atlasLaunchMassKg",
            "completeStackMassKg",
            "dimensionsM",
            "stageAndHalfSequence",
            "componentMassAllocation");
        provenance.RequireFields(
            "mission-friendship7-1962",
            "missionIdentity",
            "historicalOrbit",
            "historicalDurationS",
            "historicalSpeedMps",
            "historicalEvents",
            "objectiveEnvelope");
        Assert.Equal(
            ProvenanceStatus.Published,
            provenance.Require(
                "mission-friendship7-1962", "historicalOrbit").Status);
    }

    [Fact]
    public void OrbitMetricRoundTripAndEvaluatorRequireThreeRevolutions()
    {
        var director = new MissionDirector(LoadMission());
        director.Observe(Snapshot(0, "PRE_LAUNCH"));
        director.Observe(Snapshot(
            304,
            "ORBIT",
            altitudeM: 161_000,
            speedMps: 7_843,
            completedOrbits: 0.0));
        director.Observe(Snapshot(
            16_388,
            "RETRO_BURN",
            altitudeM: 261_140,
            speedMps: 7_843,
            completedOrbits: 3.02));

        var restored = new MissionDirector(
            LoadMission(), director.CaptureState());
        restored.Observe(Snapshot(
            17_723,
            "LANDED",
            gForce: 7.7,
            completedOrbits: 3.02,
            splashdown: true));
        MissionDebrief debrief = restored.FinalizeMission();

        Assert.Equal(3.02, restored.Evidence.CompletedOrbits, 8);
        Assert.Equal(3.02, debrief.NumericEvidence["completedOrbits"], 8);
        Assert.Equal(MissionOutcome.Success, debrief.Outcome);
        Assert.True(debrief.Objectives.Single(
            result => result.Id == "complete-three-orbits").Passed);
    }

    [Trait("FidelityGate", "F1")]
    [Trait("GateKind", "historical")]
    private static MissionTelemetrySnapshot Snapshot(
        double time,
        string phase,
        double altitudeM = 0.0,
        double speedMps = 0.0,
        double gForce = 1.0,
        double completedOrbits = 0.0,
        bool splashdown = false) => new()
    {
        MissionTimeSeconds = time,
        Phase = phase,
        AltitudeM = altitudeM,
        SurfaceSpeedMps = speedMps,
        InertialSpeedMps = speedMps,
        GForce = gForce,
        CompletedOrbits = completedOrbits,
        CrewAlive = true,
        Splashdown = splashdown,
    };

    private static VehicleVariantDefinition LoadVariant() =>
        VehicleVariantDefinition.LoadFromJson(Path.Combine(
            Root.FullName,
            "data",
            "vehicles",
            "mercury_atlas6_friendship7_1962.json"));

    private static MissionDefinition LoadMission() =>
        MissionDefinition.LoadFromJson(Path.Combine(
            Root.FullName,
            "data",
            "missions",
            "friendship7_1962.json"));

    private static PartCatalog LoadParts() =>
        PartCatalog.LoadFromDirectory(Path.Combine(
            Root.FullName, "data", "parts"));

    private static EngineDefinitionCatalog LoadEngines()
    {
        string data = Path.Combine(Root.FullName, "data");
        return EngineDefinitionCatalog.Load(
            Path.Combine(data, "engines"),
            Path.Combine(data, "engine_clusters"),
            DataProvenanceRegistry.LoadFromDirectory(
                Path.Combine(data, "provenance")));
    }

    private static DirectoryInfo FindRepoRoot()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory != null)
        {
            if (File.Exists(Path.Combine(
                    directory.FullName, "ExosphereSimulation.sln")))
                return directory;
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Could not locate repository root.");
    }
}
