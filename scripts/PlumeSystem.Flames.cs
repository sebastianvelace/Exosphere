namespace Exosphere.Game;

using Godot;
using System.Collections.Generic;
using System.Linq;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Propulsion;
using Exosphere.Simulation.Visual;

/// <summary>
/// Flames of every engine outside the Starship family, sized and coloured by <see cref="ExhaustFlame"/>.
/// Each engine draws the stretch of exhaust that is still its own; where neighbours meet they become one
/// flame. A pixel shades each of those volumes once, and nothing else is drawn: the smoke round a pad belongs to
/// <see cref="LaunchEffectsController"/>.
/// </summary>
public partial class PlumeSystem
{
    /// <summary>Colours of a flame (linear, 1 = a white wall in the sun), matched by eye to launch photographs.</summary>
    private sealed record FlameColors(Vector3 Core, Vector3 Edge, Vector3 Tail, Vector3 Thin, Color Light);

    private static readonly Dictionary<ExhaustFlame.Propellant, FlameColors> FlamePalette = new()
    {
        [ExhaustFlame.Kerosene] = new(new(3.2f, 2.1f, 0.85f), new(1.9f, 0.72f, 0.14f), new(1.25f, 0.42f, 0.09f),
            new(0.42f, 0.41f, 0.40f), new Color(1.0f, 0.70f, 0.38f)),
        [ExhaustFlame.Alcohol] = new(new(2.2f, 1.55f, 0.85f), new(1.5f, 0.72f, 0.25f), new(1.1f, 0.48f, 0.18f),
            new(0.45f, 0.45f, 0.45f), new Color(1.0f, 0.76f, 0.50f)),
        [ExhaustFlame.Methane] = new(new(1.35f, 1.40f, 1.75f), new(0.85f, 0.66f, 1.25f), new(1.05f, 0.55f, 0.60f),
            new(0.55f, 0.62f, 0.75f), new Color(0.85f, 0.92f, 1.0f)),
        [ExhaustFlame.Hydrogen] = new(new(0.90f, 1.00f, 1.25f), new(0.70f, 0.80f, 1.10f), new(0.70f, 0.75f, 1.00f),
            new(0.60f, 0.70f, 0.90f), new Color(0.80f, 0.88f, 1.0f)),
        [ExhaustFlame.Hypergolic] = new(new(1.60f, 1.25f, 0.90f), new(1.20f, 0.75f, 0.45f), new(1.05f, 0.65f, 0.45f),
            new(0.62f, 0.62f, 0.66f), new Color(1.0f, 0.86f, 0.70f)),
    };

    private sealed class Flame
    {
        public required MeshInstance3D Mesh;
        public required ShaderMaterial Material;
        public float LengthM;
    }

    private sealed record FlameEngine(EnginePlumeMount Mount, Flame Own)
    {
        public Vector3 ExitM => Mount.Position / Units;
        public double ExitDiameterM => 2.0 * Mount.ExitRadius / Units;
    }

    /// <summary>Engines with the same propellants whose exits stand at the same height.</summary>
    private sealed record FlameCluster(List<FlameEngine> Engines, Flame Merged, OmniLight3D Light)
    {
        /// <summary>Exhaust that climbs the hull, on the vehicles whose films show how far.</summary>
        public Flame? Separated;
    }

    // Nozzle exits this far apart along the vehicle belong to different stages.
    private const float SameStageM = 3f;
    // How fast eddies ride down the flame, in full radii per second: slowed so that a frame can follow them.
    private const float EddyRate = 5f;

    private static readonly Vector2 Never = new(1e6f, 2e6f);

    private readonly List<FlameCluster> _flameClusters = new();
    private Vector3 _groundUp = Vector3.Up;
    private float _heightM = 1e6f;                  // of this node's origin above the ground

    private static Shader? _flameShader;
    private static CylinderMesh? _flameMesh;

    /// <summary>Sets up the flames of a vehicle's engines, from its mounts.</summary>
    public void SetupGenericCluster(IEnumerable<EnginePlumeMount> mounts)
    {
        foreach (var mount in mounts)
        {
            var propellant = ExhaustFlame.PropellantOf(mount.Engine);
            var cluster = _flameClusters.Find(c => c.Engines[0].Mount is var first
                && ExhaustFlame.PropellantOf(first.Engine) == propellant
                && Mathf.Abs(first.Position.Y - mount.Position.Y) < SameStageM * Units);
            if (cluster == null)
            {
                var light = new OmniLight3D
                {
                    LightColor = FlamePalette[propellant].Light, LightSpecular = 0.4f, ShadowEnabled = false, Visible = false,
                };
                AddChild(light);
                _flameClusters.Add(cluster = new(new(), BuildFlame($"Flame{_flameClusters.Count}", propellant), light));
            }
            if (mount.SeparatedFlow != null) cluster.Separated ??= BuildFlame("SeparatedFlow", propellant);
            cluster.Engines.Add(new(mount, BuildFlame($"Flame_{mount.InstanceId.Replace(':', '_')}", propellant)));
        }
    }

    private Flame BuildFlame(string name, ExhaustFlame.Propellant propellant)
    {
        _flameShader ??= GD.Load<Shader>("res://assets/shaders/exhaust_flame.gdshader");
        _flameMesh ??= new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1f, RadialSegments = 20, Rings = 24 };
        var colors = FlamePalette[propellant];
        var material = new ShaderMaterial { Shader = _flameShader, RenderPriority = 2 };
        material.SetShaderParameter("core_color", colors.Core);
        material.SetShaderParameter("edge_color", colors.Edge);
        material.SetShaderParameter("tail_color", colors.Tail);
        material.SetShaderParameter("thin_color", colors.Thin);
        material.SetShaderParameter("shock_contrast", (float)propellant.DiamondContrast);
        var mesh = new MeshInstance3D
        {
            Name = name, Mesh = _flameMesh, MaterialOverride = material, Scale = Vector3.One * Units, Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(mesh);
        return new Flame { Mesh = mesh, Material = material };
    }

    private void UpdateFlames(IReadOnlyDictionary<string, double> throttles, double altitudeM)
    {
        foreach (var cluster in _flameClusters)
        {
            var burning = cluster.Engines.Where(e => throttles.GetValueOrDefault(e.Mount.InstanceId) > 0.01).ToList();
            foreach (var engine in cluster.Engines) engine.Own.Mesh.Visible = false;
            cluster.Merged.Mesh.Visible = cluster.Light.Visible = false;
            if (cluster.Separated != null) cluster.Separated.Mesh.Visible = false;
            if (burning.Count == 0) continue;

            float Throttle(FlameEngine e) => Mathf.Clamp((float)throttles[e.Mount.InstanceId], 0f, 1f);
            // The flame grows out of the nozzle; one engine has it to itself.
            void Own(FlameEngine e, Vector2 handover) => Place(e.Own, e.Mount.Engine, 1.0, e.ExitDiameterM,
                e.ExitM, 0.5 * e.ExitDiameterM, Throttle(e), new Vector2(-1f, 0f), handover);

            FlameEngine lead = burning.MaxBy(e => e.ExitDiameterM)!;
            Vector3 centre = burning.Aggregate(Vector3.Zero, (sum, e) => sum + e.ExitM) / burning.Count;
            if (burning.Count == 1) Own(lead, Never);
            else
            {
                float spacing = burning.Min(e => burning.Where(o => o != e).Min(o => (o.ExitM - e.ExitM).Length()));
                float front = (float)lead.Mount.Engine.FlameFrontOffsetM;
                var takeover = new Vector2(front, front + 1.2f * spacing);
                foreach (var engine in burning) Own(engine, new Vector2(takeover.Y, front + 4f * spacing));
                Place(cluster.Merged, lead.Mount.Engine,
                    burning.Sum(e => e.ExitDiameterM * e.ExitDiameterM) / (lead.ExitDiameterM * lead.ExitDiameterM),
                    lead.ExitDiameterM, centre,
                    burning.Max(e => (e.ExitM - centre).Length() + 0.5 * e.ExitDiameterM),
                    burning.Average(Throttle), takeover, Never);
            }

            if (lead.Mount is { SeparatedFlow: { } separated } && separated.ReachM(altitudeM) is > 0.0 and var reach)
            {
                float length = (float)(reach + separated.StationZeroAboveExitM);
                Draw(cluster.Separated!, ExhaustFlame.Separated(lead.Mount.HullRadius / Units, length),
                    new Vector3(centre.X, lead.ExitM.Y + length, centre.Z), new Vector2(-0.15f, 0.6f) * length, Never);
            }

            LightUp(cluster.Light, lead.Mount.Engine, centre, burning.Sum(e => e.ExitDiameterM), burning.Average(Throttle));
        }
    }

    private IEnumerable<Flame> VisibleFlames() => _flameClusters
        .SelectMany(c => c.Engines.Select(e => e.Own).Append(c.Merged)).Where(f => f.Mesh.Visible);

    private void Place(Flame flame, EngineModelDefinition engine, double engines, double exitDiameterM,
        Vector3 exitM, double startRadiusM, float throttle, Vector2 takeover, Vector2 handover)
    {
        Draw(flame, ExhaustFlame.Of(engine, engines, exitDiameterM, startRadiusM, _ambientPa, throttle),
            exitM, takeover, handover);
        flame.Material.SetShaderParameter("front_offset", (float)engine.FlameFrontOffsetM);
        flame.Material.SetShaderParameter("shock_cell", engines == 1.0
            ? (float)ExhaustJet.ShockCellLengthM(engine, _ambientPa, throttle) : 0f);
    }

    private void Draw(Flame flame, ExhaustFlame.Shape shape, Vector3 startM, Vector2 takeover, Vector2 handover)
    {
        float length = Mathf.Min((float)shape.LengthM, handover.Y);
        flame.LengthM = length;
        flame.Mesh.Visible = true;
        flame.Mesh.Position = startM * Units;
        float reach = 1.3f * (float)shape.RadiusAt(length);
        flame.Mesh.CustomAabb = new Aabb(new Vector3(-reach, -length, -reach), new Vector3(2f * reach, length, 2f * reach));

        var material = flame.Material;
        material.SetShaderParameter("flame_length", (float)shape.LengthM);
        material.SetShaderParameter("drawn_length", length);
        material.SetShaderParameter("start_radius", (float)shape.StartRadiusM);
        material.SetShaderParameter("full_radius", (float)shape.FullRadiusM);
        material.SetShaderParameter("growth", (float)shape.GrowthM);
        material.SetShaderParameter("optical_depth", (float)shape.OpticalDepth);
        material.SetShaderParameter("glow", (float)shape.Glow);
        material.SetShaderParameter("merge_range", takeover);
        material.SetShaderParameter("handover_range", handover);
        material.SetShaderParameter("flow", _visualTimeSeconds * EddyRate);
        Vector3 up = GlobalBasis.Inverse() * _groundUp;
        material.SetShaderParameter("ground_up", up);
        material.SetShaderParameter("ground_height", _heightM + startM.Dot(up));
        BindClouds(material);
    }

    private void LightUp(OmniLight3D light, EngineModelDefinition engine, Vector3 centreM, double diametersM, float throttle)
    {
        var propellant = ExhaustFlame.PropellantOf(engine);
        float glow = (float)ExhaustFlame.Glow(_ambientPa);
        light.Visible = !_farFieldActive;
        light.Position = (centreM + Vector3.Down * (float)diametersM) * Units;
        light.LightEnergy = 7f * throttle * Mathf.Lerp((float)propellant.VacuumOpacity, (float)propellant.Opacity, glow);
        light.OmniRange = 12f * (float)diametersM * Units;
    }

    /// <summary>
    /// The flame ends at the ground. Near a launch pad its real surfaces hide the rest; anywhere else the
    /// body is a distant backdrop with nothing under the vehicle, so the ground is a plane here.
    /// </summary>
    private void SampleGround()
    {
        _heightM = 1e6f;
        if (DrawnVessel is not { } vessel || _body == null
            || LaunchPadController.Instance is { Visible: true } pad
                && (GlobalPosition - pad.GlobalPosition).Length() < 1_000f) return;
        Vector3d up = _body.GetGeodeticUp(vessel.Position);
        _groundUp = new Vector3((float)up.X, (float)up.Y, (float)up.Z);
        _heightM = (float)System.Math.Min(vessel.GetAltitude(_body), 1e6);
    }
}
