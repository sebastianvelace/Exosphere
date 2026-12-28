namespace ExosphereSimulation.Tests;

using System.Text.Json;
using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Propulsion;

public sealed class Apollo11DataTests
{
    private const double Pound = 0.45359237, PoundForce = 4.4482216152605;
    /// <summary>Adapter with LM-5 and the separation ring, kept at the press-kit masses.</summary>
    private const double SlaAndLmMassKg = 16_879.98645718 + 100.0;
    private static readonly DirectoryInfo Root = FindRepoRoot();

    [Fact]
    public void SpacecraftInterfacesPreserveThePublishedStructuralSpansAndOverlaps()
    {
        // SNA-8-D-027(I), rev. 3, figure 2-2: source stations in inches.
        // Relative spans avoid confusing the CSM X_A and Saturn structural origins.
        const double inch = 0.0254;
        var vessel = LoadLaunchVariant().Build(LoadParts()).ToVessel("AS-506 interfaces");
        var positions = vessel.Parts.ComputePartLocalPositions();
        Part PartWithRole(string role) => vessel.Parts.Parts.Single(p => p.Definition.HasVehicleRole(role));
        var cm = PartWithRole("command_module");
        var sm = PartWithRole("service_module");
        var les = PartWithRole("launch_escape_system");
        var sps = PartWithRole("service_propulsion_engine");
        var sla = PartWithRole("sla_lunar_module");
        var ring = PartWithRole("csm_separation");
        double cmAft = positions[cm].Y - cm.Definition.LengthM * 0.5;
        double smAft = positions[sm].Y - sm.Definition.LengthM * 0.5;

        Assert.Equal((3756.555 - 3594.555) * inch, sm.Definition.LengthM, 9);
        Assert.Equal((3890.055 - 3756.555) * inch, cm.Definition.LengthM, 9);
        Assert.Equal(cmAft, positions[sm].Y + sm.Definition.LengthM * 0.5, 9);
        Assert.Equal(smAft, positions[ring].Y + ring.Definition.LengthM * 0.5, 9);
        Assert.Equal(smAft, positions[sps].Y + sps.Definition.LengthM * 0.5, 9);
        Assert.True(positions[sps].Y - sps.Definition.LengthM * 0.5 < smAft);
        Assert.Equal(positions[sla].Y + sla.Definition.LengthM * 0.5,
            positions[ring].Y - ring.Definition.LengthM * 0.5, 9);
        Assert.Equal(cmAft + (3841.182 - 3756.555) * inch,
            positions[les].Y - les.Definition.LengthM * 0.5, 9);
        Assert.Equal(cmAft + (4240.792 - 3756.555) * inch,
            positions[les].Y + les.Definition.LengthM * 0.5, 9);
        var provenance = DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Root.FullName, "data", "provenance"));
        foreach (var part in new[] { cm, sm, les, sps })
            provenance.RequireFields(part.Definition.Id, "structuralInterfaces");
    }

    [Fact]
    public void SpacecraftActuatorsUseThePublishedModuleReferencePlanes()
    {
        // SNA-8-D-027(I), figure 2-3 (amended 13 April 1971). These are
        // nominal module references, not a survey of CSM-107's individual nozzles.
        const double inch = 0.0254;
        var vessel = LoadLaunchVariant().Build(LoadParts()).ToVessel("AS-506 actuators");
        var positions = vessel.Parts.ComputePartLocalPositions();
        var sm = vessel.Parts.Parts.Single(p => p.Definition.HasVehicleRole("service_module"));
        var sps = vessel.Parts.Parts.Single(p => p.Definition.HasVehicleRole("service_propulsion_engine"));
        double smForward = positions[sm].Y + sm.Definition.LengthM * 0.5;
        double smAft = positions[sm].Y - sm.Definition.LengthM * 0.5;

        Assert.Equal(16, sm.Definition.RcsThrusters.Count);
        foreach (var jet in sm.Definition.RcsThrusters)
            Assert.Equal(smForward - 41.10 * inch, positions[sm].Y + jet.Position[1], 9);

        double gimbalY = smAft - (838.0 - 833.2) * inch;
        Assert.Equal(gimbalY, positions[sps].Y + sps.Definition.ThrustPositionYM, 9);
        Assert.True(sps.HasEngineRuntime);
        var thrust = Assert.Single(sps.GetEngineInstanceThrustGeometry(0.0));
        Assert.Equal(gimbalY, positions[sps].Y + thrust.PositionM.Y, 9);
        // The catalogue has no sourced nozzle-exit plane yet: the point-outlet
        // fallback is explicit and must not be mistaken for a measured bell exit.
        var instance = Assert.Single(sps.EngineStates);
        Assert.True(sps.TryGetNozzleExit(instance.InstanceId, out var exit, out var normal, out double radius));
        Assert.Equal(gimbalY, positions[sps].Y + exit.Y, 9);
        Assert.Equal(-Vector3d.Up, normal);
        Assert.Equal(0.0, radius);

        var provenance = DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Root.FullName, "data", "provenance"));
        provenance.RequireFields(sm.Definition.Id, "rcsThrusters");
        provenance.RequireFields(sps.Definition.Id, "thrustApplicationPoint");
    }

    [Fact]
    public void ServicePropulsionInventoryMatchesPostflightTankAndLineLoads()
    {
        // SP-238, table 8-X: preliftoff gaging/density-derived tank and line loads (lb).
        const double pound = 0.45359237;
        var catalog = LoadParts();
        var sm = catalog["apollo11_service_module_csm107"];
        var sps = catalog["apollo11_sps_engine_csm107"];
        Assert.Equal((15_633.0 + 79.0) * pound, sm.FuelCapacityLF, 8);
        Assert.Equal((24_967.0 + 124.0) * pound, sm.FuelCapacityOx, 8);
        Assert.Equal(40_803.0 * pound, sm.FuelCapacityLF + sm.FuelCapacityOx, 8);
        // Keep the prior press-kit wet aggregate. This remainder includes other
        // consumables and hardware; it is not a measurement of empty SM structure.
        Assert.Equal(51_243.0 * pound,
            sm.MassDry + sm.FuelCapacityLF + sm.FuelCapacityOx + sm.FuelCapacityMono + sps.MassDry, 7);
        var provenance = DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Root.FullName, "data", "provenance"));
        provenance.RequireFields(sm.Id, "spsFuelLoadedKg", "spsOxidizerLoadedKg", "nonSpsMassAllocation");
    }

    [Fact]
    public void As506StackClosesPublishedIgnitionMassDimensionsAndThrust()
    {
        PartCatalog parts = LoadParts();
        VehicleVariantDefinition variant = LoadLaunchVariant();
        VesselAssembly assembly = variant.Build(parts);
        VesselMetrics metrics = assembly.ComputeMetrics();
        PartGraph graph = assembly.ToPartGraph();

        Assert.Equal("Apollo-Saturn V", variant.Family);
        Assert.Equal(new DateOnly(1969, 7, 16), variant.AsOfDate);
        // NASA SP-4029, Ground Ignition Weights: 6,477,875 lb. The spacecraft keeps its press-kit and SP-238 masses.
        Assert.InRange(metrics.WetMass - 6_477_875.0 * Pound, -100.0, 100.0);
        // Published upper-module spans plus the unchanged lower assembly datum.
        Assert.Equal(110.7144198, graph.VehicleLength, 9);
        Assert.Equal(10.1, graph.MaximumDiameter, 9);
        // NASA SP-4029, Key Facts: 7,552,000 lbf at 35 to 38 s.
        Assert.InRange(metrics.SeaLevelThrust - 7_552_000.0 * PoundForce, -1.0, 1.0);
        Assert.InRange(metrics.SeaLevelTwr, 1.165, 1.167);

        double csmMass = assembly.Parts
            .Skip(1)
            .Take(3)
            .Sum(part => WetMass(parts[part.DefinitionId]));
        Assert.Equal(28_799.94034841, csmMass, 6);
        Assert.Equal(
            Apollo11FlightProfile.EagleWetMassKg + 4_009.0 * 0.45359237,
            WetMass(parts["apollo11_sla_lm5"]),
            8);
    }

    [Fact]
    public void SaturnStagesAndLesConserveThePublishedIgnitionMass()
    {
        var vessel = LoadLaunchVariant()
            .Build(LoadParts())
            .ToVessel("Apollo 11");
        double ignitionMass = vessel.TotalMass;
        string lesId = vessel.Parts.Parts.Single(part =>
            part.Definition.HasVehicleRole("launch_escape_system")).InstanceId;

        var les = Assert.IsType<Exosphere.Simulation.Vessel>(
            vessel.DeployPayload(lesId, "Apollo 11 LES"));
        var sic = Assert.IsType<Exosphere.Simulation.Vessel>(vessel.Stage());
        // The interstage goes on with the S-II and drops 30 s later.
        var interstage = Assert.IsType<Exosphere.Simulation.Vessel>(vessel.DeployPayload(
            vessel.Parts.Parts.Single(part => part.Definition.HasVehicleRole("sic_sii_interstage")).InstanceId, "Interstage"));
        var sii = Assert.IsType<Exosphere.Simulation.Vessel>(vessel.Stage());
        var sivb = Assert.IsType<Exosphere.Simulation.Vessel>(vessel.Stage());

        Assert.Equal(4_041.5080167, les.TotalMass, 8);
        // Stage weights of NASA SP-4029, Ground Ignition Weights (lb).
        Assert.Equal(11_477.0 * Pound, interstage.TotalMass, 4);
        Assert.Equal(5_023_648.0 * Pound, sic.TotalMass, 2);
        Assert.Equal((1_058_140.0 + 8_076.0) * Pound, sii.TotalMass, 2);
        Assert.Equal((262_613.0 + 4_275.0) * Pound + SlaAndLmMassKg, sivb.TotalMass, 2);
        Assert.Equal(28_799.94034841, vessel.TotalMass, 6);
        Assert.Equal(
            ignitionMass,
            les.TotalMass + sic.TotalMass + interstage.TotalMass + sii.TotalMass
                + sivb.TotalMass + vessel.TotalMass,
            5);
        Assert.DoesNotContain(vessel.Parts.Parts, part =>
            part.Definition.HasVehicleRole("csm_separation"));
    }

    [Fact]
    public void EagleClosesPublishedMassAndStagesFromDpsToAps()
    {
        PartCatalog parts = LoadParts();
        VesselAssembly assembly = LoadLmVariant().Build(parts);
        var vessel = assembly.ToVessel("Eagle");

        Assert.Equal(15_061.53464585, vessel.TotalMass, 7);
        Assert.Equal(5, vessel.Parts.Parts.Count);
        Assert.Contains(vessel.Parts.ActiveEngines, part =>
            part.Definition.HasVehicleRole("lunar_module_descent_engine"));
        Assert.DoesNotContain(vessel.Parts.ActiveEngines, part =>
            part.Definition.HasVehicleRole("lunar_module_ascent_engine"));

        const double lunarGravity = 1.625;
        double descentTwr =
            vessel.Parts.ActiveEngines.Sum(engine => engine.Definition.ThrustVac)
            / (vessel.TotalMass * lunarGravity);
        Assert.InRange(descentTwr, 1.79, 1.80);

        var descentStage = Assert.IsType<Exosphere.Simulation.Vessel>(
            vessel.Stage());

        Assert.Equal(10_243.47649171, descentStage.TotalMass, 7);
        Assert.Equal(4_818.05815414, vessel.TotalMass, 7);
        Assert.Contains(vessel.Parts.ActiveEngines, part =>
            part.Definition.HasVehicleRole("lunar_module_ascent_engine"));
        Assert.DoesNotContain(vessel.Parts.Parts, part =>
            part.Definition.HasVehicleRole("lunar_module_descent_stage"));
        Assert.Equal(
            15_061.53464585,
            descentStage.TotalMass + vessel.TotalMass,
            7);
    }

    [Fact]
    public void EnginesPreserveHistoricalClusterAndLmActuation()
    {
        EngineDefinitionCatalog engines = LoadEngines();

        Assert.Equal(5, engines.Clusters["f1-five-as506-1969"].Engines.Count);
        Assert.False(
            engines.Clusters["f1-five-as506-1969"].Engines[^1].Gimballed);
        Assert.Equal(
            7_552_000.0 * PoundForce,
            engines.Clusters["f1-five-as506-1969"].Engines.Sum(mount =>
                engines.Models["f1-as506-1969"].RatedThrustSeaLevelN),
            0);
        // AS-506 S-II flight reconstruction: 5,141,516 N total at ESC+61 s (MPR-SAT-FE-69-9).
        Assert.Equal(
            5_141_516.0,
            engines.Clusters["j2-five-sii-as506-1969"].Engines.Sum(mount =>
                engines.Models["j2-sii-as506-1969"].RatedThrustVacuumN),
            0);
        Assert.Equal(1, engines.Models["j2-sivb-as506-1969"].RestartLimit);
        Assert.Equal(
            43_903.94734262113,
            engines.Models["lm-dps-lm5-1969"].RatedThrustVacuumN,
            8);
        Assert.Equal(
            6.0,
            engines.Models["lm-dps-lm5-1969"].GimbalRangeDeg,
            8);
        Assert.Equal(
            0.0,
            engines.Models["lm-aps-lm5-1969"].GimbalRangeDeg,
            8);
        Assert.Equal(0, engines.Models["lm-aps-lm5-1969"].RestartLimit);
    }

    [Fact]
    public void CraftV2RoundTripsLaunchStackAndOperationalEagle()
    {
        PartCatalog catalog = LoadParts();

        foreach (VehicleVariantDefinition variant in new[]
                 {
                     LoadLaunchVariant(),
                     LoadLmVariant(),
                 })
        {
            VesselAssembly original = variant.Build(catalog);
            CraftDocumentV2 document = original.ToCraftDocument(variant.Name);
            document.VehicleVariantId = variant.Id;

            string json = JsonSerializer.Serialize(document);
            CraftDocumentV2 decoded =
                JsonSerializer.Deserialize<CraftDocumentV2>(json)!;
            VesselAssembly restored =
                VesselAssembly.FromCraft(catalog, decoded);

            Assert.Equal(variant.Id, decoded.VehicleVariantId);
            Assert.Equal(original.ComputeMetrics(), restored.ComputeMetrics());
            Assert.Equal(
                original.Parts.Select(part => part.InstanceId).Order(),
                restored.Parts.Select(part => part.InstanceId).Order());
            Assert.Equal(
                original.Parts.Count - 1,
                restored.Connections.Count);
        }
    }

    [Fact]
    public void CrewAndEveryOperationalFieldAreTraceable()
    {
        string data = Path.Combine(Root.FullName, "data");
        var crew = CrewDefinition.LoadAllFromDirectory(
            Path.Combine(data, "crew"));
        var provenance = DataProvenanceRegistry.LoadFromDirectory(
            Path.Combine(data, "provenance"));

        Assert.Equal(
            "Neil Armstrong",
            crew["neil-a-armstrong"].CreateMember().FullName);
        Assert.Equal(
            "Buzz Aldrin",
            crew["edwin-e-buzz-aldrin-jr"].CreateMember().FullName);
        Assert.Equal(
            "Michael Collins",
            crew["michael-collins"].CreateMember().FullName);

        string[] operationalFields =
        [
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
            "shutdownTransient",
        ];
        foreach (string modelId in new[]
                 {
                     "f1-as506-1969",
                     "j2-sii-as506-1969",
                     "j2-sivb-as506-1969",
                     "apollo-sps-csm107-1969",
                     "lm-dps-lm5-1969",
                     "lm-aps-lm5-1969",
                 })
        {
            provenance.RequireFields(modelId, operationalFields);
        }

        provenance.RequireFields(
            "apollo11-saturn5-as506-csm107-lm5-1969-07-16",
            "completeStackIgnitionMassKg",
            "stageMassAllocation",
            "dimensionsM",
            "spacecraftIdentity",
            "csmLaunchMassKg",
            "lmLaunchMassKg");
        provenance.RequireFields(
            "apollo11-lm5-eagle-1969-07-16",
            "massClosure",
            "propulsionEnvelope",
            "stageSeparation");
        Assert.Equal(
            ProvenanceStatus.Published,
            provenance.Require(
                "apollo11-saturn5-as506-csm107-lm5-1969-07-16",
                "completeStackIgnitionMassKg").Status);
    }

    [Fact]
    public void CommandModuleAndLmAscentDeclareOutwardDockingPorts()
    {
        PartCatalog parts = LoadParts();
        var cm = parts["apollo11_command_module_csm107"];
        var ascent = parts["apollo11_lm5_ascent_stage"];

        Assert.True(cm.IsDockingPort);
        Assert.True(ascent.IsDockingPort);
        Assert.Equal("top", cm.DockingNodeId);
        Assert.Equal("top", ascent.DockingNodeId);
        Assert.Equal(1.0, cm.DockingAxisLocal[1], 9);
        // Both drogue and probe face out of their vehicle's +Y top, so the CSM has to turn
        // around (transposition) to bring its probe onto Eagle's drogue.
        Assert.Equal(1.0, ascent.DockingAxisLocal[1], 9);
    }

    [Fact]
    public void EagleExtractCarvesLmMassOutOfSlaEnvelope()
    {
        PartCatalog parts = LoadParts();
        var sla = new Part(parts["apollo11_sla_lm5"]);
        double before = sla.CurrentMass;
        Assert.Equal(Apollo11FlightProfile.SlaWithLmDryMassKg, before, 8);

        sla.MassDryOffset =
            Apollo11FlightProfile.EmptySlaDryMassKg - sla.Definition.MassDry;

        Assert.Equal(
            Apollo11FlightProfile.EmptySlaDryMassKg,
            sla.CurrentMass,
            8);
        Assert.Equal(
            Apollo11FlightProfile.SlaWithLmDryMassKg,
            sla.CurrentMass + Apollo11FlightProfile.EagleWetMassKg,
            8);
    }

    [Fact]
    public void MissionJsonWiresTdEAndLoiObjectivesAndCampaignDefinition()
    {
        MissionDefinition mission = MissionDefinition.LoadFromJson(Path.Combine(
            Root.FullName, "data", "missions", "apollo11_1969.json"));
        Assert.Equal(5, mission.Sequence);
        Assert.Equal(Apollo11FlightProfile.Id, mission.FlightProfileId);
        Assert.Equal(
            "apollo11-saturn5-as506-csm107-lm5-1969-07-16",
            mission.VehicleVariantId);
        Assert.Equal(
            ["mission-apollo8-1968"],
            mission.PrerequisiteMissionIds);
        Assert.Contains("neil-a-armstrong", mission.CrewIds);
        Assert.Contains("edwin-e-buzz-aldrin-jr", mission.CrewIds);
        Assert.Contains("michael-collins", mission.CrewIds);
        Assert.Contains(mission.Objectives, o => o.Id == "columbia-eagle-docking");
        Assert.Contains(mission.Objectives, o => o.Id == "lunar-orbit-insertion");
        Assert.Contains(mission.Objectives, o => o.Id == "circular-lunar-orbit");
        Assert.Contains(mission.Objectives, o => o.Id == "lunar-landing");

        string campaignJson = File.ReadAllText(Path.Combine(
            Root.FullName, "data", "campaigns", "historical_nasa_spacex.json"));
        Assert.Contains(
            "\"definitionId\": \"mission-apollo11-1969\"",
            campaignJson);
    }

    [Fact]
    public void MissionEvaluatorSucceedsOnDockingLunarOrbitAndLanding()
    {
        MissionDefinition mission = MissionDefinition.LoadFromJson(Path.Combine(
            Root.FullName, "data", "missions", "apollo11_1969.json"));
        var director = new MissionDirector(mission);

        director.Observe(new MissionTelemetrySnapshot
        {
            MissionTimeSeconds = Apollo11FlightProfile.ParkingOrbitInsertionSeconds,
            Phase = "ORBIT",
            AltitudeM = Apollo11FlightProfile.ParkingOrbitAltitudeM,
            CrewAlive = true,
        });
        director.Observe(new MissionTelemetrySnapshot
        {
            MissionTimeSeconds = Apollo11FlightProfile.TliCutoffSeconds,
            Phase = "TLI",
            AltitudeM = 330_000.0,
            CrewAlive = true,
        });
        director.Observe(new MissionTelemetrySnapshot
        {
            MissionTimeSeconds = Apollo11FlightProfile.CsmSivbSeparationSeconds,
            Phase = "LUNAR_APPROACH",
            AltitudeM = 330_000.0,
            CrewAlive = true,
        });
        director.Observe(new MissionTelemetrySnapshot
        {
            MissionTimeSeconds = Apollo11FlightProfile.DockingSeconds,
            Phase = "LUNAR_APPROACH",
            AltitudeM = 330_000.0,
            DockingAchieved = true,
            CrewAlive = true,
        });
        director.Observe(new MissionTelemetrySnapshot
        {
            MissionTimeSeconds = Apollo11FlightProfile.DockingSeconds + 100_000.0,
            Phase = "LOI",
            AltitudeM = Apollo11FlightProfile.InitialLunarPeriluneAltitudeM,
            DockingAchieved = true,
            CrewAlive = true,
        });
        director.Observe(new MissionTelemetrySnapshot
        {
            MissionTimeSeconds = Apollo11FlightProfile.DockingSeconds + 120_000.0,
            Phase = "LUNAR_ORBIT",
            AltitudeM = Apollo11FlightProfile.LunarOrbitApocynthionAltitudeM,
            DockingAchieved = true,
            CrewAlive = true,
        });
        director.Observe(new MissionTelemetrySnapshot
        {
            MissionTimeSeconds = Apollo11FlightProfile.DockingSeconds + 130_000.0,
            Phase = "LANDED",
            AltitudeM = 0.0,
            SurfaceSpeedMps = 0.0,
            CrewAlive = true,
        });

        MissionDebrief debrief = director.FinalizeMission();
        Assert.Equal(MissionOutcome.Success, debrief.Outcome);
        Assert.True(debrief.Objectives.Single(r => r.Id == "lunar-landing").Passed);
        Assert.True(debrief.Objectives.Single(r => r.Id == "columbia-eagle-docking").Passed);
        Assert.True(debrief.Objectives.Single(r => r.Id == "lunar-orbit-insertion").Passed);
        Assert.True(debrief.Objectives.Single(r => r.Id == "circular-lunar-orbit").Passed);
    }

    [Fact]
    public void MissionFailsWithoutDockingOrLunarOrbit()
    {
        MissionDefinition mission = MissionDefinition.LoadFromJson(Path.Combine(
            Root.FullName, "data", "missions", "apollo11_1969.json"));
        var director = new MissionDirector(mission);
        director.Observe(new MissionTelemetrySnapshot
        {
            MissionTimeSeconds = Apollo11FlightProfile.DockingSeconds,
            Phase = "LUNAR_APPROACH",
            AltitudeM = 330_000.0,
            DockingAchieved = true,
            CrewAlive = true,
        });

        MissionDebrief debrief = director.FinalizeMission();
        Assert.Equal(MissionOutcome.Failure, debrief.Outcome);
        Assert.True(debrief.Objectives.Single(r =>
            r.Id == "columbia-eagle-docking").Passed);
        Assert.False(debrief.Objectives.Single(r =>
            r.Id == "lunar-orbit-insertion").Passed);
        Assert.False(debrief.Objectives.Single(r =>
            r.Id == "circular-lunar-orbit").Passed);
    }

    [Fact]
    public void HeadlessTdEExtractAndDockConservesSlaPlusEagleMass()
    {
        string data = Path.Combine(Root.FullName, "data");
        var universe = Universe.LoadFromDataDirectory(data);
        var earth = universe.GetBody("earth")!;
        var stack = LoadLaunchVariant().Build(LoadParts()).ToVessel(
            "Apollo 11", "apollo11-as506");

        // LES + three stage peels → CSM active, S-IVB/SLA debris.
        string lesId = stack.Parts.Parts.Single(part =>
            part.Definition.HasVehicleRole("launch_escape_system")).InstanceId;
        Assert.NotNull(stack.DeployPayload(lesId, "LES"));
        Assert.NotNull(stack.Stage());
        Assert.NotNull(stack.Stage());
        var sivbSla = Assert.IsType<Vessel>(stack.Stage());
        Assert.Contains(sivbSla.Parts.Parts, part =>
            part.Definition.HasVehicleRole("sla_lunar_module"));

        Vector3d up = Vector3d.Right;
        Vector3d tangent = Vector3d.Forward;
        double radius = earth.Radius + Apollo11FlightProfile.ParkingOrbitAltitudeM;
        stack.Position = earth.Position + up * radius;
        stack.Velocity = earth.Velocity
            + tangent * System.Math.Sqrt(earth.GM / radius);
        stack.Orientation = Quaterniond.FromTo(Vector3d.Up, tangent);
        sivbSla.Position = stack.Position - tangent * 40.0;
        sivbSla.Velocity = stack.Velocity;
        sivbSla.Orientation = stack.Orientation;

        universe.AddVessel(stack);
        universe.AddVessel(sivbSla);
        universe.SetActiveVessel(stack.Id);

        var sla = sivbSla.Parts.Parts.First(part =>
            part.Definition.HasVehicleRole("sla_lunar_module"));
        double slaBefore = sla.CurrentMass;
        sla.MassDryOffset =
            Apollo11FlightProfile.EmptySlaDryMassKg - sla.Definition.MassDry;

        var eagle = LoadLmVariant().Build(LoadParts()).ToVessel(
            "LM-5 Eagle", Apollo11FlightProfile.EagleVesselId);
        eagle.Position = sivbSla.Position
            + sivbSla.Orientation.Rotate(Vector3d.Up) * 12.0;
        eagle.Velocity = sivbSla.Velocity;
        eagle.Orientation = sivbSla.Orientation;
        universe.AddVessel(eagle);

        Assert.Equal(
            slaBefore,
            sla.CurrentMass + eagle.TotalMass,
            6);

        string cmPort = stack.Parts.Parts.Single(part =>
            part.Definition.IsDockingPort).InstanceId;
        string lmPort = eagle.Parts.Parts.Single(part =>
            part.Definition.IsDockingPort).InstanceId;
        Assert.True(stack.Parts.TryGetAttachmentNodeLocalPosition(
            cmPort, "top", out var cmPortLocal));
        Assert.True(eagle.Parts.TryGetAttachmentNodeLocalPosition(
            lmPort, "top", out var lmPortLocal));

        Vector3d axis = eagle.Orientation.Rotate(Vector3d.Up);
        stack.Orientation = Transposed(eagle.Orientation);
        stack.Position = eagle.Position
            + eagle.Orientation.Rotate(lmPortLocal)
            - stack.Orientation.Rotate(cmPortLocal)
            + axis * 0.12;
        stack.Velocity = eagle.Velocity - axis * 0.08;

        DockingAttempt docking = universe.TryDock(
            stack.Id, cmPort, eagle.Id, lmPort,
            Apollo11FlightProfile.DockingConnectionId);

        Assert.True(docking.Succeeded, $"{docking.Failure} d={docking.DistanceM:F3}");
        Assert.Contains(
            universe.DockingConnections,
            c => c.Id == Apollo11FlightProfile.DockingConnectionId);
    }

    [Fact]
    public void HeadlessDockedStackLoiPlacesCircularLunarOrbit()
    {
        string data = Path.Combine(Root.FullName, "data");
        var universe = Universe.LoadFromDataDirectory(data);
        var earth = universe.GetBody("earth")!;
        var moon = universe.GetBody("moon")!;
        var columbia = LoadLaunchVariant().Build(LoadParts()).ToVessel(
            "Columbia", "apollo11-columbia");
        // Strip to CSM-only (LES + three stages) like post-sep stack.
        string lesId = columbia.Parts.Parts.Single(part =>
            part.Definition.HasVehicleRole("launch_escape_system")).InstanceId;
        Assert.NotNull(columbia.DeployPayload(lesId, "LES"));
        Assert.NotNull(columbia.Stage());
        Assert.NotNull(columbia.Stage());
        Assert.NotNull(columbia.Stage());

        var eagle = LoadLmVariant().Build(LoadParts()).ToVessel(
            "Eagle", Apollo11FlightProfile.EagleVesselId);

        Vector3d up = Vector3d.Right;
        Vector3d tangent = Vector3d.Forward;
        double radius = moon.Radius
            + Apollo11FlightProfile.InitialLunarPeriluneAltitudeM;
        columbia.Position = moon.Position + up * radius;
        columbia.Velocity = moon.Velocity
            + tangent * System.Math.Sqrt(moon.GM / radius);
        columbia.Orientation = Quaterniond.FromTo(Vector3d.Up, tangent);
        columbia.ReferenceBodyId = moon.Id;

        string cmPort = columbia.Parts.Parts.Single(part =>
            part.Definition.IsDockingPort).InstanceId;
        string lmPort = eagle.Parts.Parts.Single(part =>
            part.Definition.IsDockingPort).InstanceId;
        Assert.True(columbia.Parts.TryGetAttachmentNodeLocalPosition(
            cmPort, "top", out var cmPortLocal));
        Assert.True(eagle.Parts.TryGetAttachmentNodeLocalPosition(
            lmPort, "top", out var lmPortLocal));
        eagle.Orientation = Transposed(columbia.Orientation);
        eagle.Position = columbia.Position
            + columbia.Orientation.Rotate(cmPortLocal)
            - eagle.Orientation.Rotate(lmPortLocal)
            + columbia.Orientation.Rotate(Vector3d.Up) * 0.12;
        eagle.Velocity = columbia.Velocity;
        eagle.ReferenceBodyId = moon.Id;

        universe.AddVessel(columbia);
        universe.AddVessel(eagle);
        universe.SetActiveVessel(columbia.Id);

        DockingAttempt docking = universe.TryDock(
            columbia.Id, cmPort, eagle.Id, lmPort,
            Apollo11FlightProfile.DockingConnectionId);
        Assert.True(docking.Succeeded, docking.Failure.ToString());

        double smFuelBefore = columbia.Parts.Parts
            .Where(part => part.Definition.HasVehicleRole("service_module"))
            .Sum(part => part.LiquidFuel + part.Oxidizer);

        // Impulsive LOI + circularization matching the playable controller helpers.
        Vector3d retrograde = -(columbia.Velocity - moon.Velocity).Normalized;
        columbia.Velocity += retrograde * Apollo11FlightProfile.LoiDeltaVMps;
        PlaceInLunarOrbitForTest(
            columbia, moon,
            Apollo11FlightProfile.InitialLunarPeriluneAltitudeM,
            Apollo11FlightProfile.InitialLunarApoluneAltitudeM,
            universe.CurrentTime);
        columbia.Velocity +=
            -(columbia.Velocity - moon.Velocity).Normalized
            * Apollo11FlightProfile.CircularizationDeltaVMps;
        PlaceInLunarOrbitForTest(
            columbia, moon,
            Apollo11FlightProfile.LunarOrbitPericynthionAltitudeM,
            Apollo11FlightProfile.LunarOrbitApocynthionAltitudeM,
            universe.CurrentTime);

        Assert.Equal("moon", columbia.ReferenceBodyId);
        Assert.NotNull(columbia.OrbitalState);
        double periAlt = columbia.OrbitalState!.Periapsis - moon.Radius;
        double apoAlt = columbia.OrbitalState.Apoapsis - moon.Radius;
        Assert.InRange(periAlt,
            Apollo11FlightProfile.LunarOrbitPericynthionAltitudeM - 500.0,
            Apollo11FlightProfile.LunarOrbitPericynthionAltitudeM + 500.0);
        Assert.InRange(apoAlt,
            Apollo11FlightProfile.LunarOrbitApocynthionAltitudeM - 500.0,
            Apollo11FlightProfile.LunarOrbitApocynthionAltitudeM + 500.0);
        Assert.Contains(
            universe.DockingConnections,
            c => c.Id == Apollo11FlightProfile.DockingConnectionId);
        Assert.True(smFuelBefore > 0.0);
        Assert.Same(earth, universe.GetBody("earth"));
    }

    private static void PlaceInLunarOrbitForTest(
        Vessel vessel,
        CelestialBody moon,
        double periluneAltitudeM,
        double apoluneAltitudeM,
        double epoch)
    {
        Vector3d up = (vessel.Position - moon.Position).Normalized;
        Vector3d velocity = vessel.Velocity - moon.Velocity;
        Vector3d tangent = (velocity - up * velocity.Dot(up)).Normalized;
        if (tangent.MagnitudeSquared < 1e-9)
            tangent = moon.RotationAxis.Cross(up).Normalized;
        double radius = moon.Radius + periluneAltitudeM;
        double apolune = moon.Radius + apoluneAltitudeM;
        double semiMajorAxis = (radius + apolune) * 0.5;
        double speed = System.Math.Sqrt(
            moon.GM * (2.0 / radius - 1.0 / semiMajorAxis));
        vessel.Position = moon.Position + up * radius;
        vessel.Velocity = moon.Velocity + tangent * speed;
        vessel.AngularVelocity = Vector3d.Zero;
        vessel.IsOnRails = true;
        vessel.OrbitalState = vessel.ComputeCenterOfMassOrbit(moon, epoch);
        vessel.ReferenceBodyId = moon.Id;
        vessel.Throttle = 0.0;
    }

    private static double WetMass(PartDefinition part) =>
        part.MassDry + part.FuelCapacityLF + part.FuelCapacityOx
        + part.FuelCapacitySolid + part.FuelCapacityMono;

    /// <summary>The orientation turned end over end: +Y reversed about the body X axis.</summary>
    private static Quaterniond Transposed(Quaterniond orientation) =>
        orientation * Quaterniond.FromAxisAngle(Vector3d.Right, System.Math.PI);

    private static PartCatalog LoadParts() =>
        PartCatalog.LoadFromDirectory(Path.Combine(
            Root.FullName, "data", "parts"));

    private static VehicleVariantDefinition LoadLaunchVariant() =>
        VehicleVariantDefinition.LoadFromJson(Path.Combine(
            Root.FullName, "data", "vehicles",
            "apollo11_saturn5_as506_1969.json"));

    private static VehicleVariantDefinition LoadLmVariant() =>
        VehicleVariantDefinition.LoadFromJson(Path.Combine(
            Root.FullName, "data", "vehicles",
            "apollo11_lm5_eagle_1969.json"));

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
        throw new InvalidOperationException("Repository root not found.");
    }
}
