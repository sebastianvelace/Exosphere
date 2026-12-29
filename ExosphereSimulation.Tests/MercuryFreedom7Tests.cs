namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Propulsion;
using Xunit;

public sealed class MercuryFreedom7Tests
{
    private static readonly DirectoryInfo Root = FindRepoRoot();
    [Fact]
    public void HistoricalVariantClosesPublishedMassDimensionsAndA7Thrust()
    {
        var variant = LoadVariant();
        var assembly = variant.Build(LoadParts());
        var metrics = assembly.ComputeMetrics();
        var graph = assembly.ToPartGraph();

        Assert.Equal("Mercury-Redstone", variant.Family);
        Assert.Equal(new DateOnly(1961, 5, 5), variant.AsOfDate);
        Assert.Equal(7, assembly.Parts.Count);
        Assert.True(assembly.ValidateForLaunch().CanLaunch);
        Assert.Equal(29_931.0, metrics.WetMass, 5);
        // Launch weight less the A-7 propellant, 25 kg of attitude peroxide and the three retro grains.
        Assert.Equal(23_700.0 + 25.0 + 73.0, metrics.PropellantMass, 5);
        Assert.Equal(29_931.0 - metrics.PropellantMass, metrics.DryMass, 5);
        Assert.Equal(346_944.0, metrics.SeaLevelThrust, 5);
        Assert.InRange(metrics.SeaLevelTwr, 1.181, 1.183);
        Assert.Equal(25.3, graph.VehicleLength, 8);
        Assert.Equal(1.89, graph.MaximumDiameter, 8);

        var engines = LoadEngines();
        var engine = engines.Models["redstone-a7-mr3-1961"];
        Assert.Equal(346_944.0, engine.RatedThrustSeaLevelN);
        Assert.Equal("Ethyl alcohol/water", engine.Fuel);
        Assert.Equal("LOX", engine.Oxidizer);
        var feed = engines.Clusters["redstone-a7-single-mr3-1961"].FeedNetwork;
        Assert.Equal(engine.Fuel, feed.FuelResource);
        Assert.Equal(engine.Oxidizer, feed.OxidizerResource);
    }

    [Fact]
    public void CrewSiteAndEveryMercuryEstimateAreTraceable()
    {
        var crew = CrewDefinition.LoadFromJson(Path.Combine(
            Root.FullName, "data", "crew", "alan_b_shepard_jr_1961.json"));
        var sites = LaunchSite.LoadAllFromDirectory(
            Path.Combine(Root.FullName, "data", "launch_sites"));
        var provenance = LoadProvenance();

        Assert.Equal("Alan B. Shepard Jr.", crew.CreateMember().FullName);
        Assert.Equal(28.4399, sites["cape_canaveral_lc5"].Latitude, 4);
        Assert.Equal(-80.5736, sites["cape_canaveral_lc5"].Longitude, 4);
        provenance.RequireFields(
            "redstone-a7-mr3-1961",
            "propellantIdentity",
            "ratedThrustSeaLevelN",
            "ratedThrustVacuumN",
            "specificImpulseSeaLevelS",
            "specificImpulseVacuumS",
            "minimumThrottle",
            "performanceMap",
            "restartEnvelope",
            "thermalEnvelope",
            "gimbalEnvelope",
            "startupTransient",
            "shutdownTransient");
        provenance.RequireFields(
            "mercury-redstone3-freedom7-1961-05-05",
            "launchMassKg",
            "dimensionsM",
            "componentMassAllocation");
        provenance.RequireFields(
            "mercury_capsule_freedom7",
            "massDryKg",
            "integratedSpacecraftMassKg",
            "parachuteSequence",
            "parachuteDragAreaM2",
            "axialDragCoefficient");
        provenance.RequireFields(
            "mercury_retro_pack_freedom7",
            "massAndPropellantKg",
            "thrustAndBurn");
        provenance.RequireFields(
            "mercury_escape_tower_freedom7",
            "axialDragCoefficient");
        Assert.Equal(
            ProvenanceStatus.Published,
            provenance.Require(
                "redstone-a7-mr3-1961", "ratedThrustSeaLevelN").Status);
        Assert.Equal(
            ProvenanceStatus.Estimated,
            provenance.Require(
                "cape_canaveral_lc5", "geodeticLocation").Status);
    }

    [Fact]
    public void ScheduleAndPitchProgramAreThoseOfTheFlight()
    {
        Assert.Equal(142.0, MercuryRedstoneFlightProfile.MainEngineCutoffSeconds);
        Assert.Equal(152.5, MercuryRedstoneFlightProfile.SpacecraftSeparationSeconds);
        Assert.Equal(284.0, MercuryRedstoneFlightProfile.RetroAttitudeSeconds);
        Assert.Equal(315.0, MercuryRedstoneFlightProfile.RetrofireSeconds);
        Assert.Equal(6_705.6, MercuryRedstoneFlightProfile.DrogueDeployAltitudeM);
        Assert.Equal(3_048.0, MercuryRedstoneFlightProfile.MainDeployAltitudeM);
        Assert.Equal(90.0, MercuryRedstoneFlightProfile.ElevationDegrees(24.0));
        Assert.Equal(MercuryRedstoneFlightProfile.FinalElevationDegrees,
            MercuryRedstoneFlightProfile.ElevationDegrees(132.0), 10);
    }

    [Fact]
    public void BoosterAndEscapeTowerSeparationPreserveHistoricalCapsule()
    {
        var vessel = LoadVariant().Build(LoadParts()).ToVessel("Freedom 7");
        double initialMass = vessel.TotalMass;

        Vessel? booster = vessel.Stage();
        Assert.NotNull(booster);
        Assert.Equal(initialMass, vessel.TotalMass + booster!.TotalMass, 8);
        Assert.Contains(
            vessel.Parts.Parts,
            part => part.Definition.Id == "mercury_capsule_freedom7");

        var tower = vessel.Parts.Parts.Single(
            part => part.Definition.HasVehicleRole("escape_tower"));
        Vessel? jettisoned = vessel.DeployPayload(
            tower.InstanceId,
            "Escape Tower",
            Vector3d.Up * 1.5);

        Assert.NotNull(jettisoned);
        Assert.Equal(
            "mercury_capsule_freedom7",
            vessel.Parts.Root?.Definition.Id);
        // The ring stays on the booster: the capsule flies on with its retro package only.
        Assert.Equal(2, vessel.Parts.Parts.Count);
        Assert.Equal(
            initialMass,
            vessel.TotalMass + booster.TotalMass + jettisoned!.TotalMass,
            8);
    }

    [Fact]
    public void ReefedAndMainChutesProducePhysicalDragAndSurvivableSplashdown()
    {
        var earth = LoadBody("earth");
        var capsuleDefinition = LoadParts()["mercury_capsule_freedom7"];
        var vessel = new Vessel();
        var capsule = new Part(capsuleDefinition);
        vessel.Parts.SetRoot(capsule);
        vessel.Position = earth.GetPositionAlongDirection(Vector3d.Right, 6_000.0);
        var up = earth.GetGeodeticUp(vessel.Position);
        vessel.Velocity = earth.Velocity
            + earth.GetSurfaceVelocity(vessel.Position)
            - up * 150.0;

        Assert.Equal(1, vessel.DeployParachutes(earth));
        Assert.True(vessel.HasDeployedParachute);
        Assert.Equal(4.0, vessel.GetDeployedParachuteDragArea(earth), 8);
        Vector3d reefedDrag = vessel.ComputeDrag(earth);

        vessel.Position = earth.GetPositionAlongDirection(Vector3d.Right, 2_000.0);
        Assert.Equal(300.0, vessel.GetDeployedParachuteDragArea(earth), 8);
        Vector3d mainDrag = vessel.ComputeDrag(earth);
        Assert.True(mainDrag.Magnitude > reefedDrag.Magnitude * 20.0);

        vessel.Position = earth.GetPositionAlongDirection(Vector3d.Right, 0.001);
        vessel.Velocity = earth.Velocity
            + earth.GetSurfaceVelocity(vessel.Position)
            - up * 10.0;
        var universe = new Universe { ActiveVessel = vessel };
        universe.AddBody(earth);
        universe.AddVessel(vessel);
        universe.Tick(0.02);

        Assert.False(vessel.IsDestroyed);
        Assert.True(earth.GetAltitude(vessel.Position) >= 0.0);
    }

    private static VehicleVariantDefinition LoadVariant() =>
        VehicleVariantDefinition.LoadFromJson(Path.Combine(
            Root.FullName,
            "data",
            "vehicles",
            "mercury_redstone3_freedom7_1961.json"));

    private static PartCatalog LoadParts() =>
        PartCatalog.LoadFromDirectory(Path.Combine(
            Root.FullName, "data", "parts"));

    private static EngineDefinitionCatalog LoadEngines() =>
        EngineDefinitionCatalog.Load(
            Path.Combine(Root.FullName, "data", "engines"),
            Path.Combine(Root.FullName, "data", "engine_clusters"),
            LoadProvenance());

    private static DataProvenanceRegistry LoadProvenance() =>
        DataProvenanceRegistry.LoadFromDirectory(Path.Combine(
            Root.FullName, "data", "provenance"));

    private static CelestialBody LoadBody(string id) =>
        CelestialBody.LoadFromJson(Path.Combine(
            Root.FullName, "data", "bodies", $"{id}.json"));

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
