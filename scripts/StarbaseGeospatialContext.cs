namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using System;
using System.Collections.Generic;
using System.Text.Json;

/// <summary>
/// Presentation-only reconstruction of the Boca Chica surroundings from public
/// geospatial data. The simulation datum and the hero OLM remain owned by
/// LaunchPadController; this layer supplies the surrounding roads, water,
/// wetlands, buildings, storage tanks and a restrained 3DEP relief mesh.
/// Every place comes from <see cref="SiteMap"/>, already east and south of the pad in use.
/// </summary>
public partial class LaunchPadController
{
    private const string StarbaseOpenMapPath = "res://data/launch_sites/starbase_openmap.json";
    private const string StarbaseReliefPath = "res://data/launch_sites/starbase_3dep_relief.json";

    // Centre of the elevation tile from its own origin, metres east and south.
    private static readonly Vector2 DepReliefCentre = new(67f, 0f);
    private const float DepReliefScale = 0.55f;
    // Far-field rim/alpha: do not drop the rim. Raise HeroDepReliefPeakAlpha only
    // if T-0 loses too much centre relief; keep DepReliefPeakAlpha at 0.08.
    private const float DepReliefRimStart = 0.62f;
    private const float DepReliefPeakAlpha = 0.08f;
    private const float HeroDepReliefPeakAlpha = DepReliefPeakAlpha;

    /// <summary>
    /// Hero 3DEP / OSM land-cover overlays read as a cookie once the chase
    /// camera leaves the pad. Civil apron already fades 150–700 m; this wider
    /// band retires the mapped campus before the 10 km pad ceiling. Far-field
    /// keeps its own exclusive LOD after that.
    /// </summary>
    public const float HeroGeospatialFadeLowM = 1_000f;
    public const float HeroGeospatialFadeHighM = 8_000f;

    private readonly List<MeshInstance3D> _heroGeospatialFadeMeshes = new();
    private bool _heroGeospatialFadeCollected;
    private float _lastHeroGeospatialHide = float.NaN;

    // The hero mount and its apron own this much ground: a mapped structure that reaches into it is left out.
    private const float MappedStructureClearanceM = 24f;

    /// <summary>The mapped surroundings of the pad in use, in its own frame.</summary>
    private static SiteMap? LoadStarbaseMap()
    {
        string json = FileAccess.GetFileAsString(StarbaseOpenMapPath);
        if (json.Length == 0)
        {
            GD.PushWarning($"[STARBASE_GEO] Could not read {StarbaseOpenMapPath}");
            return null;
        }
        try
        {
            var map = SiteMap.Parse(json);
            var site = SimulationBridge.Instance?.LaunchSiteOrNull;
            return site == null ? map : map.CentredOn(site.MountLatitude, site.MountLongitude);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[STARBASE_GEO] Invalid geospatial data: {ex.Message}");
            return null;
        }
    }

    private void BuildStarbaseGeospatialContext()
    {
        if (LoadStarbaseMap() is not { } map)
            return;

        var road = FarContextMat(new Color(0.075f, 0.080f, 0.075f), 0.92f, 0.0f, 0.008f, 0.46f);
        var wetSand = FarContextMat(new Color(0.29f, 0.27f, 0.20f), 0.96f, 0.0f, 0.004f, 0.30f);
        var wetland = FarContextMat(new Color(0.20f, 0.24f, 0.17f), 0.99f, 0.0f, 0.012f, 0.36f);
        var water = FarContextMat(new Color(0.035f, 0.16f, 0.20f), 0.98f, 0.0f, 0.025f, 0.58f);
        var building = Mat(new Color(0.62f, 0.60f, 0.55f), 0.95f, 0.0f);
        var tank = Mat(new Color(0.74f, 0.73f, 0.70f), 0.55f, 0.0f);
        var support = Mat(new Color(0.34f, 0.33f, 0.31f), 0.92f, 0.0f);
        var tower = Mat(new Color(0.42f, 0.44f, 0.46f), 0.58f, 0.82f);

        bool equipped = BuildStarbaseSiteModel(map);
        int roads = 0, polygons = 0, buildings = 0, tanks = 0;
        foreach (var feature in map.Features)
        {
            switch (feature.Kind)
            {
                case "road":
                    roads += BuildGeospatialRoad(feature, road);
                    break;
                case "coastline":
                    roads += BuildGeospatialCoastline(feature, wetSand);
                    break;
                case "water":
                    polygons += BuildGeospatialPolygon(feature, "GeoWater_", water,
                        GradeY + 0.075f * U, 0.08f);
                    break;
                case "wetland":
                    polygons += BuildGeospatialPolygon(feature, "GeoWetland_", wetland,
                        GradeY + 0.105f * U, 0.05f);
                    break;
                case "building":
                    if (equipped && BuildingsInSiteModel.Contains(feature.Name)
                        || BuildGeospatialBuilding(feature, map, building, tower))
                        buildings++;
                    break;
                case "tank":
                    if (!equipped) BuildGeospatialTank(feature, tank, support);
                    tanks++;
                    break;
            }
        }

        BuildStarbase3DepRelief();
        GD.Print($"[STARBASE_GEO] roads={roads} polygons={polygons} buildings={buildings} tanks={tanks} " +
            $"source=OSM+3DEP site={LaunchSiteId} origin={map.Latitude:F6},{map.Longitude:F6}");
    }

    private static Vector2 Plan(SiteMapPoint p) => new((float)p.EastM, (float)p.SouthM);

    private static List<Vector2> Plan(SiteMapFeature feature)
    {
        var points = new List<Vector2>(feature.Points.Count);
        foreach (var point in feature.Points) points.Add(Plan(point));
        return points;
    }

    private int BuildGeospatialRoad(SiteMapFeature feature, StandardMaterial3D material)
    {
        var points = Plan(feature);
        float widthM = Mathf.Clamp((float)feature.WidthM, 4f, 18f);
        int built = 0;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            Vector2 a = points[i], b = points[i + 1];
            float lengthM = a.DistanceTo(b);
            if (lengthM < 1f || lengthM > 500f || !NearRenderContext(a, b, 900f))
                continue;

            Vector2 mid = (a + b) * 0.5f;
            float yaw = -Mathf.RadToDeg(Mathf.Atan2(b.Y - a.Y, b.X - a.X));
            SpawnRot($"GeoRoad_{feature.Id}_{i}",
                new BoxMesh { Size = new Vector3(lengthM * U, 0.11f * U, widthM * U) },
                material,
                new Vector3(mid.X * U, GradeY + 0.16f * U, mid.Y * U),
                new Vector3(0f, yaw, 0f));
            built++;
        }
        return built;
    }

    private int BuildGeospatialCoastline(SiteMapFeature feature,
        StandardMaterial3D shoreMaterial)
    {
        var points = Plan(feature);
        int built = 0;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            Vector2 a = points[i], b = points[i + 1];
            float lengthM = a.DistanceTo(b);
            if (lengthM < 1f || lengthM > 600f || !NearRenderContext(a, b, 1100f))
                continue;

            Vector2 dir = (b - a).Normalized();
            Vector2 mid = (a + b) * 0.5f;
            float yaw = -Mathf.RadToDeg(Mathf.Atan2(dir.Y, dir.X));
            SpawnRot($"GeoShore_{feature.Id}_{i}",
                // The mapped coastline is a reference line, not an elevated seawall.
                // EarthGround already owns the broad ocean/coast radiance and the OSM
                // water polygons provide the measured local water footprints.
                new BoxMesh { Size = new Vector3(lengthM * U, 0.025f * U, 2.2f * U) },
                shoreMaterial,
                new Vector3(mid.X * U, GradeY + 0.12f * U, mid.Y * U),
                new Vector3(0f, yaw, 0f));
            built++;
        }
        return built;
    }

    private int BuildGeospatialPolygon(SiteMapFeature feature, string prefix,
        StandardMaterial3D material, float topY, float depthM)
    {
        var points = Plan(feature);
        if (points.Count < 3)
            return 0;

        var mesh = BuildExtrudedPolygon(points, topY, depthM * U);
        if (mesh == null)
            return 0;

        var node = Spawn(prefix + feature.Id, mesh, material, Vector3.Zero);
        node.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        return 1;
    }

    private bool BuildGeospatialBuilding(SiteMapFeature feature, SiteMap map, StandardMaterial3D material,
        StandardMaterial3D towerMaterial)
    {
        // The pad's own tower stands for this one, and its mount for whatever lies under it.
        if (feature.DrawnBySite == LaunchSiteId
            || feature.DistanceFrom(default) < MappedStructureClearanceM)
            return false;

        if (feature.HeightM >= 100.0)
        {
            if (!BuildNeighbourTower(feature, map)) BuildGeospatialTower(feature, towerMaterial);
            return true;
        }

        float height = (float)feature.HeightM * U;
        if (BuildExtrudedPolygon(Plan(feature), GradeY + height, height) is not { } mesh)
            return false;
        Spawn($"GeoBuilding_{feature.Id}", mesh, material, Vector3.Zero);
        return true;
    }

    private void BuildGeospatialTower(SiteMapFeature feature, StandardMaterial3D material)
    {
        float height = (float)feature.HeightM * U;
        const float column = 0.65f * U;
        var corners = Plan(feature);
        for (int i = 0; i < corners.Count; i++)
            Spawn($"GeoTower_{feature.Id}_Column{i}",
                new BoxMesh { Size = new Vector3(column, height, column) }, material,
                new Vector3(corners[i].X * U, GradeY + height * 0.5f, corners[i].Y * U));

        int levels = Mathf.Clamp(Mathf.RoundToInt((float)feature.HeightM / 12f), 8, 16);
        for (int level = 0; level <= levels; level++)
        for (int i = 0; i < corners.Count; i++)
        {
            Vector2 a = corners[i], b = corners[(i + 1) % corners.Count];
            SpawnRot($"GeoTower_{feature.Id}_Rail{level}_{i}",
                new BoxMesh { Size = new Vector3(a.DistanceTo(b) * U, 0.26f * U, 0.26f * U) }, material,
                new Vector3((a.X + b.X) * 0.5f * U, GradeY + height * level / levels, (a.Y + b.Y) * 0.5f * U),
                new Vector3(0f, -Mathf.RadToDeg((b - a).Angle()), 0f));
        }
    }

    /// <summary>A capsule laid along the compass heading of the tank's long axis.</summary>
    private static Vector3 MappedTankRotation(SiteMapFeature feature) =>
        new(90f, -(float)feature.LongAxisHeadingDeg, 0f);

    private void BuildGeospatialTank(SiteMapFeature feature,
        StandardMaterial3D bodyMaterial, StandardMaterial3D supportMaterial)
    {
        float radius = (float)feature.DiameterM * 0.5f;
        float top = (float)feature.HeightM;
        Vector2 centre = Plan(feature.Centre);
        SpawnRot($"GeoTank_{feature.Id}",
            new CapsuleMesh { Radius = radius * U, Height = (float)feature.LengthM * U, RadialSegments = 20, Rings = 4 },
            bodyMaterial,
            new Vector3(centre.X * U, GradeY + (top - radius) * U, centre.Y * U), MappedTankRotation(feature));

        // Saddles carry the shell at the height the map gives for its top.
        float heading = Mathf.DegToRad((float)feature.LongAxisHeadingDeg);
        var along = new Vector2(Mathf.Sin(heading), -Mathf.Cos(heading));
        float saddleHeight = top - radius;
        foreach (float station in new[] { -0.30f, 0f, 0.30f })
        {
            Vector2 place = centre + along * station * (float)feature.LengthM;
            SpawnRot($"GeoSaddle_{feature.Id}",
                new BoxMesh { Size = new Vector3(radius * 1.5f * U, saddleHeight * U, 1.2f * U) },
                supportMaterial, new Vector3(place.X * U, GradeY + saddleHeight * 0.5f * U, place.Y * U),
                new Vector3(0f, -(float)feature.LongAxisHeadingDeg, 0f));
        }
    }

    private void BuildStarbase3DepRelief()
    {
        var mesh = BuildFaded3DepReliefMesh(HeroDepReliefPeakAlpha);
        if (mesh == null)
            return;
        var node = Spawn("Starbase3DepRelief", mesh, CreateDepReliefMaterial(), Vector3.Zero);
        node.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
    }

    /// <summary>
    /// Shared USGS 3DEP tile for hero and far-field. Vertex colours carry the
    /// radial rim and the restrained sand/olive alpha so the source raster
    /// never reads as an opaque wetland square.
    /// </summary>
    private ArrayMesh? BuildFaded3DepReliefMesh(float peakAlpha)
    {
        if (!FileAccess.FileExists(StarbaseReliefPath))
            return null;

        var file = FileAccess.Open(StarbaseReliefPath, FileAccess.ModeFlags.Read);
        if (file == null)
            return null;

        string json = file.GetAsText();
        file.Close();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var grid = root.GetProperty("grid");
            int columns = grid.GetProperty("columns").GetInt32();
            int rows = grid.GetProperty("rows").GetInt32();
            if (columns < 2 || rows < 2)
                return null;

            float stepX = grid.GetProperty("stepM")[0].GetSingle();
            float stepZ = grid.GetProperty("stepM")[1].GetSingle();
            var values = root.GetProperty("valuesM");
            float baseY = GradeY + 0.10f * U;
            Vector2 centre = DepReliefCentre;
            if (SimulationBridge.Instance?.LaunchSiteOrNull is { } site)
            {
                var origin = root.GetProperty("origin");
                centre += Plan(SiteMap.OriginSeenFrom(site.MountLatitude, site.MountLongitude,
                    origin.GetProperty("latitude").GetDouble(), origin.GetProperty("longitude").GetDouble()));
            }
            float halfColumns = (columns - 1) * 0.5f;
            float halfRows = (rows - 1) * 0.5f;

            Vector3 Vertex(int row, int column)
            {
                float x = centre.X + (column - halfColumns) * stepX;
                float z = centre.Y + (row - halfRows) * stepZ; // north to south, like the pad frame
                float y = baseY + values[row][column].GetSingle() * DepReliefScale * U;
                return new Vector3(x * U, y, z * U);
            }

            Color VertexColor(int row, int column)
            {
                float edgeX = Mathf.Abs(column - halfColumns) / Mathf.Max(halfColumns, 1f);
                float edgeZ = Mathf.Abs(row - halfRows) / Mathf.Max(halfRows, 1f);
                // The source grid is rectangular, but its presentation footprint must be
                // circular. A max-component distance preserves a square silhouette in
                // pulled-back chase views; radial distance gives the relief a continuous edge
                // before it hands back to EarthGround.
                float radialEdge = Mathf.Sqrt(edgeX * edgeX + edgeZ * edgeZ);
                float edge = 1f - FarSmoothstep(DepReliefRimStart, 1.0f, radialEdge);
                float elevation = values[row][column].GetSingle();
                float tone = Mathf.Clamp((elevation + 0.85f) / 1.70f, 0f, 1f);
                return new Color(
                    Mathf.Lerp(0.48f, 0.66f, tone),
                    Mathf.Lerp(0.38f, 0.52f, tone),
                    Mathf.Lerp(0.25f, 0.38f, tone),
                    // The regional DEM is a restrained grade cue over EarthGround,
                    // not an opaque replacement surface.
                    edge * peakAlpha);
            }

            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            for (int row = 0; row < rows - 1; row++)
            for (int column = 0; column < columns - 1; column++)
            {
                Vector3 a = Vertex(row, column);
                Vector3 b = Vertex(row, column + 1);
                Vector3 c = Vertex(row + 1, column + 1);
                Vector3 d = Vertex(row + 1, column);
                AddFadedReliefTriangle(st, a, b, c,
                    VertexColor(row, column), VertexColor(row, column + 1),
                    VertexColor(row + 1, column + 1));
                AddFadedReliefTriangle(st, a, c, d,
                    VertexColor(row, column), VertexColor(row + 1, column + 1),
                    VertexColor(row + 1, column));
            }

            st.GenerateNormals();
            return st.Commit();
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[STARBASE_GEO] Invalid 3DEP relief: {ex.Message}");
            return null;
        }
    }

    private readonly LaunchSurfaceFade _heroSurfaceFade = new();

    private void UpdateHeroGeospatialFade()
    {
        if (!IsStarbaseSite)
            return;
        if (!_heroGeospatialFadeCollected)
        {
            CollectHeroGeospatialFadeMeshes();
            _heroGeospatialFadeCollected = true;
        }
        if (_heroGeospatialFadeMeshes.Count == 0)
            return;

        var bridge = SimulationBridge.Instance;
        var vessel = bridge?.ActiveVessel;
        var earth = bridge?.Universe?.GetBody("earth");
        bool activeEarth = vessel != null && earth != null && vessel.ReferenceBodyId == earth.Id;
        double vesselAlt = activeEarth ? vessel!.GetAltitude(earth!) : double.PositiveInfinity;
        double altitude = activeEarth
            ? System.Math.Max(vesselAlt, FloatingOrigin.CameraAltOverEarth)
            : FloatingOrigin.CameraAltOverEarth;
        float hide = FarSmoothstep(HeroGeospatialFadeLowM, HeroGeospatialFadeHighM, (float)altitude);
        if (_lastHeroGeospatialHide == hide)
            return;

        _lastHeroGeospatialHide = hide;
        for (int i = _heroGeospatialFadeMeshes.Count - 1; i >= 0; i--)
        {
            var mesh = _heroGeospatialFadeMeshes[i];
            if (mesh == null || !IsInstanceValid(mesh))
            {
                _heroGeospatialFadeMeshes.RemoveAt(i);
                continue;
            }
            _heroSurfaceFade.Apply(mesh, 1f - hide);
        }
    }

    private void CollectHeroGeospatialFadeMeshes()
    {
        _heroGeospatialFadeMeshes.Clear();
        foreach (Node child in GetChildren())
        {
            if (child is not MeshInstance3D mesh)
                continue;
            string name = mesh.Name.ToString();
            if (name == "Starbase3DepRelief"
                || name.StartsWith("GeoRoad_", StringComparison.Ordinal)
                || name.StartsWith("GeoShore_", StringComparison.Ordinal)
                || name.StartsWith("GeoWetland_", StringComparison.Ordinal)
                || name.StartsWith("GeoWater_", StringComparison.Ordinal)
                || name.StartsWith("GeoYard_", StringComparison.Ordinal))
                _heroGeospatialFadeMeshes.Add(mesh);
        }
    }

    private static void AddReliefTriangle(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c)
    {
        // Godot front faces are clockwise. A positive conventional cross product
        // points up but makes this surface back-facing when viewed from above.
        if ((b - a).Cross(c - a).Y > 0f)
            (b, c) = (c, b);
        st.AddVertex(a);
        st.AddVertex(b);
        st.AddVertex(c);
    }

    private static ArrayMesh? BuildExtrudedPolygon(IReadOnlyList<Vector2> source,
        float topY, float depth)
    {
        var points = new List<Vector2>(source.Count);
        foreach (var point in source)
        {
            if (points.Count == 0 || points[^1].DistanceTo(point) > 0.05f)
                points.Add(point);
        }
        if (points.Count > 2 && points[0].DistanceTo(points[^1]) < 0.05f)
            points.RemoveAt(points.Count - 1);
        if (points.Count < 3)
            return null;

        // One winding for every outline, so that the walls below always face outwards.
        float area = 0f;
        for (int i = 0; i < points.Count; i++)
            area += points[i].Cross(points[(i + 1) % points.Count]);
        if (area < 0f)
            points.Reverse();

        var polygon = points.ToArray();
        var indices = Geometry2D.TriangulatePolygon(polygon);
        if (indices.Length < 3)
            return null;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetSmoothGroup(uint.MaxValue); // flat faces and sharp corners
        Vector3 Top(Vector2 p) => new(p.X * U, topY, p.Y * U);
        Vector3 Bottom(Vector2 p) => new(p.X * U, topY - depth, p.Y * U);

        for (int i = 0; i + 2 < indices.Length; i += 3)
            AddReliefTriangle(st, Top(points[indices[i]]), Top(points[indices[i + 1]]), Top(points[indices[i + 2]]));

        for (int i = 0; i < points.Count; i++)
        {
            int next = (i + 1) % points.Count;
            Vector3 a = Top(points[i]), b = Top(points[next]);
            Vector3 c = Bottom(points[next]), d = Bottom(points[i]);
            st.AddVertex(a); st.AddVertex(c); st.AddVertex(b);
            st.AddVertex(a); st.AddVertex(d); st.AddVertex(c);
        }

        st.GenerateNormals();
        return st.Commit();
    }

    private static bool NearRenderContext(Vector2 a, Vector2 b, float limitM)
    {
        return Mathf.Max(a.Abs().X, a.Abs().Y) <= limitM
            || Mathf.Max(b.Abs().X, b.Abs().Y) <= limitM;
    }
}
