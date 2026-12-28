namespace Exosphere.Game;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Visual;
using Godot;

/// <summary>
/// Local Martian terrain for low flight: the hills of <see cref="MarsRelief"/> over the reference
/// sphere, tinted from the same map as the globe. The patch is fixed to Mars and rebuilt around
/// the vessel when it has flown <see cref="RecenterCells"/> cells, so the vessel moves over the
/// hills instead of carrying them along. Analogous to <see cref="LaunchPadController"/> for Earth.
/// </summary>
public partial class MarsTerrainController : Node3D
{
    private const int   Grid      = 192;     // cells per side, 240 km across
    private const int   RecenterCells = 16;  // 20 km
    private const float ShowAlt   = 12000f;  // m: terrain visible below this altitude
    private const double MetresPerUnit = 2.8;
    // Contact happens on the reference sphere, so the hills give way where the vessel comes down.
    private const double LandingAltitudeM = 3_000.0;
    private const double ClearingRadiusM = 1_500.0;
    private const double ClearingEdgeM = 6_000.0;

    private Image? _map;
    private MarsRelief.Cell _center;
    private Vector3d _anchor;    // body-fixed direction of the patch centre
    private Vector3d? _clearing; // body-fixed direction of the landing clearing
    private MeshInstance3D? _mesh;
    private ShaderMaterial? _material;
    private Vector3 _lastSunDir;
    private float _lastSolarVisibility = float.NaN;

    public override void _Ready()
    {
        // Earth is the normal entry body. Building the procedural mesh here would
        // spend the first visible frame doing synchronous terrain work for a planet the
        // player has not reached. Keep the node inert until Mars is actually near.
        Visible = false;
    }

    private void EnsureMesh()
    {
        if (_mesh != null) return;

        _mesh = new MeshInstance3D { Name = "MarsSurface" };
        _material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://assets/shaders/mars_terrain.gdshader")
        };
        _material.SetShaderParameter("solar_visibility", 1.0f);
        _material.SetShaderParameter("night_floor", PlanetMaterials.StarlitFloor);
        _mesh.MaterialOverride = _material;
        AddChild(_mesh);
        _map = GD.Load<Texture2D>("res://assets/textures/mars.jpg").GetImage();
        if (_map.IsCompressed()) _map.Decompress();
    }

    public override void _Process(double delta)
    {
        var bridge = SimulationBridge.Instance;
        var vessel = bridge?.ActiveVessel;
        var universe = bridge?.Universe;
        if (vessel == null || universe == null) { Visible = false; return; }

        var mars = universe.GetBody("mars");
        if (mars == null) { Visible = false; return; }

        var body = universe.GetDominantBody(vessel.Position);
        double alt = vessel.GetAltitude(mars);
        if (body.Id != "mars" || alt > ShowAlt) { Visible = false; return; }

        EnsureMesh();
        Visible = true;

        if (_material != null)
        {
            float visibility = SunController.SolarVisibility;
            if (float.IsNaN(_lastSolarVisibility)
                || Mathf.Abs(visibility - _lastSolarVisibility) > 1e-4f)
            {
                _material.SetShaderParameter("solar_visibility", visibility);
                _lastSolarVisibility = visibility;
            }

            var sun = universe.GetBody("sun");
            if (sun != null)
            {
                var physicalDirection = (sun.Position - vessel.Position).Normalized;
                var visualDirection = SunController.Instance != null
                    ? SunController.Instance.GetVisualSunDirection(
                        mars, vessel.Position, physicalDirection)
                    : physicalDirection;
                var sunDir = new Vector3(
                    (float)visualDirection.X,
                    (float)visualDirection.Y,
                    (float)visualDirection.Z).Normalized();
                if (_lastSunDir == Vector3.Zero
                    || _lastSunDir.DistanceSquaredTo(sunDir) > 1e-10f)
                {
                    _material.SetShaderParameter("sun_dir", sunDir);
                    _lastSunDir = sunDir;
                }
            }
        }

        mars.GetRotatingBasis(out var xAxis, out var yAxis, out var zAxis);
        var up = (vessel.Position - mars.Position).Normalized;
        var under = new Vector3d(up.Dot(xAxis), up.Dot(yAxis), up.Dot(zAxis));
        UpdatePatch(under, alt, mars.Radius);

        var anchor = mars.Position
            + (xAxis * _anchor.X + yAxis * _anchor.Y + zAxis * _anchor.Z) * mars.Radius;
        GlobalTransform = new Transform3D(
            new Basis(ToRender(xAxis), ToRender(yAxis), ToRender(zAxis)),
            ToRender((anchor - vessel.Position) / MetresPerUnit));
    }

    /// <summary>Rebuild the patch when the vessel has moved on or comes down among hills.</summary>
    private void UpdatePatch(Vector3d under, double altitude, double radius)
    {
        var cell = MarsRelief.CellAt(under);
        bool moved = _mesh!.Mesh == null || cell.Face != _center.Face
            || System.Math.Max(System.Math.Abs(cell.Column - _center.Column),
                System.Math.Abs(cell.Row - _center.Row)) > RecenterCells;
        bool landing = altitude < LandingAltitudeM && (_clearing == null
            || (_clearing.Value - under).Magnitude * radius > ClearingRadiusM);
        if (landing) _clearing = under;
        if (!moved && !landing) return;

        if (moved) _center = cell;
        _anchor = MarsRelief.DirectionOf(_center);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        _mesh.Mesh = BuildMesh(radius);
        GD.Print($"PERF_RENDER stage=mars_terrain_build grid={Grid} vertices={(Grid + 1) * (Grid + 1)}"
            + $" ms={timer.Elapsed.TotalMilliseconds:F0}");
    }

    private double HeightAt(Vector3d direction, double radius)
    {
        double height = MarsRelief.HeightM(direction, radius);
        if (_clearing is not { } clearing) return height;
        double distance = (direction - clearing).Magnitude * radius;
        double t = System.Math.Clamp((distance - ClearingRadiusM) / (ClearingEdgeM - ClearingRadiusM), 0.0, 1.0);
        return height * t * t * (3.0 - 2.0 * t);
    }

    private ArrayMesh BuildMesh(double radius)
    {
        const int side = Grid + 1;
        var positions = new Vector3[side * side];
        var normals = new Vector3[side * side];
        var colors = new Color[side * side];
        var places = new Vector2[side * side];
        for (int row = 0; row < side; row++)
        for (int column = 0; column < side; column++)
        {
            var cell = new MarsRelief.Cell(_center.Face,
                _center.Column + column - Grid / 2, _center.Row + row - Grid / 2);
            var direction = MarsRelief.DirectionOf(cell);
            double height = HeightAt(direction, radius);
            int i = row * side + column;
            positions[i] = ToRender((direction * (radius + height) - _anchor * radius) / MetresPerUnit);
            places[i] = new Vector2((float)(cell.Column * MarsRelief.CellSizeM),
                (float)(cell.Row * MarsRelief.CellSizeM));
            // The last cells thin out over the globe (alpha read by mars_terrain.gdshader).
            int border = System.Math.Min(System.Math.Min(column, Grid - column),
                System.Math.Min(row, Grid - row));
            colors[i] = MapColor(direction) with { A = Mathf.Min(border / (Grid * 0.15f), 1f) };
        }

        var triangles = new int[Grid * Grid * 6];
        int next = 0;
        for (int row = 0; row < side; row++)
        for (int column = 0; column < side; column++)
        {
            int i = row * side + column;
            var along = positions[column < Grid ? i + 1 : i] - positions[column > 0 ? i - 1 : i];
            var across = positions[row < Grid ? i + side : i] - positions[row > 0 ? i - side : i];
            normals[i] = along.Cross(across).Normalized();
            if (row == Grid || column == Grid) continue;
            // Clockwise from above: rows grow to the left of the columns.
            int a = i + side, b = a + 1, c = i + 1;
            foreach (int vertex in (System.ReadOnlySpan<int>)[a, b, c, a, c, i]) triangles[next++] = vertex;
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = positions;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.TexUV] = places;
        arrays[(int)Mesh.ArrayType.Index] = triangles;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>Linear colour of the globe's map at a body-fixed direction.</summary>
    private Color MapColor(Vector3d direction)
    {
        double longitude = System.Math.Atan2(direction.Y, direction.X) / (2.0 * System.Math.PI) + 0.5;
        double latitude = 0.5 - System.Math.Asin(System.Math.Clamp(direction.Z, -1.0, 1.0)) / System.Math.PI;
        double x = longitude * _map!.GetWidth() - 0.5, y = latitude * _map.GetHeight() - 0.5;
        int x0 = (int)System.Math.Floor(x), y0 = (int)System.Math.Floor(y);
        Color Texel(int dx, int dy) => _map.GetPixel(
            Mathf.PosMod(x0 + dx, _map.GetWidth()), Mathf.Clamp(y0 + dy, 0, _map.GetHeight() - 1));
        float fx = (float)(x - x0), fy = (float)(y - y0);
        return Texel(0, 0).Lerp(Texel(1, 0), fx).Lerp(Texel(0, 1).Lerp(Texel(1, 1), fx), fy).SrgbToLinear();
    }

    private static Vector3 ToRender(Vector3d v) => new((float)v.X, (float)v.Y, (float)v.Z);
}
