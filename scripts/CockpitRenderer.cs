namespace Exosphere.Game;

using Godot;

/// <summary>
/// First-person cabin. Built in vessel-LOCAL space and parented to the vessel render node so it
/// inherits the floating-origin orientation. CONTRACT: pilot eye at local (0, 36, 0.6) u,
/// forward = +Y (nose), up = -Z. A light bulkhead frames one wide window; below it a dark glass
/// console carries three displays (Screen0 centre / Screen1 / Screen2) that
/// <see cref="CockpitInstruments"/> drives with live telemetry. Visible only in the cockpit view.
/// </summary>
public partial class CockpitRenderer : Node3D
{
    public const float AuthoredEyeY = 36f;
    public const float AuthoredEyeZ = 0.6f;
    // Presentation-only fill: the IVA shell is closed to the scene sun, so a small
    // emissive floor keeps the frame/console readable without lighting the exterior.
    private const float InteriorKeyEnergy = 0.62f;
    private const float InteriorFillEnergy = 0.36f;
    // The cabin has a visibility layer of its own: the scene sun, whose shadow map is sized for a
    // launch complex, would paint shadow noise over walls a metre away. The window light stands in.
    private const uint InteriorLayer = 1u << 10;
    private const int Around = 96;
    private const float SunlightEnergy = 0.9f;

    private OmniLight3D _sunlight = null!;
    private OmniLight3D _entryGlow = null!;
    private DirectionalLight3D? _sun;

    public bool CockpitVisible { get => Visible; set => Visible = value; }

    public override void _Ready()
    {
        Visible = false;
        Build();
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        if (_sun == null || !IsInstanceValid(_sun))
        {
            _sun = GetTree().Root.FindChild("DirectionalLight3D", true, false) as DirectionalLight3D;
            if (_sun != null) _sun.LightCullMask &= ~InteriorLayer;
        }
        float blend = 1f - Mathf.Exp(-4f * (float)System.Math.Clamp(delta, 0.0, 0.25));
        // Sunlight comes through the window: it moves over the cabin as the vehicle turns.
        float direct = 0f;
        if (_sun != null)
        {
            Vector3 toSun = GlobalBasis.Inverse() * _sun.GlobalBasis.Z;
            direct = Mathf.SmoothStep(-0.05f, 0.45f, toSun.Y);
            var through = new Vector3(toSun.X * 1.1f, Mathf.Max(toSun.Y, 0.35f) * 1.9f, toSun.Z * 0.8f);
            _sunlight.Position = _sunlight.Position.Lerp(Point(0f, 0.30f, 0.15f) + through, blend);
            _sunlight.LightColor = _sun.LightColor;
        }
        float daylight = SunController.SolarVisibility * (0.22f + 0.78f * direct);
        _sunlight.LightEnergy = Mathf.Lerp(_sunlight.LightEnergy, SunlightEnergy * daylight, blend);
        // The plasma sheath is the brightest thing outside during entry.
        double flux = HUDController.LatestSnapshot?.StagnationHeatFluxWPerM2 ?? 0.0;
        float glow = double.IsFinite(flux) ? Mathf.SmoothStep(4e4f, 6e5f, (float)flux) : 0f;
        float flicker = 0.92f + 0.08f * Mathf.Sin(Time.GetTicksMsec() * 0.021f);
        _entryGlow.LightEnergy = Mathf.Lerp(_entryGlow.LightEnergy, 2.6f * glow * flicker, blend);
    }

    /// <summary>Metres-free cabin frame: right, up and forward of the pilot's eye, in render units.</summary>
    private static Vector3 Point(float right, float up, float forward) =>
        new(-right, AuthoredEyeY + forward, AuthoredEyeZ - up);

    private void Build()
    {
        var wall   = Mat(new Color(0.60f, 0.61f, 0.62f), 0.78f, 0f);
        var liner  = Mat(new Color(0.40f, 0.41f, 0.43f), 0.88f, 0f);
        var frameM = Mat(new Color(0.022f, 0.023f, 0.026f), 0.90f, 0f);
        var shroud = Mat(new Color(0.052f, 0.055f, 0.060f), 0.92f, 0f);
        var glass  = Mat(new Color(0.008f, 0.009f, 0.011f), 0.10f, 0f);
        var metal  = Mat(new Color(0.42f, 0.43f, 0.45f), 0.34f, 0.85f);
        var seatM  = Mat(new Color(0.11f, 0.115f, 0.125f), 0.85f, 0f);

        // Keep the shell from collapsing to pure black during eclipse and night.
        wall.EmissionEnabled = true;
        wall.Emission = new Color(0.010f, 0.012f, 0.016f);
        frameM.EmissionEnabled = true;
        frameM.Emission = new Color(0.004f, 0.005f, 0.007f);

        // ── Bulkhead: one curved panel from the window opening out to the liner ───
        const float windowUp = 0.27f, halfWidth = 1.19f, halfHeight = 0.52f;
        Vector3[] Opening(float grow, float forward) =>
            Ring(windowUp, halfWidth + grow, halfHeight + grow, forward, 5.5f);
        var outer = Ring(0.10f, 1.32f, 1.06f, 0.80f, 3.2f);
        var bulkhead = new List<Vector3[]>();
        for (int i = 0; i <= 8; i++)
        {
            float t = i / 8f;
            var inner = Opening(0.07f, 1.55f);
            var ring = new Vector3[inner.Length];
            for (int k = 0; k < ring.Length; k++)
            {
                ring[k] = inner[k].Lerp(outer[k], t);
                ring[k].Y = Mathf.Lerp(inner[k].Y, outer[k].Y, t * t * (1.6f - 0.6f * t));
            }
            bulkhead.Add(ring);
        }
        Loft("Bulkhead", bulkhead, wall);
        // Black seal, then the depth of the opening itself.
        Loft("WindowSeal", [Opening(0.072f, 1.540f), Opening(0.050f, 1.528f), Opening(0.0f, 1.545f),
            Opening(-0.020f, 1.62f), Opening(-0.030f, 1.76f)], frameM);

        // ── Liner behind the bulkhead, with the seams of its panels ───────────────
        Loft("Liner", [outer, Ring(0.06f, 1.40f, 1.12f, 0.2f, 3.2f), Ring(0.06f, 1.40f, 1.12f, -1.3f, 3.2f)], liner);
        foreach (float forward in new[] { 0.80f, 0.12f, -0.62f })
            Loft($"LinerSeam{forward}", [Ring(0.06f, 1.385f, 1.105f, forward + 0.008f, 3.2f),
                Ring(0.06f, 1.385f, 1.105f, forward - 0.008f, 3.2f)], frameM);
        Loft("Aft", [Ring(0.06f, 1.40f, 1.12f, -1.3f, 3.2f), Ring(0.06f, 0.02f, 0.02f, -1.3f, 3.2f)], liner);
        for (int side = -1; side <= 1; side += 2)
        {
            Tube($"Handrail{side}", Point(side * 1.12f, 0.62f, 0.72f), Point(side * 1.20f, 0.62f, -0.35f), 0.018f, metal);
            Tube($"HandrailPostA{side}", Point(side * 1.12f, 0.62f, 0.70f), Point(side * 1.26f, 0.68f, 0.70f), 0.013f, metal);
            Tube($"HandrailPostB{side}", Point(side * 1.20f, 0.62f, -0.33f), Point(side * 1.33f, 0.68f, -0.33f), 0.013f, metal);
        }

        // ── Console: a glare shield over one sweep of dark glass facing the pilot ──
        const float screenRadius = 0.92f, screenUp = -0.415f;
        var line = new Vector2(screenRadius, screenUp).Normalized();       // eye → screens (forward, up)
        var rise = new Vector2(-line.Y, line.X);                          // along the glass, upwards
        Vector3[] Sweep(float along, float behind, float extra = 0f)
        {
            var p = new Vector2(screenRadius, screenUp) + rise * along + line * behind;
            var points = new Vector3[49];
            for (int i = 0; i < points.Length; i++)
            {
                float angle = Mathf.DegToRad(Mathf.Lerp(-72f, 72f, i / 48f));
                points[i] = Point(Mathf.Sin(angle) * (p.X + extra), p.Y, Mathf.Cos(angle) * (p.X + extra));
            }
            return points;
        }
        Loft("ConsoleGlass", [Sweep(0.185f, 0.014f), Sweep(-0.185f, 0.014f)], glass, closed: false);
        Loft("GlareShield", [Sweep(0.182f, 0.010f), Sweep(0.192f, -0.022f), Sweep(0.212f, -0.030f),
            Sweep(0.232f, -0.012f), Sweep(0.262f, 0.12f), Sweep(0.31f, 0.75f)], shroud, closed: false);
        Loft("ConsoleLip", [Sweep(-0.182f, 0.012f), Sweep(-0.200f, -0.030f), Sweep(-0.225f, -0.032f),
            Sweep(-0.40f, 0.05f), Sweep(-0.95f, 0.25f)], shroud, closed: false);

        var screenM = Mat(new Color(0.008f, 0.009f, 0.011f), 0.2f, 0f);
        var quad = new QuadMesh { Size = new Vector2(0.462f, 0.308f) };
        AddScreen("Screen0", quad, screenM, 0f);
        AddScreen("Screen1", quad, screenM, 30.5f);
        AddScreen("Screen2", quad, screenM, -30.5f);
        void AddScreen(string name, Mesh mesh, StandardMaterial3D mat, float degrees)
        {
            float a = Mathf.DegToRad(degrees);
            AddFacing(name, mesh, mat, Point(Mathf.Sin(a) * screenRadius, screenUp, Mathf.Cos(a) * screenRadius));
        }

        // ── Overhead switches and the two seats ───────────────────────────────────
        Box("OverheadPanel", new Vector3(0.95f, 0.46f, 0.05f), shroud, Point(0f, 1.02f, 0.42f), new Vector3(-14f, 0f, 0f));
        for (int row = 0; row < 3; row++)
        for (int i = -5; i <= 5; i++)
            Box($"OverheadSwitch{row}_{i}", new Vector3(0.030f, 0.055f, 0.030f), metal,
                Point(i * 0.078f, 0.985f - row * 0.004f, 0.28f + row * 0.13f), new Vector3(-14f, 0f, 0f));
        for (int s = -1; s <= 1; s += 2)
        {
            Box($"SeatPan{s}", new Vector3(0.5f, 0.55f, 0.16f), seatM, Point(s * 0.42f, -0.62f, -0.35f), Vector3.Zero);
            Box($"SeatBack{s}", new Vector3(0.5f, 0.16f, 0.85f), seatM, Point(s * 0.42f, -0.15f, -0.75f), new Vector3(14f, 0f, 0f));
        }

        // ── Light ─────────────────────────────────────────────────────────────────
        Light(Point(0f, 0.85f, 0.35f), 3.2f, new Color(1.00f, 0.95f, 0.88f)).LightEnergy = InteriorKeyEnergy;
        Light(Point(0f, -0.16f, 0.55f), 1.7f, new Color(0.62f, 0.76f, 0.95f)).LightEnergy = InteriorFillEnergy;
        _sunlight = Light(Point(0f, 0.30f, 1.8f), 4.2f, Colors.White);
        _entryGlow = Light(Point(0f, 0.25f, 1.75f), 4.0f, new Color(1.0f, 0.42f, 0.16f));
        _sunlight.LightSpecular = 0.25f;
        _entryGlow.LightSpecular = 0.25f;
    }

    /// <summary>A rounded rectangle around the forward axis, as a superellipse of the given power.</summary>
    private static Vector3[] Ring(float centreUp, float halfWidth, float halfHeight, float forward, float power)
    {
        var ring = new Vector3[Around];
        for (int i = 0; i < Around; i++)
        {
            float a = i * Mathf.Tau / Around;
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            ring[i] = Point(Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 2f / power) * halfWidth,
                centreUp + Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), 2f / power) * halfHeight, forward);
        }
        return ring;
    }

    private void Loft(string name, IReadOnlyList<Vector3[]> rings, StandardMaterial3D material, bool closed = true)
    {
        using var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        tool.SetSmoothGroup(0);
        int count = rings[0].Length;
        foreach (var ring in rings)
            foreach (var point in ring) tool.AddVertex(point);
        for (int r = 0; r + 1 < rings.Count; r++)
        for (int i = 0; i < (closed ? count : count - 1); i++)
        {
            int a = r * count + i, b = r * count + (i + 1) % count, c = a + count, d = b + count;
            foreach (int index in new[] { a, c, b, b, c, d }) tool.AddIndex(index);
        }
        tool.GenerateNormals();
        // Panels are seen from one side only; which one depends on the sweep.
        material.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        Add(name, tool.Commit(), material, Transform3D.Identity);
    }

    private void Tube(string name, Vector3 from, Vector3 to, float radius, StandardMaterial3D material)
    {
        Vector3 axis = (to - from).Normalized();
        Vector3 side = axis.Cross(Mathf.Abs(axis.X) < 0.9f ? Vector3.Right : Vector3.Up).Normalized();
        var mesh = new CylinderMesh
        {
            TopRadius = radius, BottomRadius = radius, Height = from.DistanceTo(to), RadialSegments = 12, Rings = 0,
        };
        Add(name, mesh, material, new Transform3D(new Basis(side, axis, side.Cross(axis)), (from + to) * 0.5f));
    }

    private void Box(string name, Vector3 size, StandardMaterial3D material, Vector3 position, Vector3 degrees) =>
        Add(name, new BoxMesh { Size = size }, material, new Transform3D(
            Basis.FromEuler(degrees * (Mathf.Pi / 180f)), position));

    // Places a quad with its visible (+Z) face toward the pilot eye.
    private void AddFacing(string name, Mesh mesh, StandardMaterial3D material, Vector3 position)
    {
        Vector3 facing = (Point(0f, 0f, 0f) - position).Normalized();
        Vector3 right = Vector3.Forward.Cross(facing).Normalized();
        Add(name, mesh, material, new Transform3D(new Basis(right, facing.Cross(right).Normalized(), facing), position));
    }

    private void Add(string name, Mesh mesh, StandardMaterial3D material, Transform3D transform)
    {
        var node = new MeshInstance3D
        {
            Name = name, Mesh = mesh, Transform = transform, Layers = InteriorLayer,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        node.SetSurfaceOverrideMaterial(0, material);
        AddChild(node);
    }

    private OmniLight3D Light(Vector3 position, float range, Color color)
    {
        var light = new OmniLight3D
        {
            Position = position, OmniRange = range, LightColor = color, LightEnergy = 0f,
            LightCullMask = InteriorLayer, LightSpecular = 0.4f,
        };
        AddChild(light);
        return light;
    }

    private static StandardMaterial3D Mat(Color albedo, float roughness, float metallic) => new()
    {
        AlbedoColor = albedo, Roughness = roughness, Metallic = metallic,
    };
}
