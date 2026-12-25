namespace Exosphere.Game;

using Godot;

/// <summary>
/// Presentation only: draws the clouds in front of the Earth once per frame, at the resolution the
/// graphics preset gives them, for the globe and the local ground to share. Without it each of them
/// integrates the same clouds again at every pixel. The Compatibility renderer has no linear HDR
/// canvas and keeps that path.
/// </summary>
public partial class CloudLayer : Node
{
    public static CloudLayer? Instance { get; private set; }
    public bool PresentationEnabled { get; set; } = true;

    private readonly List<ShaderMaterial> _consumers = new();
    private SubViewport _view = null!;
    private ColorRect _rect = null!;
    private ShaderMaterial _material = null!;
    private ShaderMaterial? _globe;
    private bool _supported, _active, _drawn;

    public override void _Ready()
    {
        Instance = this;
        // After the camera, the floating origin and the Sun, so the layer matches the frame it is
        // seen in. Always: the camera still moves while the game is paused.
        ProcessPriority = 40;
        ProcessMode = ProcessModeEnum.Always;
        _supported = RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility";
        if (!_supported) return;
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/cloud_layer.gdshader") };
        _view = new SubViewport
        {
            Name = "CloudLayerView", Disable3D = true, UseHdr2D = true, TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        };
        _rect = new ColorRect { Material = _material };
        _view.AddChild(_rect);
        AddChild(_view);
        RenderingServer.FramePostDraw += OnFramePostDraw;
    }

    /// <summary>Lets a material that calls surface_weather_radiance read the layer.</summary>
    public static void Attach(ShaderMaterial material, bool globe = false)
    {
        if (Instance is not { _supported: true } layer) return;
        if (globe) layer._globe = material;
        if (layer._consumers.Contains(material)) return;
        material.SetShaderParameter("cloud_layer_tex", layer._view.GetTexture());
        material.SetShaderParameter("cloud_layer_enabled", layer._active && layer._drawn);
        layer._consumers.Add(material);
    }

    public override void _Process(double delta)
    {
        if (!_supported) return;
        var viewport = GetViewport();
        var camera = viewport.GetCamera3D();
        var universe = SimulationBridge.Instance?.Universe;
        var earth = universe?.GetBody("earth");
        bool active = PresentationEnabled && !viewport.Disable3D && camera != null && _globe != null
            && earth?.Atmosphere?.Optics is { HasCloudLayer: true } && !SkyController.CloudsDisabled;
        if (active) Bind(viewport, camera!, earth!, universe!.CurrentTime);
        if (active == _active) return;
        _active = active;
        _drawn = false;
        _view.RenderTargetUpdateMode = active ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        Publish();
    }

    private void Bind(Viewport viewport, Camera3D camera, Exosphere.Simulation.CelestialBody earth, double time)
    {
        var target = (Vector2)viewport.GetTexture().GetSize() * viewport.Scaling3DScale
            * GraphicsSettings.CloudLayerScale;
        var size = new Vector2I(Mathf.Max(Mathf.CeilToInt(target.X), 16), Mathf.Max(Mathf.CeilToInt(target.Y), 16));
        if (_view.Size != size)
        {
            _view.Size = size;
            _rect.Size = size;
        }
        PlanetMaterials.BindEarthClouds(_material, earth, time);
        PlanetMaterials.BindSurfaceOptics(_material, earth.Atmosphere!.Optics, earth.Atmosphere.MaxAltitude);
        PlanetMaterials.BindSurfaceLuts(_material);
        _material.SetShaderParameter("physical_camera_up", FloatingOrigin.CameraEarthRadialUp);
        _material.SetShaderParameter("physical_camera_altitude_m", (float)FloatingOrigin.CameraEarthRadialAltitudeM);
        _material.SetShaderParameter("physical_planet_radius_m", (float)FloatingOrigin.CameraEarthRadiusM);
        var basis = camera.GetCameraTransform().Basis.Orthonormalized();
        var projection = camera.GetCameraProjection();
        _material.SetShaderParameter("camera_forward", -basis.Z);
        _material.SetShaderParameter("camera_right", basis.X / projection.X.X);
        _material.SetShaderParameter("camera_up", basis.Y / projection.Y.Y);
        // The Sun of the globe, so both agree through eclipses and twilight.
        _material.SetShaderParameter("sun_dir", _globe!.GetShaderParameter("sun_dir"));
        _material.SetShaderParameter("solar_visibility", _globe.GetShaderParameter("solar_visibility"));
    }

    // The consumers switch to the layer once it holds an image.
    private void OnFramePostDraw()
    {
        if (!_active || _drawn) return;
        _drawn = true;
        Publish();
    }

    private void Publish()
    {
        foreach (var material in _consumers)
            material.SetShaderParameter("cloud_layer_enabled", _active && _drawn);
    }

    public override void _ExitTree()
    {
        if (_supported)
        {
            RenderingServer.FramePostDraw -= OnFramePostDraw;
            _active = false;
            Publish();
        }
        if (Instance == this) Instance = null;
    }
}
