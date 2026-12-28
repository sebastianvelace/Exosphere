namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Physics;
using Exosphere.Simulation.Propulsion;

/// <summary>Falcon 9 and New Glenn against their published dimensions.</summary>
public sealed class CommercialLauncherGeometryTests
{
    /// <summary>
    /// Every declared bell clears its neighbours and stays within the stage plus 0.3 m, so the
    /// nozzles show apart from below. BE-3U declares no exit: nothing to check.
    /// </summary>
    [Theory]
    [InlineData("merlin1d_cluster9_block5", 9, 0.92, 3.7)]
    [InlineData("merlin1d_vac_block5", 1, 2.95, 3.7)]
    [InlineData("be4_cluster7_newglenn_2026", 7, 1.9, 7.0)]
    public void EngineBellsStandApartInsideTheStage(string partId, int engines, double exitM, double stageM)
    {
        var part = LoadCatalog()[partId];
        var cluster = Engines.Clusters[part.EngineClusterId];
        double exit = Engines.Models[cluster.EngineModelId].BellExitDiameterM!.Value;

        Assert.Equal(engines, cluster.Engines.Count);
        Assert.Equal(exitM, exit);
        for (int i = 0; i < engines; i++)
        {
            var mount = cluster.Engines[i].Position;
            Assert.True(2.0 * mount.Magnitude + exit <= stageM + 0.3);
            for (int j = i + 1; j < engines; j++)
                Assert.True((mount - cluster.Engines[j].Position).Magnitude > exit);
        }
    }

    /// <summary>
    /// Falcon 9: 70 m, first stage with interstage 47.7 m (13.1 m fairing; the extended one adds
    /// its extra length). New Glenn: 98 m, first stage 57.5 m, fairing 21.9 m.
    /// </summary>
    [Theory]
    [InlineData("falcon9_block5_standard_2025", 70.0, 0.7, 47.7, 0.5, 13.1)]
    [InlineData("falcon9_block5_extended_2025", 75.6, 0.7, 47.7, 0.5, 18.7)]
    [InlineData("newglenn_7x2_public_2026", 98.0, 1.0, 57.5, 1.0, 21.9)]
    public void StackHasThePublishedLengths(string variant, double vehicleM, double vehicleTolerance,
        double firstStageM, double firstStageTolerance, double fairingM)
    {
        var graph = Build(variant).Parts;
        var at = graph.ComputePartLocalPositions();
        double Top(Part p) => at[p].Y + p.Definition.LengthM * 0.5;
        double Bottom(Part p) => at[p].Y - p.Definition.LengthM * 0.5;
        var fairing = Fairing(graph);
        var interstage = graph.Parts.Single(p => p.Definition.Category == PartCategory.Decoupler);
        var upperEngine = graph.Parts.Last(p => p.Definition.Category == PartCategory.Engine
            && Bottom(p) > 1.0);

        Assert.InRange(graph.VehicleLength, vehicleM - vehicleTolerance, vehicleM + vehicleTolerance);
        Assert.InRange(Top(interstage), firstStageM - firstStageTolerance, firstStageM + firstStageTolerance);
        Assert.Equal(fairingM, fairing.Definition.LengthM);
        Assert.Equal(graph.VehicleLength, Top(fairing), 9);
        Assert.All(graph.Parts, p => Assert.True(Top(p) <= Top(fairing)));
        // The upper engine hangs from its tank inside the interstage.
        Assert.Equal(Top(interstage), Top(upperEngine), 9);
        Assert.True(Bottom(upperEngine) >= Bottom(interstage));
        Assert.True(upperEngine.Definition.DiameterM <= interstage.Definition.DiameterM);
    }

    [Theory]
    [InlineData("falcon9_block5_standard_2025")]
    [InlineData("falcon9_block5_extended_2025")]
    [InlineData("newglenn_7x2_public_2026")]
    public void PayloadRidesInsideTheFairingAndStaysWhenItLeaves(string variant)
    {
        var vessel = Build(variant);
        var graph = vessel.Parts;
        var payload = graph.Root!;
        var fairing = Fairing(graph);
        double mass = vessel.TotalMass;
        var momentum = RigidBodyTestKinematics.Momentum(vessel);
        var at = graph.ComputePartLocalPositions();
        var cover = fairing.Definition;

        // The whole payload, not only its centre of mass, fits the barrel below the ogive.
        Assert.True(at[payload].Y - payload.Definition.LengthM * 0.5
            >= at[fairing].Y - cover.LengthM * 0.5 - 1e-9);
        Assert.True(at[payload].Y + payload.Definition.LengthM * 0.5
            <= at[fairing].Y + cover.LengthM * 0.5 - cover.NoseLengthM);
        Assert.True(payload.Definition.DiameterM < cover.DiameterM);
        Assert.True(graph.IsEnclosedPayload(payload));
        Assert.Single(graph.Parts, graph.IsEnclosedPayload);

        // Air heats the fairing and not what it covers.
        StressSolver.ApplyThermalLoads(graph, 50_000.0, 1.0, -Vector3d.Up);
        Assert.True(fairing.Temperature > payload.Temperature + 1.0);

        var released = vessel.DeployPayload(fairing.InstanceId, "Fairing", Vector3d.Up);
        Assert.Equal(fairing, Assert.Single(released!.Parts.Parts));
        Assert.Contains(payload, graph.Parts);
        Assert.Equal(6, graph.Parts.Count);
        Assert.False(graph.IsEnclosedPayload(payload));
        Assert.Equal(mass, vessel.TotalMass + released.TotalMass, 6);
        Assert.True((RigidBodyTestKinematics.Momentum(vessel) + RigidBodyTestKinematics.Momentum(released))
            .DistanceTo(momentum) < 1e-6);
    }

    [Theory]
    [InlineData("falcon9_block5_standard_2025", "falcon9_interstage")]
    [InlineData("newglenn_7x2_public_2026", "newglenn_interstage")]
    public void InterstageLeavesWithTheFirstStage(string variant, string interstageId)
    {
        var vessel = Build(variant);
        var firstStage = vessel.Stage()!;

        Assert.Contains(firstStage.Parts.Parts, p => p.Definition.Id == interstageId);
        Assert.DoesNotContain(vessel.Parts.Parts, p => p.Definition.Id == interstageId);
        Assert.Equal(4, vessel.Parts.Parts.Count);
        Assert.Single(vessel.Parts.ActiveEngines);
    }

    /// <summary>
    /// The upper stage takes over with the rate the first stage leaves it (0.65 rad/s on New
    /// Glenn after its relight) and must be on its aim well before the burn is spent.
    /// </summary>
    [Theory]
    [InlineData("falcon9_block5_standard_2025")]
    [InlineData("newglenn_7x2_public_2026")]
    public void UpperStageSettlesOnItsAimAfterARoughSeparation(string variant)
    {
        var universe = Universe.LoadFromDataDirectory(Path.Combine(Root.FullName, "data"));
        var earth = universe.GetBody("earth")!;
        var vessel = Build(variant);
        vessel.Stage();
        vessel.Position = earth.Position + Vector3d.Right * (earth.Radius + 150_000.0);
        vessel.Velocity = earth.Velocity + Vector3d.Up * 3_300.0;
        vessel.ReferenceBodyId = earth.Id;
        vessel.AngularVelocity = new Vector3d(0.4, 0.0, 0.5);
        vessel.SASEnabled = false;
        vessel.Throttle = 1.0;
        universe.AddVessel(vessel);
        universe.ActiveVessel = vessel;
        var aim = (Vector3d.Right * 0.6 + Vector3d.Up * 0.8).Normalized;

        double worstDegrees = 0.0;
        for (int step = 0; step < 50 * 60; step++)
        {
            vessel.PitchYawRoll = CommercialAscentProfile.ComputePointingCommand(vessel, earth, aim);
            universe.Tick(0.02);
            if (step >= 50 * 40)
                worstDegrees = System.Math.Max(worstDegrees, System.Math.Acos(System.Math.Clamp(
                    vessel.Orientation.Rotate(Vector3d.Up).Dot(aim), -1.0, 1.0)) * MathUtils.RAD_TO_DEG);
        }

        Assert.True(CommercialAscentProfile.Flies(vessel));
        Assert.True(worstDegrees < 1.0, $"{worstDegrees:F1} deg off the aim after 40 s");
    }

    /// <summary>Building by hand in the editor, part after part, gives the same vehicle as the preset.</summary>
    [Fact]
    public void EditorAttachesTheFairingAroundThePayload()
    {
        var assembly = new VesselAssembly(LoadCatalog());
        var payload = assembly.AddRoot("falcon9_payload_simulator");
        Assert.Empty(assembly.CompatibleAttachments(payload.InstanceId, "falcon9_fairing_standard"));
        var stage = assembly.AttachPartAutomatically(payload.InstanceId, "falcon9_second_stage_tank");
        var seat = Assert.Single(assembly.CompatibleAttachments(stage.InstanceId, "falcon9_fairing_standard"));
        Assert.Equal(new CompatibleAttachment("fairing", "bottom"), seat);
        Assert.Empty(assembly.CompatibleAttachments(stage.InstanceId, "newglenn_fairing_7m"));
        assembly.AttachPartAutomatically(stage.InstanceId, "falcon9_fairing_standard");
        assembly.AttachPartAutomatically(stage.InstanceId, "merlin1d_vac_block5");

        var graph = assembly.ToPartGraph();
        Assert.True(graph.IsEnclosedPayload(graph.Root!));
        Assert.Equal(13.1 + 9.2 + 4.6, graph.VehicleLength, 9);
        Assert.DoesNotContain("fairing", LoadCatalog()["falcon9_first_stage_tank"].AttachmentNodes.Select(n => n.Type));
    }

    /// <summary>A craft saved with the payload on the nose of the fairing opens with it inside.</summary>
    /// <summary>A saved game can name a half; the editor never lists one.</summary>
    [Fact]
    public void FairingHalvesResolveInTheCatalogButAreNotOffered()
    {
        var catalog = LoadCatalog();

        Assert.True(catalog.TryGet("newglenn_fairing_7m_half", out var half));
        Assert.Equal(catalog["newglenn_fairing_7m"].MassDry * 0.5, half.MassDry);
        Assert.False(catalog.TryGet("newglenn_interstage_half", out _));
        Assert.DoesNotContain(catalog.Parts.Keys, id => id.EndsWith(PartDefinition.FairingHalfSuffix, StringComparison.Ordinal));
    }

    [Fact]
    public void CraftSavedWithThePayloadOnTheNoseOpensWithItInside()
    {
        string[] ids = ["falcon9_payload_simulator", "falcon9_fairing_standard", "falcon9_second_stage_tank",
            "merlin1d_vac_block5", "falcon9_interstage", "falcon9_first_stage_tank", "merlin1d_cluster9_block5"];
        var saved = new VesselCraftDefinition { Name = "Old Falcon" };
        for (int i = 0; i < ids.Length; i++)
        {
            saved.Parts.Add(new(ids[i], ids[i], i == 0 ? null : ids[i - 1],
                i == 0 ? null : "bottom", i == 0 ? null : "top"));
            if (i > 0) saved.Connections.Add(new(ids[i - 1], ids[i], "bottom", "top"));
        }

        var graph = VesselAssembly.FromCraft(LoadCatalog(), saved).ToPartGraph();

        Assert.Equal(7, graph.Parts.Count);
        Assert.Equal(Build("falcon9_block5_standard_2025").Parts.VehicleLength, graph.VehicleLength, 9);
        Assert.True(graph.IsEnclosedPayload(graph.Root!));
        Assert.Empty(graph.GetChildren(Fairing(graph)));
    }

    [Fact]
    public void EveryLengthMatchesItsRecord()
    {
        var catalog = LoadCatalog();
        var records = Provenance.Records.Where(r => r.Field == "lengthM").ToArray();
        Assert.Equal(9, records.Length);
        Assert.All(records, r => Assert.Equal(r.Value, catalog[r.DataId].LengthM));
    }

    private static Part Fairing(PartGraph graph) =>
        graph.Parts.Single(p => p.Definition.Category == PartCategory.Fairing);

    private static Vessel Build(string variant) => VehicleVariantDefinition.LoadFromJson(
        Path.Combine(Root.FullName, "data", "vehicles", variant + ".json")).Build(LoadCatalog()).ToVessel(variant);

    private static readonly DirectoryInfo Root = FindRepoRoot();
    private static readonly DataProvenanceRegistry Provenance =
        DataProvenanceRegistry.LoadFromDirectory(Path.Combine(Root.FullName, "data", "provenance"));
    private static readonly EngineDefinitionCatalog Engines = EngineDefinitionCatalog.Load(
        Path.Combine(Root.FullName, "data", "engines"),
        Path.Combine(Root.FullName, "data", "engine_clusters"), Provenance);

    private static PartCatalog LoadCatalog() =>
        PartCatalog.LoadFromDirectory(Path.Combine(Root.FullName, "data", "parts"));

    private static DirectoryInfo FindRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ExosphereSimulation.sln")))
            dir = dir.Parent;
        return dir ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
