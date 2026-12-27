namespace Exosphere.Game;

using Godot;
using System.Linq;
using Exosphere.Simulation;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Propulsion;

// Procedural exterior of Falcon 9 Block 5 and New Glenn. Like HistoricalVehicleMeshes, geometry
// is authored in METRES (y up), merged into one mesh per material and scaled to render units by
// its MeshInstance3D. Presentation only: sizes come from the part and engine data.
public partial class VesselRenderer
{
    private sealed record NozzleFinish(Color Outer, bool Vacuum);

    // Regeneratively cooled steel (Merlin 1D), radiatively cooled niobium that oxidises to
    // bronze (Merlin Vacuum), copper-toned methalox bell (BE-4), dull hydrolox extension (BE-3U).
    private static NozzleFinish FinishOf(string engineModelId, bool vacuum) =>
        engineModelId.Split('-')[0] switch
        {
            "merlin1d" => new(vacuum ? new Color(0.44f, 0.34f, 0.24f) : new Color(0.50f, 0.50f, 0.52f), vacuum),
            "be4" => new(new Color(0.52f, 0.34f, 0.22f), vacuum),
            _ => new(new Color(0.62f, 0.63f, 0.65f), vacuum),
        };

    /// <summary>
    /// Exit diameter drawn for a mount: the declared one. No source gives BE-3U's, so an
    /// undeclared bell takes nine tenths of the distance to its nearest neighbour: the largest
    /// that still leaves daylight between the bells, an upper bound and not a measurement.
    /// </summary>
    private static double DrawnExitDiameterM(EngineModelDefinition model, EngineClusterDefinition cluster,
        double stageDiameterM)
    {
        if (model.BellExitDiameterM is { } declared) return declared;
        double closest = stageDiameterM;
        for (int i = 0; i < cluster.Engines.Count; i++)
            for (int j = i + 1; j < cluster.Engines.Count; j++)
                closest = System.Math.Min(closest,
                    (cluster.Engines[i].Position - cluster.Engines[j].Position).Magnitude);
        return 0.9 * closest;
    }

    /// <summary>
    /// Draws every nozzle of the commercial launchers at its declared exit diameter and hands
    /// the same radius to the plumes. The first-stage heat shield sits above the exits, so the
    /// bells stay open from below.
    /// </summary>
    private void AddCommercialEngines(Vessel vessel, IReadOnlyDictionary<Part, Vector3d> positions)
    {
        var catalog = GetEngineCatalog();
        if (catalog == null) return;
        var plumeMounts = new List<PlumeSystem.EnginePlumeMount>();
        foreach (var part in vessel.Parts.Parts)
        {
            var definition = part.Definition;
            if (!part.HasEngineRuntime || !positions.TryGetValue(part, out var centre)
                || !catalog.Clusters.TryGetValue(definition.EngineClusterId, out var cluster)
                || !catalog.Models.TryGetValue(cluster.EngineModelId, out var model))
                continue;

            bool vacuum = definition.IspVac - definition.IspSL > 60.0;
            float exitR = (float)(0.5 * DrawnExitDiameterM(model, cluster, definition.DiameterM));
            // Throat of the published area ratios (16 for Merlin 1D, 165 for Merlin Vacuum);
            // an 80 % bell of a 15 degree cone, kept short enough to leave the powerhead its room.
            float throatR = exitR * (vacuum ? 0.078f : 0.25f);
            float length = Mathf.Min(0.8f * (exitR - throatR) / Mathf.Tan(Mathf.DegToRad(15f)),
                0.85f * (float)definition.LengthM);
            var mesh = NozzleMesh(model.Id, exitR, throatR, length, FinishOf(model.Id, vacuum));
            double exitY = centre.Y - definition.LengthM * 0.5;

            int count = System.Math.Min(part.EngineStates.Count, cluster.Engines.Count);
            for (int i = 0; i < count; i++)
            {
                var mount = cluster.Engines[i].Position;
                var position = new Vector3((float)(centre.X + mount.X), (float)(exitY + mount.Y),
                    (float)(centre.Z + mount.Z)) / MetresPerUnit;
                string id = part.EngineStates[i].InstanceId;
                plumeMounts.Add(new PlumeSystem.EnginePlumeMount(id, position, exitR / MetresPerUnit, vacuum));
                AddMetreMesh($"Bell_{id.Replace(':', '_')}", mesh, position);
            }
            AddMetreMesh(vacuum ? "ThrustStructure" : "EngineBase", vacuum
                ? ThrustStructureMesh(definition, cluster, length)
                : EngineBaseMesh(definition, cluster, exitR, throatR, length), ToV3(centre) / MetresPerUnit);
        }

        if (plumeMounts.Count == 0) return;
        _plumes = new PlumeSystem { Name = "EnginePlumes" };
        AddChild(_plumes);
        _plumes.SetupGenericCluster(plumeMounts);
    }

    private void AddMetreMesh(string name, Mesh? mesh, Vector3 position)
    {
        if (mesh == null) return;
        AddChild(new MeshInstance3D
        {
            Name = name,
            Mesh = mesh,
            Position = position,
            Scale = Vector3.One / MetresPerUnit,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });
    }

    private static ArrayMesh? CachedMetreMesh(string key, Action<HistMeshKit> build)
    {
        if (HistMeshCache.TryGetValue(key, out var cached)) return cached;
        var kit = new HistMeshKit();
        build(kit);
        return HistMeshCache[key] = kit.Build();
    }

    private static float NozzleRadius(float fromExit, float exitR, float throatR) =>
        throatR + (exitR - throatR) * Mathf.Pow(1f - fromExit, 0.62f);

    /// <summary>One engine, origin at the centre of its exit plane: the wall, its sooty inside and the powerhead.</summary>
    private static ArrayMesh? NozzleMesh(string modelId, float exitR, float throatR, float length,
        NozzleFinish finish) => CachedMetreMesh($"nozzle_{modelId}_{length:F2}", kit =>
    {
        const int samples = 14;
        const float wall = 0.015f;
        var outer = new List<Vector2>();
        var inner = new List<Vector2>();
        for (int i = 0; i <= samples; i++)
        {
            float t = (float)i / samples;
            float r = NozzleRadius(t, exitR, throatR);
            outer.Add(new Vector2(r + wall, t * length));
            inner.Insert(0, new Vector2(r, t * length));
        }
        var metal = HMetal("nozzle_" + modelId, finish.Outer, 0.55f, 0.42f, emission: 0.05f);
        kit[metal].Lathe(outer, 40, smoothDeg: 60f);
        kit[metal].Lathe(Prof(exitR, 0f, exitR + wall, 0f), 40);
        kit[HPaint("bell_soot", new Color(0.03f, 0.028f, 0.026f), 0.9f)].Lathe(inner, 40, smoothDeg: 60f);
        // The dark throat closes the view up the nozzle; chamber and turbopump stand above it.
        HDisk(kit[HDarkInterior], throatR, length, facingUp: false, 20);
        float chamberR = Mathf.Max(throatR * 1.5f, 0.16f);
        kit[HDarkMetal].Lathe(Prof(throatR + wall, length, chamberR, length + chamberR,
            chamberR, length + chamberR * 2.6f, 0f, length + chamberR * 3f), 20);
        kit[HDarkMetal].Frustum(new Vector3(chamberR * 1.7f, length - chamberR * 1.5f, 0f),
            new Vector3(chamberR * 1.7f, length + chamberR * 2f, 0f), chamberR * 0.6f, chamberR * 0.6f, 14, true, true);
    });

    /// <summary>
    /// Skirt and base heat shield of a clustered first stage, origin at the part centre. The
    /// shield sits above the exits, so the bells hang open below it, each through its own boot.
    /// </summary>
    private static ArrayMesh? EngineBaseMesh(PartDefinition definition, EngineClusterDefinition cluster,
        float exitR, float throatR, float length) => CachedMetreMesh("base_" + definition.Id, kit =>
    {
        float radius = (float)definition.DiameterM * 0.5f, half = (float)definition.LengthM * 0.5f;
        // About 0.9 m of each bell hangs below the shield: an estimate from launch photographs.
        float shield = -half + Mathf.Min(0.9f, length * 0.8f);
        var skin = HPaint("engine_skirt", new Color(0.075f, 0.075f, 0.08f), 0.72f);
        var shieldMat = HPaint("engine_shield", new Color(0.12f, 0.115f, 0.11f), 0.88f);
        HCylinder(kit[skin], radius, shield, half, 56);
        HDisk(kit[shieldMat], radius, shield, facingUp: false, 56);
        float bootR = NozzleRadius((shield + half) / length, exitR, throatR) + 0.03f;
        foreach (var engine in cluster.Engines)
            kit[skin].Torus(new Vector3((float)engine.Position.X, shield, (float)engine.Position.Z), bootR, 0.05f, 28, 8);
    });

    /// <summary>Cone that carries an upper stage's engines from the tank bottom, origin at the part centre.</summary>
    private static ArrayMesh? ThrustStructureMesh(PartDefinition definition, EngineClusterDefinition cluster,
        float length) => CachedMetreMesh($"thrust_{definition.Id}_{length:F2}", kit =>
    {
        float radius = (float)definition.DiameterM * 0.5f, half = (float)definition.LengthM * 0.5f;
        float reach = 0.35f + cluster.Engines.Max(e =>
            Mathf.Sqrt((float)(e.Position.X * e.Position.X + e.Position.Z * e.Position.Z)));
        float bottom = Mathf.Min(-half + length + 0.35f, half - 0.3f);
        kit[HDarkMetal].Lathe(Prof(0f, bottom, reach, bottom, radius * 0.8f, half), 40, smoothDeg: 10f);
    });
}
