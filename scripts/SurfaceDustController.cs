namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Visual;

/// <summary>
/// Draws the sheet of dust an engine blows off the ground of a body without air
/// (<see cref="SurfaceDust"/>): the lunar module's last forty metres. One box around the foot of the
/// plume; the shader integrates the sheet along each ray. Presentation only.
/// </summary>
[GlobalClass]
public partial class SurfaceDustController : Node3D
{
    private const double VisualSamplePeriodSeconds = 1.0 / 20.0;
    private const float MetresPerRenderUnit = 2.8f;
    // Beyond this the sheet is too thin to hide the ground.
    private const float ReachM = 180f;
    // Radial length of a streak, estimated from the landing films.
    private const double StreakLengthM = 50.0;
    private static readonly float SheetSlope = Mathf.Tan(Mathf.DegToRad((float)SurfaceDust.SheetAngleDeg));

    private MeshInstance3D _sheet = null!;
    private ShaderMaterial _material = null!;
    private double _visualSampleTimer;
    private Vessel? _vessel;
    private string _groundBodyId = "";
    private double _lastBlownTime;

    public double ExtinctionPerM { get; private set; }
    public double ErosionRadiusM { get; private set; }
    /// <summary>How far the last grains have flown since the engine let go of the ground.</summary>
    public double ClearRadiusM { get; private set; }

    public override void _Ready()
    {
        _material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://assets/shaders/surface_dust.gdshader"),
            RenderPriority = 1, // over the plume that raises it
        };
        _material.SetShaderParameter("sheet_slope", SheetSlope);
        _material.SetShaderParameter("reach_m", ReachM);
        _sheet = new MeshInstance3D
        {
            Name = "DustSheet",
            Mesh = new BoxMesh { Size = new Vector3(2f * ReachM, ReachM * SheetSlope, 2f * ReachM) },
            Position = Vector3.Up * (ReachM * SheetSlope * 0.5f),
            MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_sheet);
        Visible = false;
    }

    public override void _Process(double delta)
    {
        var bridge = SimulationBridge.Instance;
        var vessel = bridge?.ActiveVessel;
        _visualSampleTimer -= System.Math.Max(0.0, delta);
        if (!Visible && _visualSampleTimer > 0.0) return;
        _visualSampleTimer = VisualSamplePeriodSeconds;
        if (!ReferenceEquals(vessel, _vessel))
        {
            _vessel = vessel;
            ExtinctionPerM = 0.0;
        }

        bool visible = false;
        if (vessel is { IsDestroyed: false } && bridge!.Universe.GetDominantBody(vessel.Position) is { Atmosphere: null } body)
            visible = Blow(vessel, body, bridge.Universe.CurrentTime);
        if (Visible != visible) Visible = visible;
    }

    private bool Blow(Vessel vessel, CelestialBody body, double time)
    {
        Vector3d up = body.GetGeodeticUp(vessel.Position);
        double height = vessel.GetAltitude(body);
        Vector3d thrust = vessel.Orientation.Rotate(vessel.Parts.GetTotalThrust());
        double newtons = thrust.Magnitude;
        double cosine = newtons > 0.0 ? thrust.Dot(up) / newtons : 0.0;
        var (extinction, radius) = SurfaceDust.Evaluate(newtons, height, cosine);
        if (extinction > 0.0)
        {
            (ExtinctionPerM, ErosionRadiusM, _lastBlownTime) = (extinction, radius, time);
            // The plume meets the ground where the engine points.
            Vector3d foot = -thrust * (System.Math.Max(height, 0.0) / (newtons * cosine));
            Vector3 y = ToGodot(up);
            Vector3 x = y.Cross(Mathf.Abs(y.X) < 0.9f ? Vector3.Right : Vector3.Back).Normalized();
            Transform = new Transform3D(new Basis(x, y, x.Cross(y)).Scaled(Vector3.One / MetresPerRenderUnit),
                ToGodot(foot / MetresPerRenderUnit));
        }
        else if (ExtinctionPerM <= 0.0) return false;
        else Position = ToGodot(-up * (height / MetresPerRenderUnit));

        // Nothing holds the grains up or slows them: once the engine stops, the ground clears from inside.
        ClearRadiusM = (time - _lastBlownTime) * SurfaceDust.GrainSpeedMps;
        if (ClearRadiusM > ReachM)
        {
            ExtinctionPerM = 0.0;
            return false;
        }

        BindGround(vessel, body, time);
        _material.SetShaderParameter("extinction", (float)ExtinctionPerM);
        _material.SetShaderParameter("erosion_radius_m", (float)ErosionRadiusM);
        _material.SetShaderParameter("clear_radius_m", (float)ClearRadiusM);
        _material.SetShaderParameter("streak_phase",
            (float)Mathf.PosMod(time * SurfaceDust.GrainSpeedMps / StreakLengthM, 256.0));
        return true;
    }

    /// <summary>The dust has the colour and the light of the ground it comes from.</summary>
    private void BindGround(Vessel vessel, CelestialBody body, double time)
    {
        if (_groundBodyId != body.Id
            && GetTree().Root.FindChild(body.Name + "_mesh", true, false) is MeshInstance3D globe
            && globe.GetSurfaceOverrideMaterial(0) is ShaderMaterial ground)
        {
            _groundBodyId = body.Id;
            foreach (string name in new[] { "surface_tex", "surface_tint", "tex_amount" })
                _material.SetShaderParameter(name, ground.GetShaderParameter(name));
        }
        body.GetGeodeticCoordinatesAtTime(vessel.Position, time, out double latitude, out double longitude, out _);
        _material.SetShaderParameter("surface_uv",
            new Vector2((float)(longitude / 360.0 + 0.5), (float)(0.5 - latitude / 180.0)));
        if (SunController.Instance is { } light && SimulationBridge.Instance?.Universe?.GetBody("sun") is { } sunBody)
        {
            Vector3d sun = light.GetVisualSunDirection(body, vessel.Position, (sunBody.Position - vessel.Position).Normalized);
            _material.SetShaderParameter("sun_dir", Transform.Basis.Orthonormalized().Transposed() * ToGodot(sun));
        }
        _material.SetShaderParameter("solar_visibility", SunController.SolarVisibility);
    }

    private static Vector3 ToGodot(Vector3d v) => new((float)v.X, (float)v.Y, (float)v.Z);
}
