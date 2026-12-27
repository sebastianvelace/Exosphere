namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation.Visual;

/// <summary>
/// Ground-anchored deluge optical volumes, laid out by <see cref="LaunchCloud"/> along the local X axis.
/// Lobe motion is a bounded visual proxy; extinction and source lighting follow delivered power, not
/// commanded throttle. No simulation state is modified here.
/// </summary>
public partial class PadSteamCloud : Node3D
{
    private const float MetresPerUnit = 2.8f;
    // Reach of the exhaust light into the steam of Flight 14, m2.
    private const float FireAreaM2 = 800f;
    private readonly List<(MeshInstance3D mesh, ShaderMaterial material)> _lobes = new();
    public float OpticalWeight { get; private set; }
    public int LobeCount => _lobes.Count;

    public override void _Ready()
    {
        var noise = new NoiseTexture3D
        {
            Width = 64, Height = 64, Depth = 64, Seamless = true,
            Noise = new FastNoiseLite
            {
                Seed = 140, Frequency = 0.04f,
                NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth,
                FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 3,
            },
        };
        var shader = GD.Load<Shader>("res://assets/shaders/pad_steam.gdshader");
        var box = new BoxMesh { Size = Vector3.One };
        for (int i = 0; i < LaunchCloud.LobeCount; i++)
        {
            // Composite local condensed water after planetary transparency and
            // the exhaust. Opaque terrain/hull still clip the ray integration.
            var mat = new ShaderMaterial { Shader = shader, RenderPriority = 4 };
            mat.SetShaderParameter("density_noise", noise);
            mat.SetShaderParameter("seed", (float)LaunchCloud.Phase(i) + (i < LaunchCloud.LobeCount / 2 ? 0f : 0.42f));
            var mesh = new MeshInstance3D
            {
                Name = $"SteamLobe{i}", Mesh = box,
                MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false,
            };
            AddChild(mesh);
            _lobes.Add((mesh, mat));
        }
    }

    public void UpdateCloud(float weight, float sourcePower, double size, float age, Vector3 sunDirection,
        float solarVisibility)
    {
        OpticalWeight = weight;
        Visible = weight > 0.01f;
        if (!Visible) return;
        Vector3 sunLocal = GlobalBasis.Orthonormalized().Inverse() * sunDirection;
        for (int i = 0; i < _lobes.Count; i++)
        {
            var (mesh, material) = _lobes[i];
            LaunchCloud.Lobe lobe = LaunchCloud.LobeAt(i, size, age);
            mesh.Visible = lobe.Fill > 0.01;
            if (!mesh.Visible) continue;
            var sizeM = new Vector3((float)lobe.LengthM, (float)lobe.HeightM, (float)lobe.WidthM);
            var centreM = new Vector3((float)lobe.AlongM, 0.5f * sizeM.Y, (float)lobe.AcrossM);
            mesh.Position = centreM / MetresPerUnit;
            mesh.Scale = sizeM / MetresPerUnit;
            material.SetShaderParameter("size_m", sizeM);
            material.SetShaderParameter("sun_local", sunLocal);
            material.SetShaderParameter("solar_visibility", solarVisibility);
            material.SetShaderParameter("fire_local", (new Vector3(0f, 11.2f * (float)size, 0f) - centreM) / sizeM);
            material.SetShaderParameter("fire_area_m2", FireAreaM2 * (float)(size * size));
            material.SetShaderParameter("source_power", sourcePower);
            // Keep the water plume detailed under direct sun instead of letting
            // the overlapping proxy volumes collapse into a clipped white slab.
            material.SetShaderParameter("opacity", weight * (float)lobe.Fill * 0.90f);
            material.SetShaderParameter("age", age);
        }
    }
}
