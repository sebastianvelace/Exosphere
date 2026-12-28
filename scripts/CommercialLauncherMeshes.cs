namespace Exosphere.Game;

using Godot;
using System.Linq;
using Exosphere.Simulation;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Propulsion;

// Procedural exterior of Falcon 9 Block 5 and New Glenn. Like HistoricalVehicleMeshes, geometry
// is authored in METRES (y up), merged into one mesh per material and scaled to render units by
// its MeshInstance3D. Presentation only: sizes come from the part and engine data.
public partial class VesselRenderer
{
    // Dimensions in metres scaled from launch photographs: Falcon 9 from Bangabandhu-1
    // (Commons 42025498972, 13.1 m fairing), New Glenn from BlueBird 7 (Commons 9628277, 98 m
    // vehicle). They are estimates of about 5 %; the grid fin is the one at the Smithsonian
    // (A20220607000, 1.575 x 1.232 m).
    private const float F9LegBottomM = 1.0f, F9LegLengthM = 11.3f;
    private const float F9FairingBoattailM = 1.5f;
    private const float F9FinLengthM = 1.575f, F9FinWidthM = 1.232f;
    private const float NGStrakeBottomM = 6.9f, NGStrakeLengthM = 18.0f, NGStrakeSpanM = 1.3f;
    /// <summary>Same facets on every hull, so stacked parts meet without cracks.</summary>
    private const int Around = 72;
    private const float NGDarkAftTopM = 10.7f, NGAftProudM = 0.1f;

    private static StandardMaterial3D FalconWhite => HPaint("falcon_white", new Color(0.88f, 0.88f, 0.86f), 0.5f);
    private static StandardMaterial3D GlennWhite => HPaint("glenn_white", new Color(0.85f, 0.87f, 0.90f), 0.45f);
    private static StandardMaterial3D FairingWhite => HPaint("fairing_white", new Color(0.92f, 0.92f, 0.91f), 0.4f);
    private static StandardMaterial3D LauncherBlack => HPaint("launcher_black", new Color(0.045f, 0.045f, 0.05f), 0.62f);
    private static StandardMaterial3D LauncherSeam => HPaint("launcher_seam", new Color(0.62f, 0.62f, 0.61f), 0.6f);

    /// <summary>
    /// Falcon 9 and New Glenn, whole or in pieces: one mesh per part at its place in the stack,
    /// so a stage, an interstage or a fairing looks the same after it separates.
    /// </summary>
    private void BuildCommercialLauncher(Vessel vessel)
    {
        _usesGenericPlumes = true;
        var positions = vessel.Parts.ComputePartLocalPositions();
        foreach (var (part, centre) in positions)
        {
            var definition = part.Definition;
            // In flight the fairing leaves as two halves with ids of their own.
            bool half = definition.Id.EndsWith(PartDefinition.FairingHalfSuffix, StringComparison.Ordinal);
            string id = half ? definition.Id[..^PartDefinition.FairingHalfSuffix.Length] : definition.Id;
            Action<HistMeshKit>? shell = id switch
            {
                "falcon9_first_stage_tank" => kit => FalconFirstStage(kit, definition),
                "falcon9_interstage" => kit => FalconInterstage(kit, definition),
                "falcon9_second_stage_tank" => kit => UpperStageTank(kit, definition, FalconWhite),
                "falcon9_fairing_standard" or "falcon9_fairing_extended" => kit => FalconFairing(kit, definition, half),
                "newglenn_first_stage_tank" => kit => GlennFirstStage(kit, definition),
                "newglenn_interstage" => kit => GlennInterstage(kit, definition),
                "newglenn_second_stage_tank" => kit => UpperStageTank(kit, definition, GlennWhite),
                "newglenn_fairing_7m" => kit => GlennFairing(kit, definition, half),
                _ when part.HasEngineRuntime => null, // skirt and bells: AddCommercialEngines
                _ => kit => PlainPart(kit, definition),
            };
            if (shell == null) continue;
            var node = AddMetreMesh(definition.Id, CachedMetreMesh("commercial_" + definition.Id, shell),
                ToV3(centre) / MetresPerUnit);
            if (definition.Id is "falcon9_first_stage_tank" or "newglenn_first_stage_tank") _hullMesh = node;
        }
        foreach (var part in vessel.Parts.Parts)
            _partNodes[part.InstanceId] = (Node3D?)_hullMesh ?? this;

        AddCommercialEngines(vessel, positions);
    }

    private static (float Radius, float Half) SizeOf(PartDefinition definition) =>
        ((float)definition.DiameterM * 0.5f, (float)definition.LengthM * 0.5f);

    private static void PlainPart(HistMeshKit kit, PartDefinition definition)
    {
        var (radius, half) = SizeOf(definition);
        kit[HMetal("payload", new Color(0.55f, 0.55f, 0.57f), 0.5f, 0.45f)].Lathe(
            Prof(0f, -half, radius, -half, radius, half, 0f, half), 40, smoothDeg: 10f);
    }

    private static void FalconFirstStage(HistMeshKit kit, PartDefinition definition)
    {
        var (radius, half) = SizeOf(definition);
        HCylinder(kit[FalconWhite], radius, -half, half, Around);
        HDisk(kit[HDarkInterior], radius, half, facingUp: true, Around);
        for (int i = 1; i < 9; i++)
            HBand(kit[LauncherSeam], radius, -half + i * half * 2f / 9f, 0.04f, 0.006f, Around);
        // One black cable raceway from the engine section to the interstage, wider at its head.
        kit[LauncherBlack].SurfaceBox(0f, radius - 0.03f, 0f, 0.4f, half * 2f, 0.15f);
        kit[LauncherBlack].SurfaceBox(0.24f, radius - 0.03f, half - 1.0f, 0.55f, 1.7f, 0.17f);
        // Folded landing legs: at the hinge each takes most of its quadrant, at the foot 1.3 m.
        float engineSection = 3.2f; // the legs hinge on it, below this tank
        float bottom = -half - engineSection + F9LegBottomM;
        for (int i = 0; i < 4; i++)
            Blister(kit[LauncherBlack], Mathf.Pi * (0.25f + 0.5f * i), radius, new (float, float, float)[]
            {
                (bottom, 1.35f, 0f), (bottom, 1.35f, 0.22f), (bottom + 0.8f, 1.35f, 0.32f),
                (bottom + F9LegLengthM * 0.6f, 0.92f, 0.30f), (bottom + F9LegLengthM - 0.9f, 0.64f, 0.22f),
                (bottom + F9LegLengthM - 0.35f, 0.52f, 0.16f), (bottom + F9LegLengthM, 0.2f, 0.02f),
            });
    }

    /// <summary>Open black tube: the upper engine hangs inside it until the stages part.</summary>
    private static void InterstageTube(HistMeshKit kit, float radius, float half)
    {
        const float wall = 0.05f;
        HCylinder(kit[LauncherBlack], radius, -half, half, Around);
        kit[LauncherBlack].Lathe(Prof(radius, half, radius - wall, half), Around);
        kit[HDarkInterior].Lathe(Prof(radius - wall, half, radius - wall, -half), Around);
    }

    private static void FalconInterstage(HistMeshKit kit, PartDefinition definition)
    {
        var (radius, half) = SizeOf(definition);
        InterstageTube(kit, radius, half);
        // Grid fins folded down from the foot of the interstage, above the legs.
        var titanium = HMetal("grid_fin", new Color(0.26f, 0.25f, 0.24f), 0.5f, 0.5f, emission: 0.04f);
        for (int i = 0; i < 4; i++)
        {
            float azimuth = Mathf.Pi * (0.25f + 0.5f * i);
            kit[HDarkMetal].SurfaceBox(azimuth, radius - 0.03f, -half + 0.35f, 0.7f, 0.5f, 0.28f);
            // The hull behind the fin is black, so the folded fin reads as a dark block.
            kit[LauncherBlack].SurfaceBox(azimuth, radius - 0.12f, -half - F9FinLengthM * 0.5f, F9FinWidthM, F9FinLengthM, 0.14f);
            FoldedGridFin(kit[titanium], azimuth, radius + 0.06f, -half + 0.15f - F9FinLengthM * 0.5f);
        }
    }

    /// <summary>A grid fin lying on the hull: a frame closed by a diagonal lattice.</summary>
    private static void FoldedGridFin(HistGeo geo, float azimuth, float standoff, float y)
    {
        const float depth = 0.15f, frame = 0.07f, web = 0.03f, pitch = 0.17f;
        float w = F9FinWidthM * 0.5f, h = F9FinLengthM * 0.5f;
        Vector3 tangent = Tangent(azimuth), outward = Radial(azimuth);
        Vector3 At(float x, float up) => outward * (standoff + depth * 0.5f) + tangent * x + Vector3.Up * (y + up);
        void Bar(Vector2 a, Vector2 b, float thickness)
        {
            Vector2 along = (b - a).Normalized();
            Vector3 axis = tangent * along.X + Vector3.Up * along.Y;
            Vector2 middle = (a + b) * 0.5f;
            geo.Box(At(middle.X, middle.Y), new Basis(axis.Cross(outward).Normalized(), axis, outward),
                new Vector3(thickness, (b - a).Length(), depth));
        }
        Bar(new(-w, -h), new(w, -h), frame); Bar(new(-w, h), new(w, h), frame);
        Bar(new(-w, -h), new(-w, h), frame); Bar(new(w, -h), new(w, h), frame);
        for (float c = -w - h + pitch; c < w + h; c += pitch)
        {
            // up = x + c and up = c - x, clipped to the frame
            float left = Mathf.Max(-w, -h - c), right = Mathf.Min(w, h - c);
            if (right - left < 0.02f) continue;
            Bar(new(left, left + c), new(right, right + c), web);
            Bar(new(-left, left + c), new(-right, right + c), web);
        }
    }

    private static void UpperStageTank(HistMeshKit kit, PartDefinition definition, Material paint)
    {
        var (radius, half) = SizeOf(definition);
        HCylinder(kit[paint], radius, -half, half, Around);
        HDisk(kit[HDarkMetal], radius, half, facingUp: true, Around);
        HDisk(kit[HDarkMetal], radius, -half, facingUp: false, Around);
        foreach (float y in new[] { -half + 0.6f, 0f, half - 0.4f })
            HBand(kit[LauncherSeam], radius, y, 0.04f, 0.006f, Around);
        kit[paint].SurfaceBox(0f, radius - 0.03f, 0f, 0.3f, half * 1.9f, 0.12f);
    }

    /// <summary>
    /// Falcon fairing: boattail up from the stage, barrel, and the blunt half-ellipse nose of the
    /// photographs over the declared nose length.
    /// </summary>
    private static void FalconFairing(HistMeshKit kit, PartDefinition definition, bool halfShell)
    {
        var (radius, half) = SizeOf(definition);
        const float stageRadius = 1.85f;
        var profile = new List<Vector2>
        {
            new(stageRadius, -half), new(stageRadius + 0.25f, -half + 0.35f),
            new(radius - 0.12f, -half + F9FairingBoattailM - 0.3f), new(radius, -half + F9FairingBoattailM),
        };
        float nose = (float)definition.NoseLengthM;
        for (int i = 0; i <= 20; i++)
        {
            float angle = Mathf.Pi * 0.5f * i / 20f;
            profile.Add(new Vector2(radius * Mathf.Cos(angle), half - nose + nose * Mathf.Sin(angle)));
        }
        Clamshell(kit, profile, halfShell);
    }

    private static void GlennFairing(HistMeshKit kit, PartDefinition definition, bool halfShell)
    {
        var (radius, half) = SizeOf(definition);
        float nose = (float)definition.NoseLengthM;
        // Tangent ogive over the declared nose length with a rounded tip, as in the photographs.
        // The sphere touches the ogive where both have the ogive's 38 degree half angle.
        const float tip = 0.7f, sine = 0.62f;
        float sharp = nose + tip * (1f / sine - 1f), touch = tip * (1f - sine);
        var profile = new List<Vector2> { new(radius, -half) };
        for (int i = 0; i <= 40; i++)
        {
            float below = nose * Mathf.Pow(1f - i / 40f, 2f);
            float around = below < touch
                ? Mathf.Sqrt(tip * tip - (tip - below) * (tip - below))
                : (float)VehicleVisualPhysics.TangentOgiveRadius((nose - below) / sharp, radius, sharp);
            profile.Add(new Vector2(around, half - below));
        }
        Clamshell(kit, profile, halfShell);
        for (int i = 0; i < (halfShell ? 12 : 24); i++)
            kit[LauncherBlack].SurfaceBox(Mathf.Tau * (i + 0.5f) / 24f, radius - 0.02f, -half + 0.9f, 0.28f, 0.28f, 0.03f);
    }

    /// <summary>
    /// Two-piece fairing: outer skin, dark acoustic lining inside and both split lines. One half
    /// is the side towards +Z, between the split lines.
    /// </summary>
    private static void Clamshell(HistMeshKit kit, List<Vector2> profile, bool halfShell)
    {
        int around = halfShell ? Around / 2 : Around;
        float sweep = halfShell ? Mathf.Pi : Mathf.Tau;
        kit[FairingWhite].Lathe(profile, around, 0f, sweep, smoothDeg: 50f);
        var lining = profile.Select(p => new Vector2(Mathf.Max(0f, p.X - 0.05f), p.Y - 0.02f)).Reverse().ToList();
        kit[HDarkInterior].Lathe(lining, around, 0f, sweep, smoothDeg: 50f);
        // The seams stop short of the tip, which stays the highest point of the vehicle.
        var seam = profile.Where(p => p.X > 0.3f).Select(p => new Vector2(p.X + 0.008f, p.Y)).ToList();
        for (int side = 0; side < 2; side++)
            kit[LauncherSeam].Lathe(seam, 1, Mathf.Pi * side - 0.012f, Mathf.Pi * side + 0.012f, smoothDeg: 50f);
    }

    private static void GlennFirstStage(HistMeshKit kit, PartDefinition definition)
    {
        var (radius, half) = SizeOf(definition);
        const float engineSection = 4.0f; // below this tank
        float Station(float metresAboveBase) => metresAboveBase - engineSection - half;
        float darkTop = Station(NGDarkAftTopM);
        HCylinder(kit[GlennWhite], radius, darkTop, half, Around);
        // The aft module is dark and a little wider than the tanks.
        kit[LauncherBlack].Lathe(Prof(radius + NGAftProudM, -half, radius + NGAftProudM, darkTop - 0.6f, radius, darkTop), Around);
        HDisk(kit[HDarkInterior], radius, half, facingUp: true, Around);
        for (int i = 1; i < 6; i++)
            HBand(kit[LauncherSeam], radius, darkTop + i * (half - darkTop) / 6f, 0.05f, 0.006f, Around);
        // Dark conduit in two runs, with the white fitting between them.
        kit[LauncherBlack].SurfaceBox(0.9f, radius - 0.06f, Station(41.6f), 0.9f, 13.8f, 0.2f);
        kit[LauncherBlack].SurfaceBox(0.9f, radius - 0.06f, Station(20.6f), 0.9f, 19.6f, 0.2f);
        kit[GlennWhite].SurfaceBox(0.9f, radius - 0.06f, Station(32.6f), 0.5f, 4.2f, 0.2f);
        // One strake per side, tapering at both ends and ending on the aft module.
        float foot = Station(NGStrakeBottomM), top = foot + NGStrakeLengthM;
        for (int side = 0; side < 2; side++)
        {
            Vector3 outward = Radial(Mathf.Pi * side);
            Vector3 At(float proud, float y) => outward * (radius - 0.1f + proud) + Vector3.Up * y;
            kit[LauncherBlack].Slab(new[]
            {
                At(0f, foot), At(NGStrakeSpanM * 0.8f, foot + 1.2f), At(NGStrakeSpanM, foot + 4f),
                At(NGStrakeSpanM * 0.85f, top - 5f), At(0f, top),
            }, Tangent(Mathf.Pi * side), 0.45f);
        }
    }

    private static void GlennInterstage(HistMeshKit kit, PartDefinition definition)
    {
        var (radius, half) = SizeOf(definition);
        InterstageTube(kit, radius, half);
        // Four movable fins on the lower half, about 4.3 m along the hull and 0.85 m proud of it.
        for (int i = 0; i < 4; i++)
        {
            float azimuth = Mathf.Pi * 0.5f * i;
            Vector3 outward = Radial(azimuth);
            Vector3 At(float proud, float y) => outward * (radius - 0.1f + proud) + Vector3.Up * (y - half);
            kit[LauncherBlack].Slab(new[]
            {
                At(0f, 0.9f), At(0.75f, 1.1f), At(0.95f, 1.6f), At(0.95f, 3.9f), At(0.5f, 5.0f), At(0f, 5.2f),
            }, Tangent(azimuth), 0.6f);
            kit[HDarkMetal].SurfaceBox(azimuth, radius - 0.05f, -half + 3.0f, 1.5f, 3.2f, 0.25f);
        }
    }

    /// <summary>
    /// Shell lying on a cylinder about <paramref name="azimuth"/>. Rows run bottom to top as
    /// (height, half width along the hull, standoff); the crown stands off more than the edges.
    /// </summary>
    private static void Blister(HistGeo geo, float azimuth, float hullRadius,
        (float Y, float HalfWidth, float Depth)[] rows)
    {
        const int across = 10;
        Vector3 At((float Y, float HalfWidth, float Depth) row, float u, out Vector3 radial)
        {
            radial = Radial(azimuth + u * row.HalfWidth / hullRadius);
            return radial * (hullRadius + row.Depth * (1f - 0.4f * u * u)) + Vector3.Up * row.Y;
        }
        for (int j = 0; j + 1 < rows.Length; j++)
        {
            var (low, high) = (rows[j], rows[j + 1]);
            var slope = new Vector2(high.Y - low.Y, high.Depth - low.Depth).Normalized();
            for (int i = 0; i < across; i++)
            {
                float u0 = 2f * i / across - 1f, u1 = 2f * (i + 1) / across - 1f;
                Vector3 a = At(low, u0, out var ra), b = At(low, u1, out var rb);
                Vector3 c = At(high, u1, out var rc), d = At(high, u0, out var rd);
                Vector3 Normal(Vector3 radial) => radial * slope.X - Vector3.Up * slope.Y;
                geo.Quad(a, b, c, d, Normal(ra), Normal(rb), Normal(rc), Normal(rd),
                    Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down);
            }
            foreach (float u in new[] { -1f, 1f })
            {
                Vector3 bottom = At(low, u, out var rBottom), top = At(high, u, out var rTop);
                Vector3 side = Tangent(azimuth + u * low.HalfWidth / hullRadius) * u;
                geo.FlatQuad(bottom, top, rTop * (hullRadius - 0.02f) + Vector3.Up * high.Y,
                    rBottom * (hullRadius - 0.02f) + Vector3.Up * low.Y, side);
            }
        }
    }

    private sealed record NozzleFinish(Color Outer, bool Vacuum);

    // Regeneratively cooled steel (Merlin 1D), radiatively cooled niobium that oxidises to
    // bronze (Merlin Vacuum), copper-toned methalox bell (BE-4), dull hydrolox extension (BE-3U).
    private static NozzleFinish FinishOf(string engineModelId, bool vacuum) =>
        engineModelId.Split('-')[0] switch
        {
            "merlin1d" => new(vacuum ? new Color(0.44f, 0.34f, 0.24f) : new Color(0.50f, 0.50f, 0.52f), vacuum),
            "be4" => new(new Color(0.52f, 0.34f, 0.22f), vacuum),
            _ => new(new Color(0.62f, 0.63f, 0.65f), vacuum),
        };

    /// <summary>
    /// Exit diameter drawn for a mount: the declared one. No source gives BE-3U's, so an
    /// undeclared bell takes nine tenths of the distance to its nearest neighbour: the largest
    /// that still leaves daylight between the bells, an upper bound and not a measurement.
    /// </summary>
    private static double DrawnExitDiameterM(EngineModelDefinition model, EngineClusterDefinition cluster,
        double stageDiameterM)
    {
        if (model.BellExitDiameterM is { } declared) return declared;
        double closest = stageDiameterM;
        for (int i = 0; i < cluster.Engines.Count; i++)
            for (int j = i + 1; j < cluster.Engines.Count; j++)
                closest = System.Math.Min(closest,
                    (cluster.Engines[i].Position - cluster.Engines[j].Position).Magnitude);
        return 0.9 * closest;
    }

    /// <summary>
    /// Draws every nozzle of the commercial launchers at its declared exit diameter and hands
    /// the same radius to the plumes. The first-stage heat shield sits above the exits, so the
    /// bells stay open from below.
    /// </summary>
    private void AddCommercialEngines(Vessel vessel, IReadOnlyDictionary<Part, Vector3d> positions)
    {
        var catalog = GetEngineCatalog();
        if (catalog == null) return;
        var plumeMounts = new List<PlumeSystem.EnginePlumeMount>();
        foreach (var part in vessel.Parts.Parts)
        {
            var definition = part.Definition;
            if (!part.HasEngineRuntime || !positions.TryGetValue(part, out var centre)
                || !catalog.Clusters.TryGetValue(definition.EngineClusterId, out var cluster)
                || !catalog.Models.TryGetValue(cluster.EngineModelId, out var model))
                continue;

            bool vacuum = definition.IspVac - definition.IspSL > 60.0;
            float exitR = (float)(0.5 * DrawnExitDiameterM(model, cluster, definition.DiameterM));
            // Throat of the published area ratios (16 for Merlin 1D, 165 for Merlin Vacuum);
            // an 80 % bell of a 15 degree cone, kept short enough to leave the powerhead its room.
            float throatR = exitR * (vacuum ? 0.078f : 0.25f);
            float length = Mathf.Min(0.8f * (exitR - throatR) / Mathf.Tan(Mathf.DegToRad(15f)),
                0.85f * (float)definition.LengthM);
            var mesh = NozzleMesh(model.Id, exitR, throatR, length, FinishOf(model.Id, vacuum));
            double exitY = centre.Y - definition.LengthM * 0.5;

            int count = System.Math.Min(part.EngineStates.Count, cluster.Engines.Count);
            for (int i = 0; i < count; i++)
            {
                var mount = cluster.Engines[i].Position;
                var position = new Vector3((float)(centre.X + mount.X), (float)(exitY + mount.Y),
                    (float)(centre.Z + mount.Z)) / MetresPerUnit;
                string id = part.EngineStates[i].InstanceId;
                plumeMounts.Add(new PlumeSystem.EnginePlumeMount(id, position, exitR / MetresPerUnit, vacuum));
                AddMetreMesh($"Bell_{id.Replace(':', '_')}", mesh, position);
            }
            AddMetreMesh(vacuum ? "ThrustStructure" : "EngineBase", vacuum
                ? ThrustStructureMesh(definition, cluster, length)
                : EngineBaseMesh(definition, cluster, exitR, throatR, length), ToV3(centre) / MetresPerUnit);
        }

        if (plumeMounts.Count == 0) return;
        _plumes = new PlumeSystem { Name = "EnginePlumes" };
        AddChild(_plumes);
        _plumes.SetupGenericCluster(plumeMounts);
    }

    private MeshInstance3D? AddMetreMesh(string name, Mesh? mesh, Vector3 position)
    {
        if (mesh == null) return null;
        var node = new MeshInstance3D
        {
            Name = name,
            Mesh = mesh,
            Position = position,
            Scale = Vector3.One / MetresPerUnit,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        AddChild(node);
        return node;
    }

    private static ArrayMesh? CachedMetreMesh(string key, Action<HistMeshKit> build)
    {
        if (HistMeshCache.TryGetValue(key, out var cached)) return cached;
        var kit = new HistMeshKit();
        build(kit);
        return HistMeshCache[key] = kit.Build();
    }

    private static float NozzleRadius(float fromExit, float exitR, float throatR) =>
        throatR + (exitR - throatR) * Mathf.Pow(1f - fromExit, 0.62f);

    /// <summary>One engine, origin at the centre of its exit plane: the wall, its sooty inside and the powerhead.</summary>
    private static ArrayMesh? NozzleMesh(string modelId, float exitR, float throatR, float length,
        NozzleFinish finish) => CachedMetreMesh($"nozzle_{modelId}_{length:F2}", kit =>
    {
        const int samples = 14;
        const float wall = 0.015f;
        var outer = new List<Vector2>();
        var inner = new List<Vector2>();
        for (int i = 0; i <= samples; i++)
        {
            float t = (float)i / samples;
            float r = NozzleRadius(t, exitR, throatR);
            outer.Add(new Vector2(r + wall, t * length));
            inner.Insert(0, new Vector2(r, t * length));
        }
        var metal = HMetal("nozzle_" + modelId, finish.Outer, 0.55f, 0.42f, emission: 0.05f);
        kit[metal].Lathe(outer, 40, smoothDeg: 60f);
        kit[metal].Lathe(Prof(exitR, 0f, exitR + wall, 0f), 40);
        kit[HPaint("bell_soot", new Color(0.03f, 0.028f, 0.026f), 0.9f)].Lathe(inner, 40, smoothDeg: 60f);
        // The dark throat closes the view up the nozzle; chamber and turbopump stand above it.
        HDisk(kit[HPaint("throat", new Color(0.01f, 0.01f, 0.01f), 1f)], throatR, length, facingUp: false, 40);
        float chamberR = Mathf.Max(throatR * 1.5f, 0.16f);
        kit[HDarkMetal].Lathe(Prof(throatR + wall, length, chamberR, length + chamberR,
            chamberR, length + chamberR * 2.6f, 0f, length + chamberR * 3f), 20);
        kit[HDarkMetal].Frustum(new Vector3(chamberR * 1.7f, length, 0f),
            new Vector3(chamberR * 1.7f, length + chamberR * 2f, 0f), chamberR * 0.6f, chamberR * 0.6f, 14, true, true);
    });

    /// <summary>
    /// Skirt and base heat shield of a clustered first stage, origin at the part centre. The
    /// shield sits above the exits, so the bells hang open below it, each through its own boot.
    /// </summary>
    private static ArrayMesh? EngineBaseMesh(PartDefinition definition, EngineClusterDefinition cluster,
        float exitR, float throatR, float length) => CachedMetreMesh("base_" + definition.Id, kit =>
    {
        var (radius, half) = SizeOf(definition);
        if (definition.VehicleFamily == "newglenn") radius += NGAftProudM;
        // About 0.9 m of each bell hangs below the shield: an estimate from launch photographs.
        float shield = -half + Mathf.Min(0.9f, length * 0.8f);
        var skin = LauncherBlack;
        var shieldMat = HPaint("engine_shield", new Color(0.12f, 0.115f, 0.11f), 0.88f);
        HCylinder(kit[skin], radius, shield, half, Around);
        float bootR = NozzleRadius((shield + half) / length, exitR, throatR) + 0.075f;
        var bells = cluster.Engines.Select(e => new Vector2((float)e.Position.X, (float)e.Position.Z)).ToArray();
        ShieldAroundBells(kit[shieldMat], bells, bootR, radius, shield);
        foreach (var bell in bells)
            kit[skin].Torus(new Vector3(bell.X, shield, bell.Y), bootR, 0.05f, 28, 8);
    });

    /// <summary>
    /// Downward disc with one hole per bell. Each bell owns the part of the disc nearest to it,
    /// a convex cell filled with quads from the hole out to the cell's edge.
    /// </summary>
    private static void ShieldAroundBells(HistGeo geo, Vector2[] bells, float holeRadius, float radius, float y)
    {
        const int rays = 120;
        foreach (var bell in bells)
        {
            Vector3 At(int ray, bool edge)
            {
                var direction = Vector2.FromAngle(Mathf.Tau * ray / rays);
                float along = bell.Dot(direction);
                float reach = -along + Mathf.Sqrt(along * along + radius * radius - bell.LengthSquared());
                foreach (var other in bells)
                {
                    float toward = direction.Dot(other - bell);
                    // 2 cm of overlap closes the corners where three cells meet between rays.
                    if (toward > 1e-4f) reach = Mathf.Min(reach, 0.5f * (other - bell).LengthSquared() / toward + 0.02f);
                }
                var point = bell + direction * (edge ? Mathf.Max(reach, holeRadius) : holeRadius);
                return new Vector3(point.X, y, point.Y);
            }
            for (int ray = 0; ray < rays; ray++)
                geo.FlatQuad(At(ray, false), At(ray + 1, false), At(ray + 1, true), At(ray, true), Vector3.Down);
        }
    }

    /// <summary>Cone that carries an upper stage's engines from the tank bottom, origin at the part centre.</summary>
    private static ArrayMesh? ThrustStructureMesh(PartDefinition definition, EngineClusterDefinition cluster,
        float length) => CachedMetreMesh($"thrust_{definition.Id}_{length:F2}", kit =>
    {
        float radius = (float)definition.DiameterM * 0.5f, half = (float)definition.LengthM * 0.5f;
        float reach = 0.35f + cluster.Engines.Max(e =>
            Mathf.Sqrt((float)(e.Position.X * e.Position.X + e.Position.Z * e.Position.Z)));
        float bottom = Mathf.Min(-half + length + 0.35f, half - 0.3f);
        kit[HDarkMetal].Lathe(Prof(0f, bottom, reach, bottom, radius * 0.8f, half), 40, smoothDeg: 10f);
    });
}
