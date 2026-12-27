namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Visual;

/// <summary>
/// Super Heavy: engine section, hull, chines, grid fins, catch pins and hot-staging section,
/// drawn from the stations of <see cref="SuperHeavyAirframe"/>. Stations are metres above the
/// exit plane of the outer engines, which is the vessel datum.
/// </summary>
public partial class VesselRenderer
{
    private const float BoosterSkirtEdgeM = 2.75f, ConduitBandTopM = 4.95f;

    private SuperHeavyAirframe Booster =>
        _isV3Variant ? StarshipAirframe.SuperHeavyV3 : StarshipAirframe.SuperHeavyFlight7;

    private void BuildSuperHeavy(Vessel vessel, bool carriesShip)
    {
        var body = Booster;
        float barrelTop = (float)body.BarrelTopM;
        // Rolled 304L, one 1.83 m ring per weld line, with exhaust soot over the lower rings.
        var hullSteel = SteelMat(new Color(0.56f, 0.55f, 0.53f), 0.86f, 0.44f, weldSpacing: 1.83f * U,
            sootBot: M(ConduitBandTopM), sootTop: M(ConduitBandTopM) + 3.5f);
        // The skirt is painted black below the conduit band.
        var skirtPaint = Mat(new Color(0.045f, 0.045f, 0.048f), 0.20f, 0.72f);
        var fitting = Mat(new Color(0.30f, 0.30f, 0.32f), 0.55f, 0.45f);

        var hull = new HistGeo();
        hull.Lathe([new(BodyR, M(ConduitBandTopM)), new(BodyR, M(barrelTop))], 64);
        _hullMesh = AddGeo("SHBody", hull, hullSteel, Transform3D.Identity);
        AddFrostBands("SH", "booster", M(5.6), M(barrelTop), leewardOnly: false);

        BuildBoosterEngineSection(skirtPaint, fitting);

        var kit = new HistMeshKit();
        AddChines(kit[fitting], body);
        foreach (double azimuth in body.FinAzimuthsDeg)
        {
            Vector3 radial = ToV3(StarshipAirframe.Radial(azimuth)), station = Vector3.Up * (float)body.FinStationM;
            float bearing = 0.6f * (float)(body.FinWidthM / StarshipAirframe.SuperHeavyV3.FinWidthM);
            const float hullM = (float)StarshipAirframe.HullRadiusM;
            kit[fitting].Frustum(radial * (hullM - 0.2f) + station, radial * (hullM + 0.35f) + station,
                bearing, bearing, 24, capB: true);
        }
        float racewayHeight = (float)(body.RacewayTopM - body.RacewayBottomM);
        kit[fitting].SurfaceBox(AzimuthAngle(178.0), (float)StarshipAirframe.HullRadiusM - 0.05f,
            (float)body.RacewayBottomM + racewayHeight * 0.5f, 0.75f, racewayHeight, 0.25f);
        AddKit("SHFairings", kit, 0f);

        AddGridFins(body, fitting);
        AddBoosterCatchPins(vessel, fitting);
        if (_isV3Variant) AddHotStageTruss(body, scorched: !carriesShip);
        else AddHotStageRing(body, scorched: !carriesShip);

        foreach (var part in vessel.Parts.Parts)
            _partNodes[part.InstanceId] = _hullMesh;
    }

    // Skirt edge, conduit band, thrust plate and the 33 engines on their measured circles.
    private void BuildBoosterEngineSection(Material paint, Material fitting)
    {
        const float r = (float)StarshipAirframe.HullRadiusM;
        var kit = new HistMeshKit();
        var skirt = kit[paint];
        // Across the thrust plate, down the inner wall, round the edge and up the outer wall.
        skirt.Lathe([new(0f, 3.6f), new(r - 0.06f, 3.6f), new(r - 0.06f, BoosterSkirtEdgeM),
            new(r, BoosterSkirtEdgeM), new(r, ConduitBandTopM)], 64);
        if (_isV3Variant)
        {
            foreach (float z in new[] { 3.53f, 3.88f, 4.43f, 4.68f, 4.91f })
                kit[fitting].Torus(new Vector3(0f, z, 0f), r + 0.075f, 0.075f, 64, 6);
            for (int i = 0; i < 20; i++)
                skirt.SurfaceBox(AzimuthAngle(9.0 + 18.0 * i), r - 0.05f, 3.025f, 0.56f, 0.55f, 0.25f);
        }
        AddKit("SHSkirt", kit, 0f);

        const float outerR = 4.4f * U, midR = 2.5f * U, innerR = 1.1f * U, innerExitY = -0.5f * U;
        void Engine(string name, double azimuthDeg, float ring, float exitY)
        {
            float a = AzimuthAngle(azimuthDeg);
            AddRaptor(name, new Vector3(ring * Mathf.Cos(a), exitY, ring * Mathf.Sin(a)),
                exitR: 0.65f * U, throatR: 0.30f * U, bellLen: 2.3f * U, bellRings: 4);
        }
        for (int i = 0; i < 3; i++) Engine($"SHRapC{i}", new[] { 0.0, 108.0, 252.0 }[i], innerR, innerExitY);
        for (int i = 0; i < 10; i++) Engine($"SHRapM{i}", 18.0 + 36.0 * i, midR, -0.2f * U);
        for (int i = 0; i < 20; i++) Engine($"SHRapO{i}", 9.0 + 18.0 * i, outerR, 0f);

        if (_plumes == null) { _plumes = new PlumeSystem { Name = "Plumes" }; AddChild(_plumes); }
        _plumes.SetupSH(innerR, midR, outerR, innerExitY);
        AttachVehicleLights(innerExitY, superHeavy: true);
    }

    // Fairings over the pressure bottles: a base against the hull, a narrower outer face and
    // both ends sloped toward it.
    private static void AddChines(HistGeo geo, SuperHeavyAirframe body)
    {
        const float hull = (float)StarshipAirframe.HullRadiusM - 0.1f, inHalf = 1.0f, outHalf = 0.55f;
        float outer = (float)body.ChineOuterRadiusM, slope = outer - hull;
        foreach (var (azimuth, topM) in body.Chines)
        {
            Vector3 radial = ToV3(StarshipAirframe.Radial(azimuth)), tangent = Vector3.Up.Cross(radial);
            Vector3 P(float side, bool outside, bool upper) =>
                radial * (outside ? outer : hull) + tangent * (side * (outside ? outHalf : inHalf))
                + Vector3.Up * (upper ? (float)topM - (outside ? slope : 0f) : ConduitBandTopM + (outside ? slope : 0f));
            Vector3 centre = radial * hull + Vector3.Up * ((float)topM + ConduitBandTopM) * 0.5f;
            void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                Vector3 n = (c - a).Cross(d - b).Normalized();
                geo.FlatQuad(a, b, c, d, n.Dot((a + b + c + d) * 0.25f - centre) < 0f ? -n : n);
            }
            Face(P(-1f, true, false), P(1f, true, false), P(1f, true, true), P(-1f, true, true));
            foreach (float side in new[] { -1f, 1f })
                Face(P(side, false, false), P(side, true, false), P(side, true, true), P(side, false, true));
            foreach (bool upper in new[] { false, true })
                Face(P(-1f, false, upper), P(1f, false, upper), P(1f, true, upper), P(-1f, true, upper));
        }
    }

    // ── Grid fins ─────────────────────────────────────────────────────────

    /// <summary>
    /// Lattices that lie across the hull axis, so the flow and the view along the booster pass
    /// through their cells. One mesh serves every fin: X leaves the hull, Y is the hull axis.
    /// </summary>
    private void AddGridFins(SuperHeavyAirframe body, Material material)
    {
        var mesh = BuildGridFinMesh((float)body.FinReachM, (float)body.FinWidthM, (float)body.FinDepthM, material);
        for (int i = 0; i < body.FinAzimuthsDeg.Length; i++)
        {
            Vector3 radial = ToV3(StarshipAirframe.Radial(body.FinAzimuthsDeg[i]));
            AddChild(new MeshInstance3D
            {
                Name = $"GridFin{i}",
                Mesh = mesh,
                Transform = new Transform3D(new Basis(radial, Vector3.Up, radial.Cross(Vector3.Up)) * Basis.FromScale(Vector3.One * U),
                    radial * BodyR + Vector3.Up * M(body.FinStationM)),
            });
        }
    }

    private static ArrayMesh BuildGridFinMesh(float reach, float width, float depth, Material material)
    {
        var geo = new HistGeo();
        // V3 proportions: 0.3 m from the hull to the root edge, 1.4 m root, corners cut at 45°.
        float k = width / 3.5f, rootX = 0.3f * k, rootHalf = 0.7f * k, half = width * 0.5f, cut = 0.6f * k;
        float squareX = rootX + half - rootHalf;
        Vector2[] outline =
        [
            new(rootX, -rootHalf), new(squareX, -half), new(reach - cut, -half), new(reach, cut - half),
            new(reach, half - cut), new(reach - cut, half), new(squareX, half), new(rootX, rootHalf),
        ];
        void Plate(Vector2 a, Vector2 b, float thickness, float height)
        {
            Vector2 d = (b - a).Normalized();
            Vector2 mid = (a + b) * 0.5f;
            geo.Box(new Vector3(mid.X, 0f, mid.Y),
                new Basis(new Vector3(d.X, 0f, d.Y), Vector3.Up, new Vector3(-d.Y, 0f, d.X)),
                new Vector3(a.DistanceTo(b), height, thickness));
        }
        for (int i = 0; i < outline.Length; i++)
            Plate(outline[i], outline[(i + 1) % outline.Length], 0.09f * k, depth);
        // Cross plate parallel to the hull, and the two plates from the root to its middle.
        float crossX = (rootX + reach) * 0.5f;
        Plate(new(crossX, -half), new(crossX, half), 0.08f * k, depth);
        Plate(outline[0], new(crossX, 0f), 0.08f * k, depth);
        Plate(outline[^1], new(crossX, 0f), 0.08f * k, depth);
        // Diamond cells: thin plates 0.3 m apart along both diagonals.
        foreach (float diagonal in new[] { -1f, 1f })
        {
            Vector2 along = new Vector2(1f, diagonal).Normalized(), across = new(-along.Y, along.X);
            float low = outline.Min(p => p.Dot(across)), high = outline.Max(p => p.Dot(across));
            for (float c = low + 0.15f * k; c < high; c += 0.3f * k)
            {
                float from = float.NegativeInfinity, to = float.PositiveInfinity;
                for (int i = 0; i < outline.Length; i++)
                {
                    Vector2 edge = outline[(i + 1) % outline.Length] - outline[i];
                    var inward = new Vector2(-edge.Y, edge.X);
                    float speed = along.Dot(inward), distance = (across * c - outline[i]).Dot(inward);
                    if (Mathf.Abs(speed) < 1e-6f) continue;
                    if (speed > 0f) from = Mathf.Max(from, -distance / speed);
                    else to = Mathf.Min(to, -distance / speed);
                }
                if (to - from > 0.05f) Plate(across * c + along * from, across * c + along * to, 0.05f * k, depth * 0.92f);
            }
        }
        return geo.AppendTo(null, material)!;
    }

    // The lifting pins on the tower-arm sides. Their underside is the simulated contact height,
    // so a caught booster rests on the arms in the picture as well.
    private void AddBoosterCatchPins(Vessel vessel, Material steel)
    {
        var part = vessel.Parts.Parts.FirstOrDefault(p => p.Definition.HasVehicleRole("booster"));
        if (part == null || part.Definition.CatchPinLateralOffsetM <= 0.0
            || !vessel.Parts.TryGetPartLocalPosition(part, out var centre)) return;
        float underside = (float)(centre.Y + part.Definition.CatchPinOffsetYM - part.Definition.CatchPinRadiusM);
        const float hull = (float)StarshipAirframe.HullRadiusM;
        var kit = new HistMeshKit();
        foreach (float side in new[] { -1f, 1f })
        {
            kit[steel].Box(new Vector3(0f, underside + 0.14f, side * (hull + 0.3f)), new Vector3(0.40f, 0.28f, 0.50f));
            kit[steel].Box(new Vector3(0f, underside + 0.64f, side * (hull + 0.12f)), new Vector3(0.30f, 0.72f, 0.34f));
        }
        AddKit("SHCatchPins", kit, 0f);
    }

    // ── Hot-staging section ───────────────────────────────────────────────

    /// <summary>V3: forty struts carry the ship over the exposed methane dome.</summary>
    private void AddHotStageTruss(SuperHeavyAirframe body, bool scorched)
    {
        const float r = (float)StarshipAirframe.HullRadiusM;
        float top = (float)body.TopM;
        var steel = Mat(new Color(0.30f, 0.30f, 0.31f) * (scorched ? 0.7f : 1f), 0.60f, 0.48f);
        var kit = new HistMeshKit();
        AddForwardDome(kit, body, scorched);
        var geo = kit[steel];
        geo.Lathe([new(r - 0.3f, top - 0.2f), new(r, top - 0.2f), new(r, top), new(r - 0.3f, top),
            new(r - 0.3f, top - 0.2f)], 64);
        for (int i = 0; i < 20; i++)
        {
            // Two struts leave each ring attachment and end on the brackets either side of it.
            float bracket = AzimuthAngle(18.0 * i);
            geo.SurfaceBox(bracket, r - 0.05f, top - 3.65f, 0.25f, 0.6f, 0.17f);
            foreach (float lean in new[] { -1f, 1f })
            {
                float foot = AzimuthAngle(18.0 * i + lean * 0.8), head = AzimuthAngle(18.0 * i + lean * 6.5);
                geo.Tube(new Vector3((r + 0.03f) * Mathf.Cos(foot), top - 3.45f, (r + 0.03f) * Mathf.Sin(foot)),
                    new Vector3((r - 0.15f) * Mathf.Cos(head), top - 0.1f, (r - 0.15f) * Mathf.Sin(head)), 0.11f, 10);
            }
        }
        AddKit("HotStageTruss", kit, 0f);
    }

    /// <summary>Block 2: a separate steel ring with vent slots.</summary>
    private void AddHotStageRing(SuperHeavyAirframe body, bool scorched)
    {
        const float r = (float)StarshipAirframe.HullRadiusM;
        float top = (float)body.TopM, bottom = (float)body.BarrelTopM, height = top - bottom;
        var steel = Mat(new Color(0.42f, 0.41f, 0.42f) * (scorched ? 0.7f : 1f), 0.60f, 0.48f);
        var slot = Mat(new Color(0.03f, 0.03f, 0.035f), 0.10f, 0.85f);
        var kit = new HistMeshKit();
        AddForwardDome(kit, body, scorched);
        kit[steel].Lathe([new(r, bottom), new(r, top), new(r - 0.15f, top), new(r - 0.15f, bottom)], 64);
        for (int i = 0; i < 24; i++)
            kit[slot].SurfaceBox(i * Mathf.Tau / 24f, r - 0.05f, bottom + height * 0.5f, 0.45f, height * 0.66f, 0.07f);
        AddKit("Interstage", kit, 0f);
    }

    private void AddForwardDome(HistMeshKit kit, SuperHeavyAirframe body, bool scorched)
    {
        // The dome cover reaches 1.1 m below the interface and starts at a rim over the tank wall.
        const float r = (float)StarshipAirframe.HullRadiusM;
        float bottom = (float)body.BarrelTopM, rise = (float)body.TopM - 1.1f - bottom;
        var profile = new List<Vector2> { new(r + 0.05f, bottom - 0.05f), new(r + 0.05f, bottom) };
        for (int i = 0; i <= 12; i++)
        {
            float a = i * Mathf.Pi / 24f;
            profile.Add(new Vector2(r * Mathf.Cos(a), bottom + rise * Mathf.Sin(a)));
        }
        kit[Mat(new Color(0.46f, 0.45f, 0.44f) * (scorched ? 0.5f : 1f), 0.60f, 0.46f)].Lathe(profile, 48);
    }
}
