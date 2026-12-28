namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Visual;

/// <summary>
/// Engines, engine bay and small hull parts of Starship from the SpaceX-Blender model
/// (tools/assets/pack_starship_details.py). A checkout without the file keeps the parts of cylinders.
/// </summary>
public partial class VesselRenderer
{
    private const string StarshipDetailsPath = "res://assets/third_party/spacex_blender/starship_details.glb";
    private static readonly Dictionary<string, Mesh> StarshipDetailMeshes = new();

    // The joint of the model's sea-level engine, above its exit plane.
    private const double GimbalAboveExitM = 3.0;

    private sealed class EngineRig
    {
        public required MeshInstance3D Node;
        public required Transform3D Rest;
        public required int InsideSurface;
        public required bool Booster;
        public Part? Owner;
        public int Index;
        public Vector3 Axis = Vector3.Up;
        public bool Lit;
    }

    private readonly List<EngineRig> _engineRigs = new();
    private readonly List<(int Slot, Vector3 Axis)> _burningAxes = new();
    private StandardMaterial3D? _machineryMat, _bellWallMat, _bellInsideMat, _bellColdMat;

    private static Mesh? StarshipDetailMesh(string piece)
    {
        if (StarshipDetailMeshes.Count == 0 && GD.Load<PackedScene>(StarshipDetailsPath) is { } scene)
        {
            var model = scene.Instantiate<Node3D>();
            foreach (var node in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                StarshipDetailMeshes[node.Name] = node.Mesh;
            model.Free();
        }
        return StarshipDetailMeshes.GetValueOrDefault(piece);
    }

    private MeshInstance3D? StarshipDetailNode(string piece, string name)
    {
        if (StarshipDetailMesh(piece) is not { } mesh) return null;
        _machineryMat ??= new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            Metallic = 0.70f,
            Roughness = 0.42f,
        };
        var node = new MeshInstance3D { Name = name, Mesh = mesh };
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            node.SetSurfaceOverrideMaterial(i, mesh.SurfaceGetMaterial(i)?.ResourceName switch
            {
                "bell" => _bellWallMat,
                "bell_inside" => _bellColdMat,
                _ => _machineryMat,
            });
        return node;
    }

    private bool AddStarshipDetail(string piece, string name, Vector3 position)
    {
        if (StarshipDetailNode(piece, name) is not { } node) return false;
        node.Transform = new Transform3D(Basis.FromScale(Vector3.One * U), position);
        AddChild(node);
        return true;
    }

    /// <summary>One engine that stands on the centre of its exit, its machinery turned away from the hull axis.</summary>
    private bool AddRaptorModel(string name, Vector3 exit, float exitR, bool vacuum)
    {
        // The walls carry methane: they stay dark, and only the gas inside lights them.
        _bellWallMat ??= Mat(new Color(0.17f, 0.16f, 0.15f), 0.94f, 0.30f);
        _bellInsideMat ??= Mat(new Color(0.12f, 0.11f, 0.11f), 0.80f, 0.48f);
        _bellColdMat ??= Mat(new Color(0.12f, 0.11f, 0.11f), 0.80f, 0.48f);
        if (StarshipDetailNode(vacuum ? "RaptorVac" : "RaptorSL", name) is not { } engine) return false;
        double drawnExitM = vacuum ? StarshipAirframe.VacuumEngineExitRadiusM : StarshipAirframe.SeaLevelEngineExitRadiusM;
        engine.Transform = new Transform3D(
            new Basis(Vector3.Up, -Mathf.Atan2(exit.Z, exit.X)).Scaled(Vector3.One * (exitR / (float)drawnExitM)), exit);
        AddChild(engine);
        engine.AddToGroup(StarshipEngineExitGroup);
        engine.SetMeta("engine_variant", vacuum ? "vacuum" : "sea_level");
        int inside = Enumerable.Range(0, engine.Mesh.GetSurfaceCount())
            .First(i => engine.Mesh.SurfaceGetMaterial(i)?.ResourceName == "bell_inside");
        _engineRigs.Add(new EngineRig
        {
            Node = engine,
            Rest = engine.Transform,
            InsideSurface = inside,
            Booster = name.StartsWith("SH", StringComparison.Ordinal),
        });
        return true;
    }

    /// <summary>Gives each drawn engine its simulated one, and actuators to those that can turn.</summary>
    private void PairEngineRigs(Vessel vessel)
    {
        foreach (var part in vessel.Parts.Parts)
        {
            var definition = part.Definition;
            bool booster = definition.HasVehicleRole("booster");
            if (!definition.IsStarshipFamily || !part.HasEngineRuntime
                || !booster && !definition.HasVehicleRole("ship_engines")
                || definition.ResolvedEngineCluster is not { } cluster) continue;
            var rigs = _engineRigs.Where(r => r.Booster == booster).ToList();
            var pairs = DrawnEngines.Match(
                rigs.Select(r => ((double)r.Rest.Origin.X / U, (double)r.Rest.Origin.Z / U)).ToList(),
                cluster.Engines.Select(e => (e.Position.X, e.Position.Z)).ToList());
            if (pairs == null) continue;
            for (int i = 0; i < rigs.Count; i++)
            {
                rigs[i].Owner = part;
                rigs[i].Index = pairs[i];
                if (cluster.Engines[pairs[i]].Gimballed && StarshipDetailNode("RaptorActuators", "Actuators") is { } actuators)
                    rigs[i].Node.AddChild(actuators);
            }
        }
    }

    /// <summary>Turns each engine and its flame to the thrust direction and lights the inside of those that burn.</summary>
    private void UpdateEngineRigs()
    {
        int shipEngine = 0, booster = 0;
        bool boosterTurned = false;
        _burningAxes.Clear();
        foreach (var rig in _engineRigs)
        {
            int slot = rig.Booster ? booster++ : shipEngine++;
            if (rig.Owner is not { } part || rig.Index >= part.EngineStates.Count) continue;
            var state = part.EngineStates[rig.Index];
            bool lit = state.ActualThrottle > 0.02;
            if (rig.Lit != lit)
            {
                rig.Lit = lit;
                boosterTurned |= rig.Booster;
                rig.Node.SetSurfaceOverrideMaterial(rig.InsideSurface, lit ? _bellInsideMat : _bellColdMat);
            }
            var axis = ToV3(DrawnEngines.ThrustAxis(state)).Normalized();
            if (rig.Booster && lit) _burningAxes.Add((slot, axis));
            if (axis.DistanceSquaredTo(rig.Axis) < 1e-8f) continue;
            rig.Axis = axis;
            var swivel = new Basis(new Quaternion(Vector3.Up, axis));
            Vector3 joint = rig.Rest.Origin + Vector3.Up * M(GimbalAboveExitM);
            rig.Node.Transform = new Transform3D(swivel * rig.Rest.Basis, joint - axis * M(GimbalAboveExitM));
            if (rig.Booster) boosterTurned = true;
            else _plumes?.TurnShipFlame(slot, axis, joint);
        }
        if (boosterTurned)
            _plumes?.TurnBoosterFlames(MeanAxis(0, 33), MeanAxis(0, 3), MeanAxis(3, 13), Vector3.Up * M(GimbalAboveExitM));
    }

    // Super Heavy draws its engines from the centre outward: 3, 10 and 20.
    private Vector3 MeanAxis(int from, int to)
    {
        var sum = Vector3.Zero;
        foreach (var (slot, axis) in _burningAxes)
            if (slot >= from && slot < to) sum += axis;
        return sum == Vector3.Zero ? Vector3.Up : sum.Normalized();
    }
}
