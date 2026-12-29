namespace Exosphere.Game;

using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Visual;

/// <summary>
/// Ground of the Moon under a vehicle below <see cref="ShowAltitudeM"/>: the globe's map with the craters of
/// <see cref="LunarRelief"/> down to 0.25 m and their shadows. Four square fields around the vehicle, each with
/// the larger craters in their own places, are refined by one repeating square of small ones. A worker builds
/// them; one polar mesh that reaches past the horizon reads their heights and replaces the globe.
/// </summary>
public partial class LunarTerrainController : Node3D
{
    private const double ShowAltitudeM = 130_000.0;
    private const double MetresPerUnit = 2.8;
    private const int Size = 1024;
    private const int TileSize = 2048;
    private const double TileTexels = 256.0; // width of the repeating square in texels of its level
    private const int Rings = 400, Spokes = 384;
    /// <summary>Beyond the feet of the lunar module, 4.7 m from its axis.</summary>
    private const double ClearRadiusM = 7.0;
    private const double ClearingAltitudeM = 500.0;
    private const double SunToleranceRad = 0.0015;

    // As TEXEL_M in lunar_terrain.gdshader; powers of two, or a crater would move from field to field.
    private static readonly double[] TexelM = { 1.0, 4.0, 32.0, 256.0 };
    // A finer field is of no use higher up.
    private static readonly double[] TopAltitudeM = { 1_500.0, 8_000.0, 60_000.0, double.PositiveInfinity };

    private sealed class Level
    {
        public bool Ready;
        public Vector3d Centre, AxisX, AxisZ, Sun;
        public Vector3d? Clearing;
        public double TileX, TileZ;
    }

    private sealed record Built(int Index, Level Level, Image Field, Image Height);

    private readonly Level[] _levels = { new(), new(), new(), new() };
    private Task<Built>? _work;
    private Vector3d _tileSun;
    private bool _tileReady;
    private Vector3d? _clearing;
    private double _earthTimer;

    private MeshInstance3D? _mesh;
    private MeshInstance3D? _globe;
    private ShaderMaterial _material = null!;
    private Texture2DArray _fields = null!, _heights = null!;
    private ImageTexture? _tileField, _tileHeight;
    private Camera3D? _camera;

    public override void _Ready() => Visible = false;

    public override void _Process(double delta)
    {
        var bridge = SimulationBridge.Instance;
        if (bridge?.Universe?.GetBody("moon") is not { } moon) return;
        _globe ??= GetTree().Root.FindChild(moon.Name + "_mesh", true, false) as MeshInstance3D;
        BindEarthshine(bridge.Universe, moon, delta);

        var vessel = bridge.ActiveVessel;
        bool near = vessel != null && bridge.Universe.GetDominantBody(vessel.Position).Id == "moon"
            && vessel.GetAltitude(moon) < ShowAltitudeM;
        // It appears complete; a field that a descent adds later comes in slowly.
        bool complete = near && Draw(bridge.Universe, moon, vessel!, delta);
        Show(near && (Visible || complete));
    }

    private void Show(bool visible)
    {
        if (Visible == visible) return;
        Visible = visible;
        if (_globe != null) _globe.Visible = !visible;
    }

    /// <summary>Places the ground and tells whether every field of use at this altitude is there.</summary>
    private bool Draw(Universe universe, CelestialBody moon, Vessel vessel, double delta)
    {
        if (_mesh == null) BuildMesh();
        double radius = moon.Radius, altitude = vessel.GetAltitude(moon);
        moon.GetRotatingBasis(out var lon0, out var lon90, out var north);
        Vector3d Fixed(Vector3d v) => new(v.Dot(lon0), v.Dot(lon90), v.Dot(north));
        Vector3d up = (vessel.Position - moon.Position).Normalized;
        Vector3d ground = Fixed(up);
        Vector3d velocity = Fixed(vessel.GetSurfaceVelocity(moon));
        var sunBody = universe.GetBody("sun");
        Vector3d physical = sunBody == null ? up : (sunBody.Position - vessel.Position).Normalized;
        Vector3d sun = Fixed(SunController.Instance?.GetVisualSunDirection(moon, vessel.Position, physical) ?? physical);

        AimClearing(ground, velocity, altitude, radius);
        Collect();
        if (_work == null) Order(ground, velocity, sun, altitude, radius);

        // Node axes: x east, y up, z south, one unit a metre, on the sphere under the vehicle.
        var (east, south) = Axes(ground);
        Vector3d World(Vector3d v) => lon0 * v.X + lon90 * v.Y + north * v.Z;
        GlobalTransform = new Transform3D(
            new Basis(ToGodot(World(east)), ToGodot(up), ToGodot(World(south))).Scaled(Vector3.One / (float)MetresPerUnit),
            ToGodot(up * (-altitude / MetresPerUnit)));

        for (int i = 0; i < _levels.Length; i++)
        {
            var level = _levels[i];
            double width = TexelM[i] * Size;
            Vector3d shift = (ground - level.Centre) * radius;
            Vector4 Row(Vector3d axis) => new((float)(east.Dot(axis) / width), (float)(ground.Dot(axis) / width),
                (float)(south.Dot(axis) / width), (float)(shift.Dot(axis) / width + 0.5));
            _rowsU[i] = Row(level.AxisX);
            _rowsV[i] = Row(level.AxisZ);
            _tiles[i] = new Vector2((float)level.TileX, (float)level.TileZ);
            _ready[i] = !level.Ready ? 0f : Visible ? Mathf.Min(_ready[i] + (float)delta, 1f) : 1f;
        }
        _material.SetShaderParameter("level_u", _rowsU);
        _material.SetShaderParameter("level_v", _rowsV);
        _material.SetShaderParameter("tile_offset", _tiles);
        _material.SetShaderParameter("level_ready", _ready);
        // Body axes of the map: x longitude 0, y north, z 90 degrees east.
        _material.SetShaderParameter("node_to_body", new Basis(
            new Vector3((float)east.X, (float)east.Z, (float)east.Y),
            new Vector3((float)ground.X, (float)ground.Z, (float)ground.Y),
            new Vector3((float)south.X, (float)south.Z, (float)south.Y)));
        var feet = _levels[0].Clearing is { } site ? (site - ground) * radius : new Vector3d(1e6, 0.0, 0.0);
        _material.SetShaderParameter("touchdown_m", new Vector2((float)feet.Dot(east), (float)feet.Dot(south)));
        _material.SetShaderParameter("solar_visibility", SunController.SolarVisibility);

        if (_camera == null || !IsInstanceValid(_camera))
            _camera = GetTree().Root.FindChild("Camera3D", true, false) as Camera3D;
        double eye = System.Math.Max(altitude + (_camera?.GlobalPosition.Dot(ToGodot(up)) ?? 0f) * MetresPerUnit, 2.0);
        double cosine = radius / (radius + eye);
        // Past the horizon by as much as a 200 m rise can still be seen.
        double reach = radius * System.Math.Sqrt(1.0 - cosine * cosine) + 26_000.0;
        _material.SetShaderParameter("reach_m", (float)reach);
        _material.SetShaderParameter("near_m", (float)System.Math.Clamp(eye * 0.02, 0.5, 2_000.0));
        return _work == null;
    }

    private readonly Vector4[] _rowsU = new Vector4[4], _rowsV = new Vector4[4];
    private readonly Vector2[] _tiles = new Vector2[4];
    private readonly float[] _ready = new float[4];

    /// <summary>
    /// The physics stands the vehicle on the smooth sphere, so the drawing keeps craters away from where it
    /// comes down: halfway along the ground it would still cover at its present speed.
    /// </summary>
    private void AimClearing(Vector3d ground, Vector3d velocity, double altitude, double radius)
    {
        double climb = velocity.Dot(ground);
        if (altitude > ClearingAltitudeM || (climb > -0.05 && altitude > 5.0)) return;
        double time = System.Math.Clamp(altitude / System.Math.Max(-climb, 1.0), 0.0, 60.0);
        Vector3d target = (ground + (velocity - ground * climb) * (0.5 * time / radius)).Normalized;
        if (_clearing is { } old && (old - target).Magnitude * radius < System.Math.Max(2.0, 0.15 * altitude)) return;
        _clearing = target;
    }

    private void Order(Vector3d ground, Vector3d velocity, Vector3d sun, double altitude, double radius)
    {
        if (!_tileReady || Angle(_tileSun, sun) > SunToleranceRad)
        {
            var (east, south) = Axes(ground);
            double x = sun.Dot(east), z = sun.Dot(south), tangent = sun.Dot(ground) / System.Math.Max(System.Math.Sqrt(x * x + z * z), 1e-6);
            _tileSun = sun;
            _work = Task.Run(() => BuildTile(x, z, tangent));
            return;
        }
        double speed = (velocity - ground * velocity.Dot(ground)).Magnitude;
        // The widest field first: without it there is nothing to draw.
        for (int i = _levels[^1].Ready ? 0 : _levels.Length - 1; i < _levels.Length; i++)
        {
            double width = TexelM[i] * Size;
            if (altitude > TopAltitudeM[i] || speed > width / 8.0) continue;
            var level = _levels[i];
            if (level.Ready && (level.Centre - ground).Magnitude * radius < width / 8.0
                && Angle(level.Sun, sun) < SunToleranceRad && level.Clearing == _clearing) continue;
            var (east, south) = Axes(ground);
            var next = new Level { Ready = true, Centre = ground, AxisX = east, AxisZ = south, Sun = sun, Clearing = _clearing };
            // The repeating square keeps its place on the ground when the field moves over it.
            Vector3d moved = level.Ready ? (ground - level.Centre) * radius : Vector3d.Zero;
            next.TileX = Mathf.PosMod(level.TileX + moved.Dot(east) / (TileTexels * TexelM[i]), 1.0);
            next.TileZ = Mathf.PosMod(level.TileZ + moved.Dot(south) / (TileTexels * TexelM[i]), 1.0);
            int index = i;
            _work = Task.Run(() => BuildLevel(index, next, radius));
            return;
        }
    }

    private void Collect()
    {
        if (_work is not { IsCompleted: true } done) return;
        _work = null;
        if (done.IsFaulted) { GD.PushError($"[LunarTerrain] {done.Exception?.GetBaseException().Message}"); return; }
        var built = done.Result;
        if (built.Index < 0)
        {
            (_tileField, _tileHeight) = (ImageTexture.CreateFromImage(built.Field), ImageTexture.CreateFromImage(built.Height));
            _material.SetShaderParameter("tile_field", _tileField);
            _material.SetShaderParameter("tile_height", _tileHeight);
            _tileReady = true;
            return;
        }
        _fields.UpdateLayer(built.Field, built.Index);
        _heights.UpdateLayer(built.Height, built.Index);
        _levels[built.Index] = built.Level;
    }

    private static Built BuildLevel(int index, Level level, double radius)
    {
        var field = new ReliefField(Size, TexelM[index], repeats: false);
        field.Stamp(LunarRelief.CratersAround(level.Centre, level.AxisX, level.AxisZ, 0.5 * Size * TexelM[index],
            4.0 * TexelM[index], radius, level.Clearing, ClearRadiusM));
        double x = level.Sun.Dot(level.AxisX), z = level.Sun.Dot(level.AxisZ);
        field.Illuminate(x, z, level.Sun.Dot(level.Centre) / System.Math.Max(System.Math.Sqrt(x * x + z * z), 1e-6), radius);
        return new Built(index, level, FieldImage(field), HeightImage(field));
    }

    /// <summary>Craters from 0.25 to 4 m for the 1 m field; the counts have no scale, so the coarser fields enlarge the same square.</summary>
    private static Built BuildTile(double towardX, double towardZ, double tangent)
    {
        var field = new ReliefField(TileSize, TileTexels / TileSize, repeats: true);
        field.Stamp(LunarRelief.RepeatingCraters(TileTexels, 0.25, 4.0, seed: 1969));
        field.Illuminate(towardX, towardZ, tangent);
        return new Built(-1, new Level(), FieldImage(field), HeightImage(field));
    }

    private static Image FieldImage(ReliefField field)
    {
        int size = field.Size;
        var pixels = new System.Half[size * size * 4];
        for (int row = 0; row < size; row++)
        for (int column = 0; column < size; column++)
        {
            int from = row * size + column, to = from * 4;
            var (x, z) = field.SlopeAt(column, row);
            pixels[to] = (System.Half)x;
            pixels[to + 1] = (System.Half)z;
            pixels[to + 2] = (System.Half)field.Lit[from];
            pixels[to + 3] = (System.Half)field.Albedo[from];
        }
        var image = Image.CreateFromData(size, size, false, Image.Format.Rgbah, MemoryMarshal.AsBytes<System.Half>(pixels).ToArray());
        image.GenerateMipmaps();
        return image;
    }

    private static Image HeightImage(ReliefField field) => Image.CreateFromData(field.Size, field.Size, false,
        Image.Format.Rf, MemoryMarshal.AsBytes<float>(field.HeightM).ToArray());

    /// <summary>East and south at a body-fixed direction (east is undefined at the poles: any axis does there).</summary>
    private static (Vector3d East, Vector3d South) Axes(Vector3d up)
    {
        Vector3d east = new Vector3d(0.0, 0.0, 1.0).Cross(up);
        if (east.Magnitude < 1e-3) east = new Vector3d(0.0, 1.0, 0.0).Cross(up);
        east = east.Normalized;
        return (east, east.Cross(up));
    }

    private static double Angle(Vector3d a, Vector3d b) => (a - b).Magnitude;

    /// <summary>The Earth lights the near side at night, by the share of it that the Sun lights.</summary>
    private void BindEarthshine(Universe universe, CelestialBody moon, double delta)
    {
        _earthTimer -= delta;
        if (_earthTimer > 0.0 || universe.GetBody("earth") is not { } earth || universe.GetBody("sun") is not { } sun) return;
        _earthTimer = 1.0;
        Vector3d toEarth = (earth.Position - moon.Position).Normalized;
        double phase = System.Math.Acos(System.Math.Clamp(-toEarth.Dot((sun.Position - earth.Position).Normalized), -1.0, 1.0));
        float share = (float)NightIllumination.EarthShare(phase);
        foreach (var material in new[] { _globe?.GetSurfaceOverrideMaterial(0) as ShaderMaterial, _mesh == null ? null : _material })
        {
            material?.SetShaderParameter("earth_dir", ToGodot(toEarth));
            material?.SetShaderParameter("earth_share", share);
        }
    }

    private void BuildMesh()
    {
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/lunar_terrain.gdshader") };
        _material.SetShaderParameter("map_tex", GD.Load<Texture2D>("res://assets/textures/moon.jpg"));
        _material.SetShaderParameter("clear_radius_m", (float)ClearRadiusM);
        _material.SetShaderParameter("day_gain", PlanetMaterials.MoonDayGain);
        _fields = Layers(Image.Format.Rgbah, mipmaps: true);
        _heights = Layers(Image.Format.Rf, mipmaps: false);
        _material.SetShaderParameter("level_field", _fields);
        _material.SetShaderParameter("level_height", _heights);

        // Bearing in x and z, ring from 0 to 1 in y: the shader spreads the rings from the feet to the horizon.
        var vertices = new Vector3[(Rings + 1) * Spokes];
        for (int ring = 0; ring <= Rings; ring++)
        for (int spoke = 0; spoke < Spokes; spoke++)
        {
            float angle = Mathf.Tau * spoke / Spokes;
            vertices[ring * Spokes + spoke] = new Vector3(Mathf.Cos(angle), (float)ring / Rings, Mathf.Sin(angle));
        }
        var triangles = new int[Rings * Spokes * 6];
        int next = 0;
        for (int ring = 0; ring < Rings; ring++)
        for (int spoke = 0; spoke < Spokes; spoke++)
        {
            int a = ring * Spokes + spoke, b = ring * Spokes + (spoke + 1) % Spokes, c = a + Spokes, d = b + Spokes;
            foreach (int vertex in (System.ReadOnlySpan<int>)[a, c, b, b, c, d]) triangles[next++] = vertex;
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Index] = triangles;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _mesh = new MeshInstance3D
        {
            Name = "LunarGround", Mesh = mesh, MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(Vector3.One * -1e6f, Vector3.One * 2e6f),
        };
        AddChild(_mesh);
        _earthTimer = 0.0;
    }

    private Texture2DArray Layers(Image.Format format, bool mipmaps)
    {
        var images = new Godot.Collections.Array<Image>();
        for (int i = 0; i < _levels.Length; i++) images.Add(Image.CreateEmpty(Size, Size, mipmaps, format));
        var layers = new Texture2DArray();
        layers.CreateFromImages(images);
        return layers;
    }

    private static Vector3 ToGodot(Vector3d v) => new((float)v.X, (float)v.Y, (float)v.Z);
}
