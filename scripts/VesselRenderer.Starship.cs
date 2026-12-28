namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Visual;

/// <summary>
/// Starship's ship: hull, heat shield, body flaps, catch pins and engine bay, drawn from the
/// measured stations of <see cref="StarshipAirframe"/>. Stations are metres above the lower
/// edge of the aft skirt.
/// </summary>
public partial class VesselRenderer
{
    private const float U = 1f / MetresPerUnit;

    private sealed class FlapRig
    {
        public required MeshInstance3D Blade;
        public required StarshipFlap Shape;
        public required int Side;
        public required string Role;
        public required float SkirtY;
    }

    // The blades stand where the physics has the surfaces: each one follows its own deflection.
    private readonly List<FlapRig> _flapRigs = new();

    private static float M(double metres) => (float)metres * U;

    /// <summary>Render angle about +Y, from +X toward +Z, of an azimuth from the tiled side.</summary>
    private static float AzimuthAngle(double azimuthDeg) => Mathf.Pi - Mathf.DegToRad((float)azimuthDeg);

    /// <summary>Height of the drawn skirt edge above the vessel datum, in render units.</summary>
    private float _shipSkirtY;

    /// <summary>Render-space bounds shared by the hull and its aerodynamic glow.</summary>
    public bool TryGetReentryHull(out Vector3 centre, out float halfLength, out float radius)
    {
        centre = Vector3.Zero;
        halfLength = 0f;
        radius = BodyR;
        if (TargetVessel == null) return false;
        bool ship = false;
        foreach (var part in TargetVessel.Parts.Parts)
            ship |= part.Definition.IsStarshipFamily
                && part.Definition.HasVehicleRole("ship_engines");
        if (!ship) return false;
        halfLength = M(StarshipAirframe.ShipHeightM) * 0.5f;
        centre = new Vector3(0f, _shipSkirtY + halfLength, 0f);
        return true;
    }

    /// <summary>Optical sheath sharing the rendered barrel/ogive profile; no physical geometry is changed.</summary>
    public ArrayMesh BuildReentrySheathMesh(float standOff)
    {
        float span = M(StarshipAirframe.ShipHeightM);
        float noseLength = M(StarshipAirframe.NoseLengthM);
        float barrelLength = span - noseLength;
        float radius = BodyR + standOff;
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        surface.AppendFrom(BuildCylindricalSectorMesh(radius, barrelLength, 0f, Mathf.Tau,
            radialSegments: 40, axialSegments: 12), 0,
            new Transform3D(Basis.Identity, Vector3.Down * (noseLength * 0.5f)));
        float NoseRadius(float u) => (float)VehicleVisualPhysics.TangentOgiveRadius(u, radius, noseLength);
        surface.AppendFrom(BuildOgiveSectorMesh(noseLength, NoseRadius, 0f, Mathf.Tau,
            axialSegments: 20, radialSegments: 40), 0,
            new Transform3D(Basis.Identity, Vector3.Up * (barrelLength - span * 0.5f)));
        return surface.Commit()!;
    }

    private void BuildStarshipSection(Vessel vessel)
    {
        float skirtY = _shipSkirtY;
        // One 1.83 m ring per weld line.
        var shipSteel = SteelMat(new Color(0.66f, 0.67f, 0.70f), 0.68f, 0.34f,
            weldSpacing: 1.83f * U, weldDepth: 0.055f);
        _shipSteelMats.Add(shipSteel);
        var bellyTiles = TileMat(tileScale: 15.0f);
        RegisterTileMat(TileCharZone.Belly, bellyTiles);
        var noseBlack = TileMat(rimStrength: 0.035f, tileScale: 13.0f);
        RegisterTileMat(TileCharZone.Nose, noseBlack);
        var fwdFlapTiles = TileMat(tileScale: 7.0f, planar: true);
        RegisterTileMat(TileCharZone.FwdFlap, fwdFlapTiles);
        var aftFlapTiles = TileMat(tileScale: 8.5f, planar: true);
        RegisterTileMat(TileCharZone.AftFlap, aftFlapTiles);
        var detailSteel = Mat(new Color(0.18f, 0.19f, 0.21f), 0.42f, 0.58f);
        var sootSteel = Mat(new Color(0.20f, 0.19f, 0.19f), 0.70f, 0.62f);

        // Tiles and steel share their edge and never overlap, so the seam cannot flicker.
        // The skirt, the barrel and the nose each carry their own tile line.
        _hullMesh = AddHullZone("Skirt", 0.0, StarshipAirframe.AftSectionTopM,
            StarshipAirframe.AftSkirtTileLineDeg, bellyTiles, shipSteel, skirtY);
        AddHullZone("Body", StarshipAirframe.AftSectionTopM, StarshipAirframe.NoseTileStepM,
            StarshipAirframe.BarrelTileLineDeg, bellyTiles, shipSteel, skirtY);
        AddHullZone("Nose", StarshipAirframe.NoseTileStepM, StarshipAirframe.ShipHeightM,
            StarshipAirframe.NoseTileLineDeg, noseBlack, shipSteel, skirtY);
        // Propellant reaches from the aft section to the payload bay.
        AddFrostBands("Ship", "tank", skirtY + M(StarshipAirframe.AftSectionTopM), skirtY + 32.9f * U, leewardOnly: true);
        AddLeewardDetails(skirtY, detailSteel);
        AddStarshipDetail("HullDetails", "ShipHullDetails", new Vector3(0f, skirtY, 0f));

        foreach (int side in new[] { 1, -1 })
        {
            string suffix = side > 0 ? "L" : "R";
            // The leeward faces of the forward flaps are bare; the aft flaps are tiled on both.
            AddFlap("FwdFlap" + suffix, StarshipAirframe.ForwardFlap, side, "command", skirtY,
                fwdFlapTiles, shipSteel, rootRadiusM: 0.30f, hinges: 3);
            AddFlap("AftFlap" + suffix, StarshipAirframe.AftFlap, side, "tank", skirtY,
                aftFlapTiles, aftFlapTiles, rootRadiusM: 0.45f, hinges: 4);
            AddShipCatchPin("CatchPin" + suffix, side, skirtY, noseBlack, detailSteel);
        }

        BuildShipEngineBay(skirtY, sootSteel);
        if (vessel.Parts.Parts.Any(p => p.Definition.Id == "starship_landing_gear"))
            AddStarshipLandingGear(skirtY);
        foreach (var part in vessel.Parts.Parts)
            _partNodes[part.InstanceId] = _hullMesh;
    }

    private MeshInstance3D AddHullZone(string name, double bottomM, double topM, double tileLineDeg,
        Material tiles, Material steel, float skirtY)
    {
        var stations = new List<double> { bottomM, topM };
        if (topM > StarshipAirframe.NoseBaseM)
        {
            stations.Add(StarshipAirframe.NoseBaseM);
            for (double z = StarshipAirframe.NoseBaseM + 0.5; z < topM; z += 0.5) stations.Add(z);
        }
        var profile = stations.Where(z => z >= bottomM).Distinct().Order()
            .Select(z => new Vector2(M(StarshipAirframe.ShipRadiusAt(z)), M(z))).ToList();
        float line = Mathf.DegToRad((float)tileLineDeg);
        var shield = new HistGeo();
        shield.Lathe(profile, 48, Mathf.Pi - line, Mathf.Pi + line);
        var leeward = new HistGeo();
        leeward.Lathe(profile, 32, Mathf.Pi + line, Mathf.Pi * 3f - line);
        var mesh = leeward.AppendTo(shield.AppendTo(null, tiles), steel)!;
        var node = new MeshInstance3D { Name = name, Mesh = mesh, Position = new Vector3(0f, skirtY, 0f) };
        AddChild(node);
        return node;
    }

    // Raceway, payload door, docking housings and quick-disconnect plates at their measured places.
    private void AddLeewardDetails(float skirtY, Material dark)
    {
        var kit = new HistMeshKit();
        var geo = kit[dark];
        const float r = (float)StarshipAirframe.HullRadiusM;
        geo.SurfaceBox(AzimuthAngle(180.0), r - 0.05f, 17.5f, 0.5f, 29.5f, 0.22f);
        // The payload door is a slot 0.85 m tall over 112° of the leeward side.
        float doorHalf = Mathf.DegToRad(56f);
        foreach (float z in new[] { 35.3f, 36.15f })
            geo.Lathe([new(r + 0.02f, z - 0.04f), new(r + 0.02f, z + 0.04f)], 32, -doorHalf, doorHalf);
        foreach (float end in new[] { 124f, 236f })
            geo.SurfaceBox(AzimuthAngle(end), r - 0.05f, 35.73f, 0.08f, 0.85f, 0.07f);
        foreach (var (azimuth, z) in new[] { (140f, 34.5f), (220f, 34.5f), (156f, 2.55f), (204f, 2.55f) })
        {
            Vector3 outward = ToV3(StarshipAirframe.Radial(azimuth));
            geo.Frustum(outward * (r - 0.2f) + Vector3.Up * z, outward * (r + 0.4f) + Vector3.Up * z, 0.4f, 0.3f, 14, capB: true);
        }
        foreach (float azimuth in new[] { 177.5f, 182.5f })
            geo.SurfaceBox(AzimuthAngle(azimuth), r - 0.05f, 3.05f, 0.27f, 0.87f, 0.25f);
        AddKit("ShipLeewardDetails", kit, skirtY);
    }

    /// <summary>
    /// One blade that turns about its hinge line, and the fixed strip that covers the hinge.
    /// Surface 0 of the blade is the leeward face with the edges, surface 1 the windward face.
    /// </summary>
    private void AddFlap(string name, StarshipFlap shape, int side, string role, float skirtY,
        Material tiles, Material leeward, float rootRadiusM, int hinges)
    {
        var blade = new MeshInstance3D { Name = name, Mesh = BuildStarshipFlapMesh(shape, side, leeward, tiles) };
        AddChild(blade);
        blade.SetMeta("flap_id", name);
        blade.AddToGroup(StarshipFlapBladeGroup);
        var rig = new FlapRig { Blade = blade, Shape = shape, Side = side, Role = role, SkirtY = skirtY };
        _flapRigs.Add(rig);
        PoseFlap(rig, 0.0);

        float length = M(shape.HingeLengthM), below = -M(shape.PivotAlongHingeM), radius = M(rootRadiusM);
        // Local +Z leaves the hull: only the outer half exists, so nothing shows inside the skirt.
        float from = Mathf.DegToRad(-8f), to = Mathf.DegToRad(188f);
        var strip = new HistGeo();
        strip.Lathe([new(0f, below - 0.2f * U), new(radius, below + 0.4f * U),
            new(radius, below + length - 1.2f * U), new(0f, below + length + 0.2f * U)], 12, from, to);
        var root = AddGeo(name + "Root", strip, tiles, FlapFrame(shape.Pose(side, 0.0), side, skirtY));
        root.SetMeta("flap_id", name);
        root.AddToGroup(StarshipFlapRootGroup);

        var knuckles = new HistGeo();
        for (int i = 0; i < hinges; i++)
        {
            float y = below + length * (i + 0.5f) / hinges, r = radius + 0.05f * U, half = 0.35f * U;
            knuckles.Lathe([new(0f, y - half), new(r, y - half), new(r, y + half), new(0f, y + half)], 12, from, to);
        }
        var hinge = new MeshInstance3D { Name = name + "Hinge", Mesh = knuckles.AppendTo(null, tiles) };
        root.AddChild(hinge);
        hinge.SetMeta("flap_id", name);
        hinge.AddToGroup(StarshipFlapHingeGroup);
    }

    private static Transform3D FlapFrame(StarshipFlapPose pose, int side, float skirtY) => new(
        new Basis(ToV3(pose.Span) * side, ToV3(pose.Hinge), ToV3(pose.TiledNormal)),
        ToV3(pose.Pivot) * U + Vector3.Up * skirtY);

    private static void PoseFlap(FlapRig rig, double deflectionRad) =>
        rig.Blade.Transform = FlapFrame(rig.Shape.Pose(rig.Side, deflectionRad), rig.Side, rig.SkirtY);

    private void UpdateFlaps()
    {
        if (_flapRigs.Count == 0 || TargetVessel == null) return;
        var flaps = TargetVessel.Parts.GetBodyFlaps();
        var deflections = TargetVessel.BodyFlapDeflectionsRad;
        foreach (var rig in _flapRigs)
        for (int i = 0; i < flaps.Count; i++)
            if (flaps[i].Side == rig.Side && flaps[i].Owner.Definition.HasVehicleRole(rig.Role))
                PoseFlap(rig, deflections[i]);
    }

    /// <summary>
    /// Swept planform with a thickness that tapers from root to tip and rounded edges. Built in
    /// render units: the tile shader and the re-entry glow measure this mesh in them.
    /// </summary>
    private static ArrayMesh BuildStarshipFlapMesh(StarshipFlap shape, int side,
        Material leewardSkin, Material tiles)
    {
        double pivot = shape.PivotAlongHingeM;
        Vector2[] outline =
        [
            new(0f, M(-pivot)),
            new(M(shape.TipBottom.X), M(shape.TipBottom.Y - pivot)),
            new(M(shape.TipTop.X), M(shape.TipTop.Y - pivot)),
            new(0f, M(shape.HingeLengthM - pivot)),
        ];
        int count = outline.Length;
        float tip = outline.Max(p => p.X);
        float HalfThickness(Vector2 p) =>
            Mathf.Lerp(M(shape.RootThicknessM), M(shape.TipThicknessM), p.X / tip) * 0.5f;
        var outward = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            Vector2 before = (outline[i] - outline[(i + count - 1) % count]).Normalized();
            Vector2 after = (outline[(i + 1) % count] - outline[i]).Normalized();
            Vector2 normal = (new Vector2(before.Y, -before.X) + new Vector2(after.Y, -after.X)).Normalized();
            outward[i] = normal / Mathf.Max(0.4f, normal.Dot(new Vector2(after.Y, -after.X)));
        }

        // Ring 0 is the flat face, ring 2 the edge line at mid thickness.
        (Vector3 Point, Vector3 Normal) Ring(int i, int ring, float face)
        {
            float a = ring * Mathf.Pi * 0.25f, half = HalfThickness(outline[i]);
            Vector2 p = outline[i] - outward[i] * (half * (1f - Mathf.Sin(a)));
            Vector2 o = outward[i].Normalized() * Mathf.Sin(a);
            return (new Vector3(p.X * side, p.Y, face * half * Mathf.Cos(a)),
                new Vector3(o.X * side, o.Y, face * Mathf.Cos(a)).Normalized());
        }
        void Edge(HistGeo geo, float face)
        {
            for (int i = 0; i < count; i++)
            for (int ring = 0; ring < 2; ring++)
            {
                int next = (i + 1) % count;
                var a = Ring(i, ring, face); var b = Ring(next, ring, face);
                var c = Ring(next, ring + 1, face); var d = Ring(i, ring + 1, face);
                geo.Quad(a.Point, b.Point, c.Point, d.Point, a.Normal, b.Normal, c.Normal, d.Normal,
                    Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down);
            }
        }
        void Face(HistGeo geo, float face)
        {
            var p = Enumerable.Range(0, count).Select(i => Ring(i, 0, face)).ToArray();
            geo.Quad(p[0].Point, p[1].Point, p[2].Point, p[3].Point,
                p[0].Normal, p[1].Normal, p[2].Normal, p[3].Normal,
                Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down);
        }
        var leeward = new HistGeo();
        Face(leeward, -1f);
        Edge(leeward, -1f);
        Edge(leeward, 1f);
        var windward = new HistGeo();
        Face(windward, 1f);
        return windward.AppendTo(leeward.AppendTo(null, leewardSkin), tiles)!;
    }

    // Tiled wedge on the nose base: flat underside with the steel pad that rests on the tower arm.
    private void AddShipCatchPin(string name, int side, float skirtY, Material tiles, Material steel)
    {
        const float hull = (float)StarshipAirframe.HullRadiusM - 0.15f, outer = 4.94f;
        Vector3 P(float x, float y, float z) => new(x, y, z * side);
        var kit = new HistMeshKit();
        Vector3 a = P(-0.75f, 39.1f, hull), b = P(0.75f, 39.1f, hull), c = P(0.275f, 39.1f, outer), d = P(-0.275f, 39.1f, outer);
        Vector3 e = P(-0.275f, 39.9f, hull), f = P(0.275f, 39.9f, hull), g = P(0.275f, 39.25f, outer), h = P(-0.275f, 39.25f, outer);
        void Face(Vector3 p, Vector3 q, Vector3 r, Vector3 s)
        {
            Vector3 n = (r - p).Cross(s - q).Normalized();
            Vector3 centre = P(0f, 39.3f, hull);
            kit[tiles].FlatQuad(p, q, r, s, n.Dot((p + q + r + s) * 0.25f - centre) < 0f ? -n : n);
        }
        Face(a, b, c, d); Face(d, c, g, h); Face(h, g, f, e); Face(a, d, h, e); Face(b, c, g, f);
        kit[steel].Box(P(0f, 39.05f, outer - 0.18f), new Vector3(0.33f, 0.1f, 0.33f));
        AddKit(name, kit, skirtY);
    }

    // The bells end inside the skirt: nothing hangs below its edge on the flown ship.
    private void BuildShipEngineBay(float skirtY, Material soot)
    {
        var bay = new HistGeo();
        const float wall = (float)StarshipAirframe.HullRadiusM - 0.06f;
        // From the skirt edge up the inner wall and across the aft dome, seen from below.
        bool detailed = AddStarshipDetail("AftBay", "ShipAftBay", new Vector3(0f, skirtY, 0f));
        Vector2[] dome = detailed
            ? [new(0f, 5.5f), new(1.6f, 5.6f), new(3.2f, 6.3f), new(wall, 7.0f)]
            : [new(0f, 4.4f), new(2.4f, 4.8f), new(3.6f, 5.4f), new(wall, 6.0f)];
        bay.Lathe([.. dome, new(wall, 0f), new(wall + 0.06f, 0f)], 48);
        AddGeo("ShipEngineBay", bay, soot, new Transform3D(Basis.FromScale(Vector3.One * U), new Vector3(0f, skirtY, 0f)));

        float vacR = M(StarshipAirframe.VacuumEngineRingM), slR = M(StarshipAirframe.SeaLevelEngineRingM);
        float vacExitR = M(StarshipAirframe.VacuumEngineExitRadiusM), slExitR = M(StarshipAirframe.SeaLevelEngineExitRadiusM);
        float vacExitY = skirtY + M(StarshipAirframe.VacuumEngineExitM), slExitY = skirtY + M(StarshipAirframe.SeaLevelEngineExitM);
        for (int i = 0; i < 3; i++)
        {
            float a = i * Mathf.Tau / 3f + Mathf.Pi / 3f;
            AddRaptor($"RapVac{i}", new Vector3(vacR * Mathf.Cos(a), vacExitY, vacR * Mathf.Sin(a)),
                exitR: vacExitR, throatR: 0.13f, bellLen: 1.15f, bellRings: 8);
        }
        for (int i = 0; i < 3; i++)
        {
            float a = i * Mathf.Tau / 3f;
            AddRaptor($"RapSL{i}", new Vector3(slR * Mathf.Cos(a), slExitY, slR * Mathf.Sin(a)),
                exitR: slExitR, throatR: 0.095f, bellLen: 0.72f, bellRings: 6);
        }

        if (_plumes == null) { _plumes = new PlumeSystem { Name = "Plumes" }; AddChild(_plumes); }
        _plumes.SetupStarship(vacR, slR, vacExitY, slExitY, vacExitR, slExitR);
        if (_engineBayLight == null)
            AttachVehicleLights(slExitY, superHeavy: false);
    }

    /// <summary>Adds geometry authored in metres around the hull axis, lifted to a render height.</summary>
    private void AddKit(string name, HistMeshKit kit, float y) => AddChild(new MeshInstance3D
    {
        Name = name,
        Mesh = kit.Build(),
        Transform = new Transform3D(Basis.FromScale(Vector3.One * U), new Vector3(0f, y, 0f)),
    });

    private MeshInstance3D AddGeo(string name, HistGeo geometry, Material material, Transform3D transform)
    {
        var node = new MeshInstance3D { Name = name, Mesh = geometry.AppendTo(null, material), Transform = transform };
        AddChild(node);
        return node;
    }
}
