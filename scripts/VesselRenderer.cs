namespace Exosphere.Game;

using Godot;
using System.Linq;
using Exosphere.Simulation;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Physics;
using Exosphere.Simulation.Presentation;
using Exosphere.Simulation.Propulsion;
using Exosphere.Simulation.Visual;

public partial class VesselRenderer : Node3D
{
    public Vessel? TargetVessel { get; set; }

    private readonly Dictionary<string, Node3D> _partNodes = new();
    private readonly Dictionary<string, Node3D> _parachuteVisuals = new();
    private MeshInstance3D? _hullMesh;
    private PlumeSystem?    _plumes;
    private bool _usesGenericPlumes;
    private bool _hasSuperHeavy;
    private bool _isV3Variant;
    private int _selectedShipEngines = 6;
    private readonly HashSet<string> _superHeavyEngineIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _shipEngineIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _perEngineThrottle = new(StringComparer.Ordinal);
    private readonly List<EngineReadout> _engineReadoutScratch = new();
    private readonly List<EngineReadout> _superHeavyReadoutScratch = new();
    private readonly List<EngineReadout> _shipReadoutScratch = new();
    private double _engineVisualTimer;
    private double _thermalVisualTimer;
    private double _landingGearStateTimer;
    private double _parachuteStateTimer;
    private bool _landingGearDeployed;
    private double _landingGearMotionDelta;
    private float _lastGlow = float.NaN;
    private bool? _lastVisualHotStage;
    private float _lastVisualSuperHeavyThrottle = float.NaN;
    private float _lastVisualShipThrottle = float.NaN;
    private CelestialBody? _cachedPresentationBody;
    private double _cachedPresentationAltitude;
    private double _cachedPresentationPressureRatio;
    private double _presentationSampleTimer;
    private static EngineDefinitionCatalog? _engineCatalog;
    private static bool _engineCatalogLoadAttempted;

    private const double EngineVisualPeriodSeconds = 1.0 / 30.0;
    private const double ThermalVisualPeriodSeconds = 1.0 / 15.0;
    private const double SecondaryVisualPeriodSeconds = 1.0 / 20.0;
    private const double PresentationSamplePeriodSeconds = 1.0 / 20.0;
    public const string StarshipFlapBladeGroup = "starship_flap_blade";
    public const string StarshipFlapRootGroup = "starship_flap_root";
    public const string StarshipFlapHingeGroup = "starship_flap_hinge";
    public const string StarshipEngineExitGroup = "starship_engine_exit";

    private sealed class LandingLegRig
    {
        public Node3D Root = null!;
        public MeshInstance3D Strut = null!;
        public MeshInstance3D Foot = null!;
        public int Index;
        public float FullLength;
        public float LastVisibleLength = -1f;
        public double CompressionM;
    }

    private readonly List<LandingLegRig> _landingLegRigs = new();
    private float _landingGearDeployment;

    private enum TileCharZone { Belly, Nose, FwdFlap, AftFlap }

    // Windward heat-shield tile materials grouped by zone so belly, nose and flaps
    // char at different rates during re-entry.
    private readonly Dictionary<TileCharZone, List<ShaderMaterial>> _tileZoneMats = new();
    private readonly List<ShaderMaterial> _shipSteelMats = new();
    private readonly List<ShaderMaterial> _steelMats = new();
    private static readonly Color TileBaseColor = new(0.070f, 0.068f, 0.072f);
    private OmniLight3D? _engineBayLight;
    private OmniLight3D? _engineRimLight;
    private OmniLight3D? _skyFillLight;
    private bool _vehicleLightsSuperHeavy;

    // Starship and Super Heavy are 9 m across.
    private const float BodyR = (float)StarshipAirframe.HullRadiusM / MetresPerUnit;
    private const float MetresPerUnit = 2.8f;

    // ── Build entry point ─────────────────────────────────────────────────

    public void BuildFromVessel(Vessel vessel)
    {
        TargetVessel = vessel;
        ClearNodes();

        bool hasSH = vessel.Parts.Parts.Any(
            p => p.Definition.IsStarshipFamily && p.Definition.HasVehicleRole("booster"));
        bool hasStarship = vessel.Parts.Parts.Any(p =>
            p.Definition.IsStarshipFamily
            && (p.Definition.HasVehicleRole("ship_engines")
                || p.Definition.HasVehicleRole("command")));
        bool hasFalcon9 = vessel.Parts.Parts.Any(p => string.Equals(
            p.Definition.VehicleFamily, "falcon9", StringComparison.OrdinalIgnoreCase));
        bool hasNewGlenn = vessel.Parts.Parts.Any(p => string.Equals(
            p.Definition.VehicleFamily, "newglenn", StringComparison.OrdinalIgnoreCase));
        _hasSuperHeavy = hasSH;
        _isV3Variant = vessel.Parts.Parts.Any(p =>
            p.Definition.Id.StartsWith("starship_v3_", StringComparison.Ordinal)
            || p.Definition.Id.StartsWith("super_heavy_v3_", StringComparison.Ordinal));
        _shipSkirtY = hasSH ? M(Booster.TopM) : M(StarshipAirframe.SkirtStationM(vessel.Parts));
        BuildEngineVisualGroups(vessel);
        _selectedShipEngines = vessel.Parts.Parts
            .FirstOrDefault(p => p.Definition.IsStarshipFamily
                && p.Definition.HasVehicleRole("ship_engines"))?.SelectedEngineCount ?? 6;
        if (hasSH || hasStarship)
        {
            if (hasSH) BuildSuperHeavy(vessel, carriesShip: hasStarship);
            if (hasStarship) BuildStarshipSection(vessel);
        }
        else if (hasFalcon9)           BuildFalcon9Section(vessel);
        else if (hasNewGlenn)          BuildNewGlennSection(vessel);
        else                           BuildGenericVessel(vessel);
        AddFrostShells(vessel);
        AddChild(new VesselCloudOcclusion { Name = "VesselCloudOcclusion" });
    }

    /// <summary>
    /// Builds one non-overlapping angular sector of the Starship tangent ogive.
    /// Adjacent sectors can use different materials while retaining one continuous
    /// silhouette. Each sector owns its wedge of the aft cap, preventing the planet
    /// from showing through when the orbital camera looks along the vehicle axis.
    /// </summary>
    private static ArrayMesh BuildOgiveSectorMesh(float length,
        Func<float, float> radiusAt, float startAngle, float arc,
        int axialSegments = 24, int radialSegments = 40)
    {
        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        for (int axial = 0; axial <= axialSegments; axial++)
        {
            float u0 = axial / (float)axialSegments;
            float y = u0 * length;
            float radius = radiusAt(u0);
            for (int radial = 0; radial <= radialSegments; radial++)
            {
                float sectorU = radial / (float)radialSegments;
                float angle = startAngle + arc * sectorU;
                surface.SetUV(new Vector2(radial / (float)radialSegments, u0));
                surface.AddVertex(new Vector3(
                    radius * Mathf.Cos(angle), y, radius * Mathf.Sin(angle)));
            }
        }
        int rowStride = radialSegments + 1;
        for (int axial = 0; axial < axialSegments; axial++)
        for (int radial = 0; radial < radialSegments; radial++)
        {
            int i00 = axial * rowStride + radial;
            int i10 = i00 + rowStride;
            int i01 = i00 + 1;
            int i11 = i10 + 1;
            // Match the exterior clockwise winding used by the cylindrical TPS
            // sector. The legacy full ogive hid the reversed winding because its
            // closed 360-degree shell exposed the opposite side; once split by
            // material, that error swapped the visible steel and TPS regions.
            surface.AddIndex(i00);
            surface.AddIndex(i11);
            surface.AddIndex(i10);
            surface.AddIndex(i00);
            surface.AddIndex(i01);
            surface.AddIndex(i11);
        }

        // Close the aft-facing base with its own vertices so the cap keeps a flat
        // inward normal without averaging with the curved ogive wall. The body no
        // longer owns this plane; leaving it open exposes the planet through the
        // nose when the orbital camera looks back along the vehicle axis.
        int capCenter = (axialSegments + 1) * (radialSegments + 1);
        surface.SetUV(new Vector2(0.5f, 0.5f));
        surface.AddVertex(new Vector3(0f, 0f, 0f));
        int capRing = capCenter + 1;
        for (int radial = 0; radial <= radialSegments; radial++)
        {
            float sectorU = radial / (float)radialSegments;
            float angle = startAngle + arc * sectorU;
            float radius = radiusAt(0f);
            surface.SetUV(new Vector2(
                0.5f + 0.5f * Mathf.Cos(angle), 0.5f + 0.5f * Mathf.Sin(angle)));
            surface.AddVertex(new Vector3(
                radius * Mathf.Cos(angle), 0f, radius * Mathf.Sin(angle)));
        }

        for (int radial = 0; radial < radialSegments; radial++)
        {
            surface.AddIndex(capCenter);
            surface.AddIndex(capRing + radial);
            surface.AddIndex(capRing + radial + 1);
        }

        surface.GenerateNormals();
        return surface.Commit()!;
    }

    // ── Falcon 9 Block 5 dedicated visual path ────────────────────────────
    //
    // Reuses the same helper toolkit as Starship/Super Heavy — SteelMat/Mat,
    // AddWeldRing(s), AddHullRing, AddSurfaceBox, and the AddRaptor
    // stacked-frusta bell technique (adapted below into AddSimpleEngineBell) — instead
    // of falling through the flat-cylinder generic path. Falcon 9's first
    // stage is painted white/off-white bare aluminum with visible welds and
    // stringer rings, not Starship's raw brushed steel, so the hull uses a
    // plain Mat() white material with weld-ring/raceway accents rather than
    // SteelMat's brushed-anisotropy shader (that shader's look is tuned for
    // exposed stainless, which would read wrong for a painted booster).
    //
    // Reutiliza el mismo set de helpers de Starship/Super Heavy en vez de
    // caer al camino genérico de cilindros planos. La primera etapa de
    // Falcon 9 es aluminio pintado blanco, no acero crudo como Starship, así
    // que usamos Mat() blanco liso en vez del shader de acero.
    private void BuildFalcon9Section(Vessel vessel)
    {
        _usesGenericPlumes = true;
        var positions = vessel.Parts.ComputePartLocalPositions();
        double minimumY = positions.Count == 0
            ? 0.0
            : positions.Min(pair => pair.Value.Y - pair.Key.Definition.LengthM * 0.5);
        double datumShiftY = -minimumY;
        float ToU(double m) => (float)(m / MetresPerUnit);
        float YOf(Vector3d local) => ToU(local.Y + datumShiftY);

        var hullWhite       = Mat(new Color(0.90f, 0.90f, 0.87f), 0.20f, 0.42f);
        var darkTrim        = Mat(new Color(0.40f, 0.40f, 0.43f), 0.85f, 0.40f);
        var interstageBlack = Mat(new Color(0.035f, 0.035f, 0.04f), 0.22f, 0.55f);
        var fairingWhite    = Mat(new Color(0.94f, 0.94f, 0.93f), 0.05f, 0.28f);
        var sootMat         = Mat(new Color(0.11f, 0.10f, 0.095f), 0.32f, 0.70f);
        var octawebMat      = Mat(new Color(0.24f, 0.24f, 0.26f), 0.80f, 0.46f);

        MeshInstance3D? firstStageMesh = null;

        foreach (var (part, localPos) in positions)
        {
            var definition = part.Definition;
            float y = YOf(localPos);
            float halfH = ToU(definition.LengthM * 0.5);
            float radius = ToU(definition.DiameterM * 0.5);

            switch (definition.Id)
            {
                case "falcon9_first_stage_tank":
                {
                    firstStageMesh = AddMesh("F9FirstStage",
                        new CylinderMesh
                        {
                            TopRadius = radius, BottomRadius = radius,
                            Height = halfH * 2f, RadialSegments = 56,
                            // Top butts against the interstage below the same
                            // radius — suppress this cap so the two coincident
                            // discs don't z-fight into a bright seam line.
                            CapTop = false,
                        },
                        hullWhite, new Vector3(0, y, 0));
                    // Visible stringer/ring frames along the barrel.
                    AddWeldRings("F9Stringer", radius + 0.012f,
                        y - halfH + 1.2f, y + halfH - 1.4f, 9);
                    // The single iconic vertical raceway duct.
                    AddSurfaceBox("F9Raceway", angle: 0f, y: y,
                        height: halfH * 1.86f, width: 0.085f, depth: 0.15f,
                        mat: darkTrim, radius: radius + 0.012f);
                    // Static scorch/soot gradient near the octaweb base — a
                    // short darker band blended with the white paint rather
                    // than Starship's live thermal charring.
                    AddHullRing("F9SootBand", radius + 0.006f,
                        y - halfH + 0.55f, 1.05f, sootMat);
                    break;
                }
                case "falcon9_interstage":
                {
                    // Real interstage is a black composite shroud, subtly
                    // tapered rather than a flat cylinder.
                    AddMesh("F9Interstage",
                        new CylinderMesh
                        {
                            TopRadius = radius * 0.86f, BottomRadius = radius,
                            Height = halfH * 2f, RadialSegments = 48,
                            // Same seam fix: top meets the second stage's
                            // bottom cap, bottom meets the first stage's
                            // (already-suppressed) top — only one side of
                            // each junction may keep a cap.
                            CapTop = false,
                        },
                        interstageBlack, new Vector3(0, y, 0));
                    AddF9GridFins(y - halfH * 0.35f, radius);
                    break;
                }
                case "falcon9_second_stage_tank":
                {
                    AddMesh("F9SecondStage",
                        new CylinderMesh
                        {
                            TopRadius = radius, BottomRadius = radius,
                            Height = halfH * 2f, RadialSegments = 48,
                        },
                        hullWhite, new Vector3(0, y, 0));
                    AddWeldRings("F9UpperStringer", radius + 0.012f,
                        y - halfH + 0.6f, y + halfH - 0.6f, 3);
                    break;
                }
                case "merlin1d_cluster9_block5":
                {
                    // Octaweb thrust structure: a dark, wide disc the nine
                    // Merlins mount to, scorched at its rim.
                    AddMesh("F9Octaweb",
                        new CylinderMesh
                        {
                            TopRadius = radius, BottomRadius = radius * 1.03f,
                            Height = halfH * 2f, RadialSegments = 48,
                            CapTop = false,
                        },
                        octawebMat, new Vector3(0, y, 0));
                    AddHullRing("F9OctawebSoot", radius * 1.035f,
                        y - halfH * 0.55f, halfH * 0.9f, sootMat);
                    break;
                }
                case "falcon9_fairing_standard":
                case "falcon9_fairing_extended":
                {
                    BuildFalcon9Fairing(y, halfH * 2f, radius, fairingWhite, darkTrim);
                    break;
                }
                case "merlin1d_vac_block5":
                {
                    // Simple mount plate; the vacuum bell itself is added
                    // below alongside the octaweb engines, from cluster data.
                    AddMesh("F9SecondStageMount",
                        new CylinderMesh
                        {
                            TopRadius = radius, BottomRadius = radius * 0.9f,
                            Height = halfH * 2f, RadialSegments = 40,
                            CapTop = false,
                        },
                        octawebMat, new Vector3(0, y, 0));
                    break;
                }
                default:
                {
                    // Payload simulator and anything unanticipated: keep a
                    // plain neutral cylinder rather than inventing new detail.
                    AddMesh($"F9_{definition.Id}",
                        new CylinderMesh
                        {
                            TopRadius = radius, BottomRadius = radius,
                            Height = halfH * 2f, RadialSegments = 32,
                        },
                        darkTrim, new Vector3(0, y, 0));
                    break;
                }
            }
        }

        _hullMesh = firstStageMesh;
        Node3D fallbackNode = (Node3D?)_hullMesh ?? this;
        foreach (var part in vessel.Parts.Parts)
            _partNodes[part.InstanceId] = fallbackNode;

        // Merlin engine bells, positioned from the same engine-cluster JSON
        // data the physics/torque model already uses (real octaweb layout —
        // 1 centre + 8 outer — and the single second-stage MVac), not an
        // invented layout.
        var catalog = GetEngineCatalog();
        if (catalog == null) return;
        // Sea-level Merlin bells read as brushed steel/silver; the vacuum
        // Merlin's larger niobium-alloy extension oxidizes to a duller,
        // warmer bronze-brown.
        var merlinSlMat  = Mat(new Color(0.55f, 0.55f, 0.57f), 0.85f, 0.32f);
        var merlinVacMat = Mat(new Color(0.44f, 0.34f, 0.24f), 0.55f, 0.55f);
        var merlinNubMat = Mat(new Color(0.30f, 0.31f, 0.29f), 0.82f, 0.42f);
        var plumeMounts = new List<PlumeSystem.EnginePlumeMount>();
        foreach (var enginePart in vessel.Parts.Parts.Where(p =>
                     p.HasEngineRuntime
                     && !string.IsNullOrWhiteSpace(p.Definition.EngineClusterId)))
        {
            if (!positions.TryGetValue(enginePart, out var partPosition)
                || !catalog.Clusters.TryGetValue(
                    enginePart.Definition.EngineClusterId, out var cluster))
                continue;

            bool vacuum = enginePart.Definition.Id == "merlin1d_vac_block5";
            float exitRadius = enginePart.Definition.EngineCount > 1
                ? (float)System.Math.Clamp(
                    enginePart.Definition.DiameterM
                    / (2.0 * System.Math.Sqrt(enginePart.Definition.EngineCount)),
                    0.22, 0.62)
                : (float)System.Math.Clamp(
                    enginePart.Definition.DiameterM * 0.32, 0.35, 0.95);
            float throatRadius = vacuum ? exitRadius * 0.12f : exitRadius * 0.30f;
            float bellLen = vacuum ? exitRadius * 2.7f : exitRadius * 1.35f;
            float exitY = YOf(partPosition) - ToU(enginePart.Definition.LengthM * 0.5);

            int count = System.Math.Min(
                enginePart.EngineStates.Count, cluster.Engines.Count);
            for (int i = 0; i < count; i++)
            {
                var local = cluster.Engines[i].Position;
                var position = new Vector3(
                    ToU(partPosition.X + local.X),
                    exitY + ToU(local.Y),
                    ToU(partPosition.Z + local.Z));
                string id = enginePart.EngineStates[i].InstanceId;
                plumeMounts.Add(new PlumeSystem.EnginePlumeMount(
                    id, position, exitRadius / MetresPerUnit, vacuum));
                AddSimpleEngineBell(
                    $"Merlin_{id.Replace(':', '_')}", position,
                    exitRadius, throatRadius, bellLen,
                    vacuum ? merlinVacMat : merlinSlMat, merlinNubMat);
            }
        }

        if (plumeMounts.Count > 0)
        {
            _plumes = new PlumeSystem { Name = "EnginePlumes" };
            AddChild(_plumes);
            _plumes.SetupGenericCluster(plumeMounts);
        }
    }

    // A proper tangent-ogive nose over a cylindrical barrel (not a rounded
    // CapsuleMesh) with a visible longitudinal separation line for the
    // two-piece clamshell fairing.
    private void BuildFalcon9Fairing(
        float centerY, float totalHeight, float radius,
        Material hullMat, Material seamMat)
    {
        float bottom = centerY - totalHeight * 0.5f;
        float barrelH = totalHeight * 0.42f;
        float noseH   = totalHeight - barrelH;
        float barrelTop = bottom + barrelH;

        AddMesh("F9FairingBarrel",
            new CylinderMesh
            {
                TopRadius = radius, BottomRadius = radius,
                Height = barrelH, RadialSegments = 48,
                CapBottom = false,
            },
            hullMat, new Vector3(0, bottom + barrelH * 0.5f, 0));

        const int noseSeg = 14;
        float NoseR(float u) =>
            (float)VehicleVisualPhysics.TangentOgiveRadius(u, radius, noseH);
        for (int i = 0; i < noseSeg; i++)
        {
            float u0 = (float)i / noseSeg;
            float u1 = (float)(i + 1) / noseSeg;
            float rBot = NoseR(u0);
            float rTop = NoseR(u1);
            float segH = noseH / noseSeg;
            float yMid = barrelTop + (u0 + u1) * 0.5f * noseH;
            AddMesh($"F9FairingNose{i}",
                new CylinderMesh
                {
                    TopRadius = rTop, BottomRadius = rBot,
                    Height = segH * 1.05f, RadialSegments = 48,
                    CapTop = i == noseSeg - 1, CapBottom = false,
                },
                hullMat, new Vector3(0, yMid, 0));
        }

        // Circumferential seam at the barrel/ogive transition.
        AddHullRing("F9FairingRing", radius + 0.01f, barrelTop, 0.05f, seamMat);
        // Two longitudinal separation lines (the real clamshell split plane).
        foreach (float angle in new[] { 0f, Mathf.Pi })
            AddSurfaceBox($"F9FairingSeam{(int)Mathf.RadToDeg(angle)}", angle, centerY,
                totalHeight * 0.98f, 0.02f, 0.08f, seamMat, radius + 0.012f);
    }

    // Four fixed grid fins near the top of the first stage — smaller and a
    // simpler solid/perforated titanium grid than Starship's larger hinged
    // fins, adapted from the same BuildGridFinPlateMesh geometry.
    private void AddF9GridFins(float y, float bodyRadius)
    {
        var finMat = Mat(new Color(0.52f, 0.52f, 0.54f), 0.55f, 0.55f);
        var mountMat = Mat(new Color(0.30f, 0.30f, 0.32f), 0.80f, 0.45f);
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.Pi * 0.5f + Mathf.Pi * 0.25f;
            float cos = Mathf.Cos(a);
            float sin = Mathf.Sin(a);
            float deg = -Mathf.RadToDeg(a);

            AddMesh($"F9GridMount{i}",
                new BoxMesh { Size = new Vector3(0.22f, 0.45f, 0.30f) },
                mountMat, new Vector3((bodyRadius + 0.01f) * cos, y, (bodyRadius + 0.01f) * sin));

            var fin = new MeshInstance3D
            {
                Name = $"F9GridFin{i}",
                Mesh = BuildGridFinPlateMesh(
                    rootChord: 0.62f, tipChord: 0.48f, height: 0.68f, thickness: 0.06f),
                Position = new Vector3(
                    (bodyRadius + 0.30f) * cos, y + 0.05f, (bodyRadius + 0.30f) * sin),
                RotationDegrees = new Vector3(0f, deg, 0f),
            };
            fin.SetSurfaceOverrideMaterial(0, finMat);
            AddChild(fin);
        }
    }

    // Single-frustum engine bell: a clean bell-to-throat taper (no separate
    // throat plug/lattice like Raptor) plus a small gimbal-actuator/turbopump
    // nub. Modeled on AddRaptor's structure but simplified to one frustum
    // instead of stacked rings, since neither a Merlin nor a BE-4/BE-3U bell
    // has Raptor's pronounced contoured shape. Takes its bell/nub materials as
    // parameters rather than hardcoding a Merlin-specific palette, so Falcon 9
    // and New Glenn (different engines, different colors) can share the same
    // geometry without one family's engines rendering in the other's finish.
    private void AddSimpleEngineBell(
        string name, Vector3 pos, float exitR, float throatR, float bellLen,
        Material bellMat, Material nubMat)
    {
        float topR = throatR * 1.15f;
        AddMesh($"{name}Bell",
            new CylinderMesh
            {
                TopRadius = topR, BottomRadius = exitR, Height = bellLen,
                RadialSegments = 32, CapTop = false, CapBottom = false,
            },
            bellMat, pos + Vector3.Up * (bellLen * 0.5f));

        AddMesh($"{name}ExitLip",
            new CylinderMesh
            {
                TopRadius = exitR * 1.02f, BottomRadius = exitR * 1.02f,
                Height = 0.04f, RadialSegments = 32, CapTop = false, CapBottom = false,
            },
            bellMat, pos + Vector3.Up * 0.02f);

        AddMesh($"{name}Throat",
            new CylinderMesh
            {
                TopRadius = throatR * 0.8f, BottomRadius = throatR,
                Height = bellLen * 0.35f, RadialSegments = 20,
            },
            nubMat, pos + Vector3.Up * (bellLen + bellLen * 0.16f));

        // Compact gimbal actuator / turbopump nub above the throat.
        AddMesh($"{name}Actuator",
            new SphereMesh { Radius = topR * 0.65f, Height = topR * 1.3f, RadialSegments = 12, Rings = 8 },
            nubMat, pos + Vector3.Up * (bellLen + bellLen * 0.42f));
    }

    // ── New Glenn dedicated visual path ────────────────────────────────────
    //
    // Same toolkit and same seam-avoidance discipline as BuildFalcon9Section —
    // continuous per-part barrels, panel-line rings instead of Starship's
    // brushed-steel weld bands (New Glenn's airframe is composite, not exposed
    // metal), a flared dark boattail around the 7-engine BE-4 cluster, and
    // fixed reentry strakes instead of Falcon 9's grid fins (New Glenn does
    // not use a grid-fin descent system). 7 m diameter throughout — unlike
    // Falcon 9, the fairing does not step out from the booster diameter, so
    // no diameter transition geometry is needed at that joint.
    //
    // Mismo set de herramientas y misma disciplina anti-costura que
    // BuildFalcon9Section. El fuselaje de New Glenn es compuesto (paneles,
    // no soldaduras de metal expuesto) y usa strakes fijos en vez de rejillas.
    private void BuildNewGlennSection(Vessel vessel)
    {
        _usesGenericPlumes = true;
        var positions = vessel.Parts.ComputePartLocalPositions();
        double minimumY = positions.Count == 0
            ? 0.0
            : positions.Min(pair => pair.Value.Y - pair.Key.Definition.LengthM * 0.5);
        double datumShiftY = -minimumY;
        float ToU(double m) => (float)(m / MetresPerUnit);
        float YOf(Vector3d local) => ToU(local.Y + datumShiftY);

        var hullWhite       = Mat(new Color(0.87f, 0.89f, 0.92f), 0.22f, 0.40f);
        var darkTrim        = Mat(new Color(0.38f, 0.39f, 0.42f), 0.80f, 0.42f);
        var interstageBlack = Mat(new Color(0.04f, 0.04f, 0.045f), 0.24f, 0.52f);
        var fairingWhite    = Mat(new Color(0.95f, 0.95f, 0.95f), 0.05f, 0.26f);
        var sootMat         = Mat(new Color(0.10f, 0.095f, 0.09f), 0.30f, 0.68f);
        var boattailMat     = Mat(new Color(0.14f, 0.14f, 0.16f), 0.55f, 0.55f);

        MeshInstance3D? firstStageMesh = null;

        foreach (var (part, localPos) in positions)
        {
            var definition = part.Definition;
            float y = YOf(localPos);
            float halfH = ToU(definition.LengthM * 0.5);
            float radius = ToU(definition.DiameterM * 0.5);

            switch (definition.Id)
            {
                case "newglenn_first_stage_tank":
                {
                    firstStageMesh = AddMesh("NGFirstStage",
                        new CylinderMesh
                        {
                            TopRadius = radius, BottomRadius = radius,
                            Height = halfH * 2f, RadialSegments = 56,
                            // Top butts the interstage at the same radius —
                            // suppress this cap (same coincident-cap fix as
                            // Falcon 9's first stage).
                            CapTop = false,
                        },
                        hullWhite, new Vector3(0, y, 0));
                    // Composite panel-line rings (not weld seams — New Glenn's
                    // airframe is carbon composite, not machined metal).
                    AddWeldRings("NGPanelLine", radius + 0.012f,
                        y - halfH + 1.6f, y + halfH - 1.8f, 7);
                    AddSurfaceBox("NGRaceway", angle: 0f, y: y,
                        height: halfH * 1.82f, width: 0.10f, depth: 0.16f,
                        mat: darkTrim, radius: radius + 0.012f);
                    AddNGStrakes(y + halfH * 0.30f, radius);
                    break;
                }
                case "newglenn_interstage":
                {
                    AddMesh("NGInterstage",
                        new CylinderMesh
                        {
                            TopRadius = radius * 0.90f, BottomRadius = radius,
                            Height = halfH * 2f, RadialSegments = 48,
                            CapTop = false,
                        },
                        interstageBlack, new Vector3(0, y, 0));
                    break;
                }
                case "newglenn_second_stage_tank":
                {
                    AddMesh("NGSecondStage",
                        new CylinderMesh
                        {
                            TopRadius = radius, BottomRadius = radius,
                            Height = halfH * 2f, RadialSegments = 48,
                        },
                        hullWhite, new Vector3(0, y, 0));
                    AddWeldRings("NGUpperPanelLine", radius + 0.012f,
                        y - halfH + 0.8f, y + halfH - 0.8f, 3);
                    break;
                }
                case "be4_cluster7_newglenn_2026":
                {
                    // Flared boattail around the 7-engine BE-4 cluster — New
                    // Glenn's aft section widens slightly toward the engines,
                    // unlike Falcon 9's flat octaweb disc.
                    AddMesh("NGBoattail",
                        new CylinderMesh
                        {
                            TopRadius = radius, BottomRadius = radius * 1.08f,
                            Height = halfH * 2f, RadialSegments = 48,
                            CapTop = false,
                        },
                        boattailMat, new Vector3(0, y, 0));
                    AddHullRing("NGBoattailSoot", radius * 1.085f,
                        y - halfH * 0.5f, halfH * 0.85f, sootMat);
                    break;
                }
                case "newglenn_fairing_7m":
                {
                    BuildNewGlennFairing(y, halfH * 2f, radius, fairingWhite, darkTrim);
                    break;
                }
                case "be3u_cluster2_newglenn_2026":
                {
                    AddMesh("NGSecondStageMount",
                        new CylinderMesh
                        {
                            TopRadius = radius, BottomRadius = radius * 0.92f,
                            Height = halfH * 2f, RadialSegments = 40,
                            CapTop = false,
                        },
                        boattailMat, new Vector3(0, y, 0));
                    break;
                }
                default:
                {
                    // Payload simulator and anything unanticipated.
                    AddMesh($"NG_{definition.Id}",
                        new CylinderMesh
                        {
                            TopRadius = radius, BottomRadius = radius,
                            Height = halfH * 2f, RadialSegments = 32,
                        },
                        darkTrim, new Vector3(0, y, 0));
                    break;
                }
            }
        }

        _hullMesh = firstStageMesh;
        Node3D fallbackNode = (Node3D?)_hullMesh ?? this;
        foreach (var part in vessel.Parts.Parts)
            _partNodes[part.InstanceId] = fallbackNode;

        // BE-4/BE-3U bells, positioned from the real engine-cluster JSON
        // mount data (1 centre + 6 ring BE-4s, 2 BE-3Us) — not an invented
        // layout.
        var catalog = GetEngineCatalog();
        if (catalog == null) return;
        // BE-4 (methalox, sea level) regen-cooled bells read as coppery
        // bronze in flight footage; BE-3U's much larger hydrolox vacuum
        // extension is a dull, unpolished silver-grey.
        var be4Mat  = Mat(new Color(0.52f, 0.34f, 0.22f), 0.60f, 0.42f);
        var be3uMat = Mat(new Color(0.72f, 0.73f, 0.75f), 0.50f, 0.55f);
        var beNubMat = Mat(new Color(0.28f, 0.29f, 0.30f), 0.80f, 0.44f);
        var plumeMounts = new List<PlumeSystem.EnginePlumeMount>();
        foreach (var enginePart in vessel.Parts.Parts.Where(p =>
                     p.HasEngineRuntime
                     && !string.IsNullOrWhiteSpace(p.Definition.EngineClusterId)))
        {
            if (!positions.TryGetValue(enginePart, out var partPosition)
                || !catalog.Clusters.TryGetValue(
                    enginePart.Definition.EngineClusterId, out var cluster))
                continue;

            bool vacuum = enginePart.Definition.Id == "be3u_cluster2_newglenn_2026";
            float exitRadius = enginePart.Definition.EngineCount > 1
                ? (float)System.Math.Clamp(
                    enginePart.Definition.DiameterM
                    / (2.0 * System.Math.Sqrt(enginePart.Definition.EngineCount)),
                    0.28, 0.85)
                : (float)System.Math.Clamp(
                    enginePart.Definition.DiameterM * 0.32, 0.35, 0.95);
            // BE-3U is hydrolox with a large expansion-ratio vacuum bell —
            // proportionally longer/wider than the BE-4's methalox sea-level bell.
            float throatRadius = vacuum ? exitRadius * 0.14f : exitRadius * 0.32f;
            float bellLen = vacuum ? exitRadius * 3.1f : exitRadius * 1.30f;
            float exitY = YOf(partPosition) - ToU(enginePart.Definition.LengthM * 0.5);

            int count = System.Math.Min(
                enginePart.EngineStates.Count, cluster.Engines.Count);
            for (int i = 0; i < count; i++)
            {
                var local = cluster.Engines[i].Position;
                var position = new Vector3(
                    ToU(partPosition.X + local.X),
                    exitY + ToU(local.Y),
                    ToU(partPosition.Z + local.Z));
                string id = enginePart.EngineStates[i].InstanceId;
                plumeMounts.Add(new PlumeSystem.EnginePlumeMount(
                    id, position, exitRadius / MetresPerUnit, vacuum));
                AddSimpleEngineBell(
                    $"BE_{id.Replace(':', '_')}", position,
                    exitRadius, throatRadius, bellLen,
                    vacuum ? be3uMat : be4Mat, beNubMat);
            }
        }

        if (plumeMounts.Count > 0)
        {
            _plumes = new PlumeSystem { Name = "EnginePlumes" };
            AddChild(_plumes);
            _plumes.SetupGenericCluster(plumeMounts);
        }
    }

    // Same tangent-ogive nose construction as BuildFalcon9Fairing, but no
    // barrel-diameter step from the booster (New Glenn is 7 m throughout),
    // so the ogive rises directly off the same radius as the second stage.
    private void BuildNewGlennFairing(
        float centerY, float totalHeight, float radius,
        Material hullMat, Material seamMat)
    {
        float bottom = centerY - totalHeight * 0.5f;
        float barrelH = totalHeight * 0.38f;
        float noseH   = totalHeight - barrelH;
        float barrelTop = bottom + barrelH;

        AddMesh("NGFairingBarrel",
            new CylinderMesh
            {
                TopRadius = radius, BottomRadius = radius,
                Height = barrelH, RadialSegments = 48,
                CapBottom = false,
            },
            hullMat, new Vector3(0, bottom + barrelH * 0.5f, 0));

        const int noseSeg = 14;
        float NoseR(float u) =>
            (float)VehicleVisualPhysics.TangentOgiveRadius(u, radius, noseH);
        for (int i = 0; i < noseSeg; i++)
        {
            float u0 = (float)i / noseSeg;
            float u1 = (float)(i + 1) / noseSeg;
            float rBot = NoseR(u0);
            float rTop = NoseR(u1);
            float segH = noseH / noseSeg;
            float yMid = barrelTop + (u0 + u1) * 0.5f * noseH;
            AddMesh($"NGFairingNose{i}",
                new CylinderMesh
                {
                    TopRadius = rTop, BottomRadius = rBot,
                    Height = segH * 1.05f, RadialSegments = 48,
                    CapTop = i == noseSeg - 1, CapBottom = false,
                },
                hullMat, new Vector3(0, yMid, 0));
        }

        AddHullRing("NGFairingRing", radius + 0.01f, barrelTop, 0.05f, seamMat);
        foreach (float angle in new[] { 0f, Mathf.Pi })
            AddSurfaceBox($"NGFairingSeam{(int)Mathf.RadToDeg(angle)}", angle, centerY,
                totalHeight * 0.98f, 0.02f, 0.08f, seamMat, radius + 0.012f);
    }

    // Fixed reentry strakes near the top of the first stage — flat vertical
    // blades, NOT a grid-fin lattice like Falcon 9/Starship (New Glenn's
    // published descent-control system is strake-based, not grid fins).
    private void AddNGStrakes(float y, float bodyRadius)
    {
        var strakeMat = Mat(new Color(0.30f, 0.30f, 0.33f), 0.60f, 0.50f);
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.Pi * 0.5f;
            float cos = Mathf.Cos(a);
            float sin = Mathf.Sin(a);
            var strake = new MeshInstance3D
            {
                Name = $"NGStrake{i}",
                Mesh = new BoxMesh { Size = new Vector3(0.05f, 1.6f, 0.55f) },
                Position = new Vector3((bodyRadius + 0.03f) * cos, y, (bodyRadius + 0.03f) * sin),
                RotationDegrees = new Vector3(0f, -Mathf.RadToDeg(a), 0f),
            };
            strake.SetSurfaceOverrideMaterial(0, strakeMat);
            AddChild(strake);
        }
    }

    // ── Per-frame visual updates ──────────────────────────────────────────

    public override void _Process(double delta)
    {
        // CameraController hides the exterior renderer during IVA. Visibility does
        // not pause Node3D processing, so avoid physics queries and material/particle
        // setters while the entire exterior is outside the active camera. The next
        // visible frame runs the normal cadence immediately (timers are not advanced
        // while hidden), keeping re-entry and cockpit exit visually synchronized.
        if (!Visible || TargetVessel == null) return;
        if (TargetVessel.DestructionCause == VesselDestructionCause.FlightTermination)
        { Visible = false; return; }

        _presentationSampleTimer -= System.Math.Max(0.0, delta);
        if (_presentationSampleTimer <= 0.0)
        {
            _presentationSampleTimer = PresentationSamplePeriodSeconds;
            RefreshPresentationSample();
        }

        var body = _cachedPresentationBody;
        double alt = _cachedPresentationAltitude;

        _engineVisualTimer -= System.Math.Max(0.0, delta);
        if (_engineVisualTimer <= 0.0)
        {
            _engineVisualTimer = EngineVisualPeriodSeconds;
            // Commanded throttle is not the same as delivered thrust during chill/spin/ignition
            // or after an engine-out. Keep the plume consistent with the physical engine
            // telemetry; the pad startup controller supplies the separate pre-chamber glow.
            TargetVessel.FillEngineReadoutsAtPressure(
                _engineReadoutScratch,
                _cachedPresentationPressureRatio * 101_325.0);
            ComputeDeliveredPlumeThrottles(
                _engineReadoutScratch,
                out float superHeavyThrottle,
                out float shipThrottle);
            float throttle = Mathf.Max(superHeavyThrottle, shipThrottle);
            _plumes?.Update(superHeavyThrottle, shipThrottle, alt,
                _cachedPresentationPressureRatio, _selectedShipEngines, delta, _shipReadoutScratch);
            ReportVisualPlumeTelemetry(superHeavyThrottle, shipThrottle);
            if (_usesGenericPlumes && _plumes != null)
            {
                _perEngineThrottle.Clear();
                foreach (var row in _engineReadoutScratch)
                    _perEngineThrottle[row.InstanceId] = row.Throttle;
                _plumes.UpdateGeneric(_perEngineThrottle, alt,
                    _cachedPresentationPressureRatio, delta);
            }
            UpdateVehicleLighting(throttle, alt);
        }

        UpdateFlaps();

        _landingGearMotionDelta += System.Math.Max(0.0, delta);
        _landingGearStateTimer -= System.Math.Max(0.0, delta);
        if (_landingGearStateTimer <= 0.0)
        {
            _landingGearStateTimer = SecondaryVisualPeriodSeconds;
            UpdateFrostBands(body);
            _landingGearDeployed = TargetVessel.Parts.Parts.Any(p =>
                p.Definition.Category == PartCategory.Landing && p.IsDeployed);
            foreach (var rig in _landingLegRigs)
            {
                rig.CompressionM = 0.0;
                var points = TargetVessel.LastSurfaceContact?.Points;
                if (points == null) continue;
                foreach (var point in points)
                {
                    if (point.Name.EndsWith($"-{rig.Index}", StringComparison.Ordinal))
                    {
                        rig.CompressionM = point.PenetrationM;
                        break;
                    }
                }
            }
        }
        AdvanceLandingGear(_landingGearMotionDelta);
        _landingGearMotionDelta = 0.0;
        _parachuteStateTimer -= System.Math.Max(0.0, delta);
        if (_parachuteStateTimer <= 0.0)
        {
            _parachuteStateTimer = SecondaryVisualPeriodSeconds;
            UpdateParachutes();
        }

        // Thermal presentation exists only on Starship heat-shield/steel materials.
        // Falcon 9, New Glenn and generic renderers have no thermal material targets;
        // avoid querying atmosphere, surface velocity and every part for a result that
        // cannot affect their visuals. This is presentation-only and leaves Vessel
        // thermal simulation untouched.
        if (_shipSteelMats.Count == 0 && _tileZoneMats.Count == 0) return;

        _thermalVisualTimer -= System.Math.Max(0.0, delta);
        if (_thermalVisualTimer > 0.0) return;
        _thermalVisualTimer = ThermalVisualPeriodSeconds;

        // Visible incandescence is a reentry phenomenon, not a generic "warm
        // skin" indicator. Gate it with the same physical observables as the
        // plasma system: descending radial velocity and meaningful convective flux.
        double heatFlux = 0.0;
        double radialSpeed = 0.0;
        if (body != null)
        {
            Vector3d up = (TargetVessel.Position - body.Position).Normalized;
            Vector3d surfaceVelocity = TargetVessel.GetSurfaceVelocity(body);
            radialSpeed = surfaceVelocity.Dot(up);
            heatFlux = TargetVessel.ComputeStagnationHeatFlux(
                body.GetAtmosphericDensity(TargetVessel.Position), TargetVessel.GetAirRelativeVelocity(body));
        }
        double hottestSkin = 290.0;
        double hottestThermalRatio = 0.0;
        foreach (var part in TargetVessel.Parts.Parts)
        {
            if (part.SkinTemperature > hottestSkin) hottestSkin = part.SkinTemperature;
            if (double.IsFinite(part.ThermalRatio))
                hottestThermalRatio = System.Math.Max(hottestThermalRatio, part.ThermalRatio);
        }
        float glow = (float)VehicleVisualPhysics.ReentryGlow(radialSpeed, heatFlux, hottestSkin);

        // Some deterministic EDL profiles expose a high structural heat ratio before the
        // simplified skin-temperature integrator has risen to its photographic value. Keep
        // the physically-gated reentry read visible in that interval: this is an emissive
        // presentation floor, not a change to thermal damage or survival physics.
        if (VehicleVisualPhysics.IsVisibleReentryHeating(radialSpeed, heatFlux))
        {
            float ratioGlow = Mathf.Clamp(
                (float)((hottestThermalRatio - 0.15) / 0.85), 0f, 1f);
            glow = Mathf.Max(glow, ratioGlow * 0.28f);
        }

        if (!float.IsNaN(_lastGlow) && Mathf.Abs(glow - _lastGlow) < 0.001f)
        {
            UpdateTileCharring(body);
            return;
        }
        _lastGlow = glow;

        // Bare leeward steel only catches a faint reflected plasma glow. Keep it
        // subordinate to the TPS/plasma effects, but make the flux-driven cue
        // readable at peak heating when the hull is silhouetted against space.
        // The scale is intentionally bounded: it is a presentation cue, not a
        // second thermal solver or a substitute for the plasma controller.
        foreach (var steelMat in _shipSteelMats)
            steelMat.SetShaderParameter("emit_strength", glow * glow * 0.28f);
        foreach (var mats in _tileZoneMats.Values)
        foreach (var tileMat in mats)
        {
            tileMat.SetShaderParameter("emit_strength", glow * 0.65f);
            tileMat.SetShaderParameter("rim_strength", 0.035f + glow * 0.04f);
        }

        UpdateTileCharring(body);
    }

    // VesselRenderer is presentation-only. Body selection, altitude and ambient pressure
    // are sampled once at the secondary-visual cadence and reused by plumes, flaps and
    // thermal materials. Universe.Tick and all gameplay consumers retain their own live
    // physics queries; this cache only bounds redundant renderer-side reads.
    private void BuildEngineVisualGroups(Vessel vessel)
    {
        _superHeavyEngineIds.Clear();
        _shipEngineIds.Clear();
        foreach (var part in vessel.Parts.Parts)
        {
            if (part.Definition.Category != PartCategory.Engine)
                continue;

            bool isSuperHeavy = part.Definition.IsStarshipFamily
                && part.Definition.HasVehicleRole("booster");
            bool isShip = part.Definition.IsStarshipFamily
                && part.Definition.HasVehicleRole("ship_engines");
            if (!isSuperHeavy && !isShip)
                continue;

            var destination = isSuperHeavy ? _superHeavyEngineIds : _shipEngineIds;
            if (!part.HasEngineRuntime)
            {
                destination.Add(part.InstanceId);
                continue;
            }

            foreach (var state in part.EngineStates)
                destination.Add(state.InstanceId);
        }
    }

    private void ComputeDeliveredPlumeThrottles(
        IReadOnlyList<EngineReadout> readouts,
        out float superHeavyThrottle,
        out float shipThrottle)
    {
        int superHeavyCount = 0;
        int shipCount = 0;
        int knownCount = 0;
        _superHeavyReadoutScratch.Clear();
        _shipReadoutScratch.Clear();
        for (int i = 0; i < readouts.Count; i++)
        {
            var readout = readouts[i];
            if (_superHeavyEngineIds.Contains(readout.InstanceId))
            {
                superHeavyCount++;
                _superHeavyReadoutScratch.Add(readout);
                knownCount++;
            }
            else if (_shipEngineIds.Contains(readout.InstanceId))
            {
                shipCount++;
                _shipReadoutScratch.Add(readout);
                knownCount++;
            }
        }

        // A custom/static engine without a runtime instance can still arrive through the
        // compatibility readout API. Preserve the old single-cluster behavior as a safe
        // fallback, but never use it when a mixed Starship stack has role-tagged rows.
        if (knownCount == 0)
        {
            float aggregate = (float)EngineHudPresentation.DeliveredThrottle(readouts);
            superHeavyThrottle = _hasSuperHeavy ? aggregate : 0f;
            shipThrottle = _hasSuperHeavy ? 0f : aggregate;
            return;
        }

        superHeavyThrottle = superHeavyCount > 0
            ? (float)EngineHudPresentation.DeliveredThrottle(_superHeavyReadoutScratch)
            : 0f;
        shipThrottle = shipCount > 0
            ? (float)EngineHudPresentation.DeliveredThrottle(_shipReadoutScratch)
            : 0f;
    }

    private void ReportVisualPlumeTelemetry(float superHeavyThrottle, float shipThrottle)
    {
        if (TargetVessel == null)
            return;

        bool overlap = TargetVessel.IsHotStageOverlapping;
        if (_lastVisualHotStage == overlap
            && !float.IsNaN(_lastVisualSuperHeavyThrottle)
            && Mathf.Abs(superHeavyThrottle - _lastVisualSuperHeavyThrottle) < 0.03f
            && Mathf.Abs(shipThrottle - _lastVisualShipThrottle) < 0.03f)
            return;

        _lastVisualHotStage = overlap;
        _lastVisualSuperHeavyThrottle = superHeavyThrottle;
        _lastVisualShipThrottle = shipThrottle;
        GD.Print($"VISUAL_PLUME overlap={overlap} shDelivered={superHeavyThrottle:F3} "
            + $"shipDelivered={shipThrottle:F3} shUnits={_hasSuperHeavy}");
    }

    private void RefreshPresentationSample()
    {
        if (TargetVessel == null)
        {
            _cachedPresentationBody = null;
            _cachedPresentationAltitude = 0.0;
            _cachedPresentationPressureRatio = 0.0;
            return;
        }

        var universe = SimulationBridge.Instance?.Universe;
        var body = universe?.GetDominantBody(TargetVessel.Position);
        _cachedPresentationBody = body;
        _cachedPresentationAltitude = body != null
            ? TargetVessel.GetAltitude(body)
            : 0.0;
        if (body?.Atmosphere == null)
        {
            _cachedPresentationPressureRatio = 0.0;
            return;
        }

        // Plume expansion is dimensionless p/p0. Earth happened to work with the old
        // 101325 Pa constant, but it made Mars look vacuum-like and Venus look like a
        // lightly pressurized Earth. Resolve p0 from the same atmosphere model that owns
        // the physical pressure query; this is presentation-only and does not alter thrust.
        double seaLevelPressure = body.Atmosphere.GetPressure(0.0);
        double ambientPressure = TargetVessel.GetAmbientPressure(body);
        _cachedPresentationPressureRatio = seaLevelPressure > 1e-9
            ? System.Math.Clamp(ambientPressure / seaLevelPressure, 0.0, 1.0)
            : 0.0;
    }

    // ── Heat-shield tile charring ─────────────────────────────────────────
    // Each tile zone chars from its owning part (command → nose/fwd flaps, tank →
    // belly/aft flaps) and scales with attitude misalignment via WindwardFactor.
    private void UpdateTileCharring(CelestialBody? body)
    {
        if (_tileZoneMats.Count == 0 || TargetVessel == null) return;

        double cmdDamage = 0.0, cmdTemp = 0.0;
        double tankDamage = 0.0, tankTemp = 0.0;
        foreach (var part in TargetVessel.Parts.Parts)
        {
            switch (part.Definition.VehicleRole)
            {
                case "command" when part.Definition.IsStarshipFamily:
                    if (part.ThermalDamage   > cmdDamage) cmdDamage = part.ThermalDamage;
                    if (part.SkinTemperature > cmdTemp)   cmdTemp   = part.SkinTemperature;
                    break;
                case "tank" when part.Definition.IsStarshipFamily:
                    if (part.ThermalDamage   > tankDamage) tankDamage = part.ThermalDamage;
                    if (part.SkinTemperature > tankTemp)   tankTemp   = part.SkinTemperature;
                    break;
            }
        }

        float align = 1f;
        if (body != null)
        {
            var surfVel = TargetVessel.GetAirRelativeVelocity(body);
            if (surfVel.Magnitude > 1e-6)
            {
                Vector3d flowLocal = TargetVessel.Orientation.Inverse().Rotate(surfVel);
                align = (float)ThermalModel.WindwardFactor(flowLocal);
            }
        }
        float misalign = 1f - align;

        CharZone(TileCharZone.Belly,   tankDamage, tankTemp, Mathf.Lerp(1.35f, 0.80f, align));
        CharZone(TileCharZone.Nose,    cmdDamage,  cmdTemp,  0.30f + 0.85f * misalign);
        CharZone(TileCharZone.FwdFlap, cmdDamage,  cmdTemp,  0.40f + 0.90f * misalign);
        CharZone(TileCharZone.AftFlap, tankDamage, tankTemp, 0.35f + 0.80f * misalign);
    }

    private void CharZone(TileCharZone zone, double rawDamage, double peakTemp, float dmgScale)
    {
        if (!_tileZoneMats.TryGetValue(zone, out var mats) || mats.Count == 0) return;

        float dmg = (float)System.Math.Clamp(rawDamage * dmgScale, 0.0, 1.0);
        float ember = (float)System.Math.Clamp((peakTemp - 1100.0) / 900.0, 0.0, 1.0);
        bool glow = ember > 0.02f;

        var scorch = new Color(0.085f, 0.050f, 0.038f);
        Color albedo = TileBaseColor.Lerp(scorch, dmg);

        foreach (var mat in mats)
        {
            mat.SetShaderParameter("albedo_color", albedo);
            mat.SetShaderParameter("roughness_val", Mathf.Lerp(0.92f, 0.99f, dmg));
            mat.SetShaderParameter("char_amt", dmg);
            if (glow)
            {
                float e = ember * (0.35f + 0.65f * dmg);
                mat.SetShaderParameter("emit_strength", e * 1.6f);
            }
            else
            {
                mat.SetShaderParameter("emit_strength", 0.0f);
            }
        }
    }

    private void AddStarshipLandingGear(float skirtDatumY)
    {
        var strutMat = Mat(new Color(0.32f, 0.34f, 0.36f), 0.90f, 0.30f);
        var footMat = Mat(new Color(0.18f, 0.19f, 0.20f), 0.82f, 0.48f);
        const int count = 6;
        const float physicalRingM = 4.20f;
        const float physicalLengthM = 7.50f;
        float ring = physicalRingM / MetresPerUnit;
        // The feet reach the simulated contact points, which are measured from the vessel datum.
        float length = physicalLengthM / MetresPerUnit + (_hasSuperHeavy ? 0f : skirtDatumY);

        for (int i = 0; i < count; i++)
        {
            float angle = i * Mathf.Tau / count;
            var root = new Node3D
            {
                Name = $"LandingLeg{i}",
                Position = new Vector3(ring * Mathf.Cos(angle), skirtDatumY, ring * Mathf.Sin(angle)),
            };
            AddChild(root);

            var strut = new MeshInstance3D
            {
                Name = "Strut",
                Mesh = new CylinderMesh
                {
                    TopRadius = 0.075f,
                    BottomRadius = 0.105f,
                    Height = length,
                    RadialSegments = 18,
                },
                Position = new Vector3(0f, -length * 0.5f, 0f),
            };
            strut.SetSurfaceOverrideMaterial(0, strutMat);
            root.AddChild(strut);

            var foot = new MeshInstance3D
            {
                Name = "Footpad",
                Mesh = new CylinderMesh
                {
                    TopRadius = 0.35f / MetresPerUnit,
                    BottomRadius = 0.42f / MetresPerUnit,
                    Height = 0.10f,
                    RadialSegments = 24,
                },
                Position = new Vector3(0f, -length, 0f),
            };
            foot.SetSurfaceOverrideMaterial(0, footMat);
            root.AddChild(foot);
            _landingLegRigs.Add(new LandingLegRig
            {
                Root = root,
                Strut = strut,
                Foot = foot,
                Index = i,
                FullLength = length,
            });
        }
    }

    private void AdvanceLandingGear(double delta)
    {
        if (TargetVessel == null || _landingLegRigs.Count == 0) return;
        _landingGearDeployment = Mathf.MoveToward(
            _landingGearDeployment, _landingGearDeployed ? 1f : 0f, (float)delta * 1.5f);

        foreach (var rig in _landingLegRigs)
        {
            float compression = (float)(rig.CompressionM / MetresPerUnit);
            float visibleLength = Mathf.Max(0.08f,
                rig.FullLength * _landingGearDeployment - compression);
            bool visible = _landingGearDeployment > 0.01f;
            if (Mathf.Abs(visibleLength - rig.LastVisibleLength) < 0.0005f
                && rig.Root.Visible == visible)
                continue;
            rig.LastVisibleLength = visibleLength;
            rig.Root.Visible = visible;
            rig.Strut.Scale = new Vector3(1f, visibleLength / rig.FullLength, 1f);
            rig.Strut.Position = new Vector3(0f, -visibleLength * 0.5f, 0f);
            rig.Foot.Position = new Vector3(0f, -visibleLength, 0f);
        }
    }

    private void AttachVehicleLights(float engineY, bool superHeavy)
    {
        _vehicleLightsSuperHeavy = superHeavy;
        _engineBayLight?.QueueFree();
        _engineRimLight?.QueueFree();
        _skyFillLight?.QueueFree();

        float skirtY = engineY + (superHeavy ? 1.8f : 1.15f);
        float midY = superHeavy ? M(Booster.TopM) * 0.45f : engineY + 8.0f;

        _engineBayLight = new OmniLight3D
        {
            Name = "EngineBayBounce",
            Position = new Vector3(0f, skirtY, 0f),
            LightColor = new Color(1.0f, 0.62f, 0.32f),
            LightEnergy = 0f,
            OmniRange = superHeavy ? 24f : 12f,
            OmniAttenuation = 0.85f,
            LightSpecular = 0.55f,
            ShadowEnabled = false,
            Visible = false,
        };
        AddChild(_engineBayLight);

        _engineRimLight = new OmniLight3D
        {
            Name = "EngineClusterRim",
            Position = new Vector3(0f, engineY - 0.85f, 0f),
            LightColor = new Color(0.72f, 0.88f, 1.0f),
            LightEnergy = 0f,
            OmniRange = superHeavy ? 16f : 8f,
            OmniAttenuation = 1.05f,
            LightSpecular = 0.70f,
            ShadowEnabled = false,
            Visible = false,
        };
        AddChild(_engineRimLight);

        _skyFillLight = new OmniLight3D
        {
            Name = "VehicleSkyFill",
            Position = new Vector3(0f, midY, 0f),
            LightColor = new Color(0.55f, 0.72f, 1.0f),
            LightEnergy = 4.8f,
            OmniRange = superHeavy ? 56f : 32f,
            OmniAttenuation = 1.15f,
            LightSpecular = 0.15f,
            ShadowEnabled = false,
        };
        AddChild(_skyFillLight);
    }

    // Cached key light: a recursive tree search per frame is O(scene size).
    private DirectionalLight3D? _keyLight;

    private void UpdateVehicleLighting(float throttle, double altitudeM)
    {
        float t = Mathf.Clamp(throttle, 0f, 1f);
        float space = Mathf.Clamp(((float)altitudeM - 70_000f) / 50_000f, 0f, 1f);
        float fill = Mathf.Lerp(0.028f, 0.042f, space);
        float rim = Mathf.Lerp(0.28f, 0.10f, space);
        float bounce = Mathf.Lerp(0.92f, 0.55f, space);
        Vector3 sunDir = new Vector3(0.35f, 0.78f, 0.25f);
        if (_keyLight == null || !IsInstanceValid(_keyLight))
            _keyLight = GetTree().Root.FindChild("DirectionalLight3D", true, false) as DirectionalLight3D;
        var key = _keyLight;
        if (key != null)
            sunDir = -key.GlobalTransform.Basis.Z.Normalized();
        foreach (var mat in _steelMats)
        {
            mat.SetShaderParameter("fill_strength", fill);
            mat.SetShaderParameter("rim_strength", rim);
            mat.SetShaderParameter("sky_bounce", bounce);
        }
        foreach (var list in _tileZoneMats.Values)
        {
            foreach (var tile in list)
            {
                tile.SetShaderParameter("sky_bounce", Mathf.Lerp(1.15f, 0.45f, space));
                tile.SetShaderParameter("sun_dir", sunDir);
            }
        }

        bool firing = t > 0.02f;
        if (_engineBayLight != null)
        {
            _engineBayLight.Visible = firing;
        _engineBayLight.LightEnergy = firing
                ? (_vehicleLightsSuperHeavy ? 18f + 42f * t : 7f + 16f * t)
                    * (1f - space * 0.35f)
                : 0f;
        }
        if (_engineRimLight != null)
        {
            _engineRimLight.Visible = firing;
            _engineRimLight.LightEnergy = firing
                ? (_vehicleLightsSuperHeavy ? 10f + 22f * t : 4f + 9f * t)
                    * (1f - space * 0.25f)
                : 0f;
        }
        if (_skyFillLight != null)
            _skyFillLight.LightEnergy = Mathf.Lerp(4.8f, 1.1f, space);

        if (_bellMat != null)
        {
            _bellMat.EmissionEnabled = firing;
            _bellMat.Emission = new Color(1.0f, 0.42f, 0.12f);
            _bellMat.EmissionEnergyMultiplier = t * 0.65f;
        }
        if (_throatMat != null)
        {
            _throatMat.EmissionEnabled = firing;
            _throatMat.Emission = new Color(1.0f, 0.72f, 0.35f);
            _throatMat.EmissionEnergyMultiplier = t * 2.4f;
        }
        if (_bellLipMat != null)
        {
            _bellLipMat.EmissionEnabled = firing;
            _bellLipMat.Emission = new Color(1.0f, 0.85f, 0.55f);
            _bellLipMat.EmissionEnergyMultiplier = t * 0.85f;
        }
    }

    private void RegisterTileMat(TileCharZone zone, ShaderMaterial mat)
    {
        if (!_tileZoneMats.TryGetValue(zone, out var list))
        {
            list = new List<ShaderMaterial>();
            _tileZoneMats[zone] = list;
        }
        list.Add(mat);
    }

    // ── Generic vessel fallback ───────────────────────────────────────────

    private void BuildGenericVessel(Vessel vessel)
    {
        _usesGenericPlumes = true;
        var positions = vessel.Parts.ComputePartLocalPositions();
        double minimumY = positions.Count == 0
            ? 0.0
            : positions.Min(pair =>
                pair.Value.Y - pair.Key.Definition.LengthM * 0.5);
        double datumShiftY = -minimumY;
        foreach (var (part, localPos) in positions)
        {
            var (hasAbove, hasBelow) = GetStackNeighborCaps(vessel, part, positions);
            var node = CreateGenericPartNode(part, hasAbove, hasBelow);
            node.Position = new Vector3(
                (float)(localPos.X / MetresPerUnit),
                (float)((localPos.Y + datumShiftY) / MetresPerUnit),
                (float)(localPos.Z / MetresPerUnit));
            AddChild(node);
            _partNodes[part.InstanceId] = node;
        }

        var catalog = GetEngineCatalog();
        if (catalog == null) return;
        var plumeMounts = new List<PlumeSystem.EnginePlumeMount>();
        foreach (var enginePart in vessel.Parts.Parts.Where(p =>
                     p.HasEngineRuntime
                     && !string.IsNullOrWhiteSpace(p.Definition.EngineClusterId)))
        {
            if (!positions.TryGetValue(enginePart, out var partPosition)
                || !catalog.Clusters.TryGetValue(
                    enginePart.Definition.EngineClusterId, out var cluster))
                continue;

            int count = System.Math.Min(
                enginePart.EngineStates.Count, cluster.Engines.Count);
            float exitRadius = enginePart.Definition.EngineCount > 1
                ? (float)System.Math.Clamp(
                    enginePart.Definition.DiameterM
                    / (2.0 * System.Math.Sqrt(enginePart.Definition.EngineCount)),
                    0.22,
                    0.62)
                : (float)System.Math.Clamp(
                    enginePart.Definition.DiameterM * 0.32, 0.35, 0.95);
            bool vacuum = enginePart.Definition.IspVac
                - enginePart.Definition.IspSL > 60.0;
            double exitY = partPosition.Y - enginePart.Definition.LengthM * 0.5;
            for (int i = 0; i < count; i++)
            {
                var local = cluster.Engines[i].Position;
                var position = new Vector3(
                    (float)((partPosition.X + local.X) / MetresPerUnit),
                    (float)((exitY + local.Y + datumShiftY) / MetresPerUnit),
                    (float)((partPosition.Z + local.Z) / MetresPerUnit));
                string id = enginePart.EngineStates[i].InstanceId;
                plumeMounts.Add(new PlumeSystem.EnginePlumeMount(
                    id, position, exitRadius / MetresPerUnit, vacuum));
                if (!TryAddHistoricalEngineBell(id, position, cluster.EngineModelId))
                    AddGenericEngineBell(
                        id, position, exitRadius / MetresPerUnit, vacuum);
            }
        }

        if (plumeMounts.Count > 0)
        {
            _plumes = new PlumeSystem { Name = "EnginePlumes" };
            AddChild(_plumes);
            _plumes.SetupGenericCluster(plumeMounts);
        }
    }

    // Coincident-cap seam fix: a part butting against a same-radius neighbour
    // (parent or child, connected through the same stack-node joint system used
    // to position every node) must not draw a flat end-cap disc on that face —
    // two independent opposite-facing caps sharing the exact same world-space
    // plane z-fight and read as a bright angle-dependent seam line. Only a face
    // with no neighbour (a genuinely exposed end: the stack's very top or the
    // engine end at the very bottom) keeps its cap.
    // Fix del seam de tapas coincidentes: si una pieza empalma con un vecino del
    // mismo radio no dibujamos la tapa de esa cara (si no, dos discos opuestos
    // en el mismo plano generan z-fighting = línea blanca según el ángulo).
    private static (bool hasAbove, bool hasBelow) GetStackNeighborCaps(
        Vessel vessel, Part part, Dictionary<Part, Vector3d> positions)
    {
        bool hasAbove = false, hasBelow = false;
        if (!positions.TryGetValue(part, out var partPos)) return (false, false);

        var parentJoint = vessel.Parts.Joints.FirstOrDefault(j => j.Child == part);
        if (parentJoint != null && positions.TryGetValue(parentJoint.Parent, out var parentPos))
        {
            if (parentPos.Y > partPos.Y) hasAbove = true;
            else if (parentPos.Y < partPos.Y) hasBelow = true;
        }
        foreach (var child in vessel.Parts.GetChildren(part))
        {
            if (!positions.TryGetValue(child, out var childPos)) continue;
            if (childPos.Y > partPos.Y) hasAbove = true;
            else if (childPos.Y < partPos.Y) hasBelow = true;
        }
        return (hasAbove, hasBelow);
    }

    private void AddGenericEngineBell(
        string instanceId,
        Vector3 exitPosition,
        float exitRadius,
        bool vacuum)
    {
        var material = Mat(new Color(0.20f, 0.19f, 0.18f), 0.91f, 0.32f);
        float length = vacuum ? exitRadius * 2.4f : exitRadius * 1.65f;
        AddMesh(
            $"Bell_{instanceId.Replace(':', '_')}",
            new CylinderMesh
            {
                TopRadius = exitRadius * 0.42f,
                BottomRadius = exitRadius,
                Height = length,
                RadialSegments = 28,
                CapTop = false,
                CapBottom = false,
            },
            material,
            exitPosition + Vector3.Up * (length * 0.5f));
    }

    private static EngineDefinitionCatalog? GetEngineCatalog()
    {
        if (_engineCatalogLoadAttempted) return _engineCatalog;
        _engineCatalogLoadAttempted = true;
        try
        {
            string data = GameDataPath.Resolve();
            var provenance = DataProvenanceRegistry.LoadFromDirectory(
                System.IO.Path.Combine(data, "provenance"));
            _engineCatalog = EngineDefinitionCatalog.Load(
                System.IO.Path.Combine(data, "engines"),
                System.IO.Path.Combine(data, "engine_clusters"),
                provenance);
        }
        catch (System.Exception error)
        {
            GD.PushWarning($"Engine visual catalog unavailable: {error.Message}");
        }
        return _engineCatalog;
    }

    private Node3D CreateGenericPartNode(
        Part part, bool hasNeighborAbove = false, bool hasNeighborBelow = false)
    {
        var definition = part.Definition;
        if (definition.VehicleFamily.Equals("starlink", StringComparison.OrdinalIgnoreCase)
            && definition.HasVehicleRole("payload"))
            return CreateEstimatedStarlinkPayloadNode(definition);

        if (TryCreateHistoricalPartNode(
                part, hasNeighborAbove, hasNeighborBelow, out var historical))
            return historical;
        var node = new MeshInstance3D { Name = definition.Name.Replace(" ", "_") };
        float diameter = (float)System.Math.Max(
            0.2 / MetresPerUnit, definition.DiameterM / MetresPerUnit);
        float radius = diameter * 0.5f;
        float length = (float)System.Math.Max(
            0.2 / MetresPerUnit, definition.LengthM / MetresPerUnit);
        Mesh mesh = definition.Category switch
        {
            PartCategory.Engine => new CylinderMesh
            {
                TopRadius = radius * 0.55f,
                BottomRadius = radius,
                Height = length,
                RadialSegments = 32,
                CapTop = !hasNeighborAbove,
                CapBottom = !hasNeighborBelow,
            },
            PartCategory.Fairing => new CapsuleMesh
            {
                Radius = radius,
                Height = System.Math.Max(length, diameter),
                RadialSegments = 32,
                Rings = 12,
            },
            PartCategory.Command => new CapsuleMesh
            {
                Radius = System.Math.Min(radius, length * 0.5f),
                Height = System.Math.Max(length, diameter),
                RadialSegments = 32,
                Rings = 10,
            },
            _ => new CylinderMesh
            {
                TopRadius = radius,
                BottomRadius = radius,
                Height = length,
                RadialSegments = 32,
                CapTop = !hasNeighborAbove,
                CapBottom = !hasNeighborBelow,
            },
        };
        node.Mesh = mesh;
        node.SetSurfaceOverrideMaterial(0, new StandardMaterial3D
            { AlbedoColor = GetCategoryColor(definition.Category), Roughness = 0.48f });
        return node;
    }

    private static Node3D CreateEstimatedStarlinkPayloadNode(PartDefinition definition)
    {
        // The declared dimensions are an estimated equivalent disk, not recovered
        // flight geometry. Render a flat-pack silhouette whose diagonal stays inside
        // that envelope; this is presentation-only and does not imply deployed arrays.
        float envelope = (float)System.Math.Max(
            0.2 / MetresPerUnit, definition.DiameterM / MetresPerUnit);
        float length = envelope * 0.81f;
        float width = envelope * 0.58f;
        float thickness = (float)System.Math.Max(
            0.08 / MetresPerUnit, definition.LengthM / MetresPerUnit);
        var node = new MeshInstance3D
        {
            Name = "StarlinkV3_EstimatedFlatPack",
            Mesh = new BoxMesh
            {
                Size = new Vector3(length, thickness, width),
            },
        };
        node.SetSurfaceOverrideMaterial(0, new StandardMaterial3D
        {
            AlbedoColor = new Color(0.62f, 0.64f, 0.66f),
            Metallic = 0.16f,
            Roughness = 0.72f,
        });

        var faceMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.39f, 0.43f, 0.47f),
            Metallic = 0.18f,
            Roughness = 0.72f,
        };
        for (int panel = 0; panel < 2; panel++)
        {
            float panelLength = length * 0.465f;
            var face = new MeshInstance3D
            {
                Name = $"EstimatedPackedFace{panel + 1}",
                Mesh = new BoxMesh
                {
                    Size = new Vector3(panelLength, thickness * 0.10f, width * 0.90f),
                },
                Position = new Vector3(
                    (panel == 0 ? -1f : 1f) * length * 0.255f,
                    thickness * 0.55f,
                    0f),
            };
            face.SetSurfaceOverrideMaterial(0, faceMaterial);
            node.AddChild(face);
        }

        var centerBus = new MeshInstance3D
        {
            Name = "EstimatedPayloadCenterBus",
            Mesh = new BoxMesh
            {
                Size = new Vector3(length * 0.18f, thickness * 0.18f, width * 0.42f),
            },
            Position = new Vector3(0f, thickness * 0.59f, 0f),
        };
        centerBus.SetSurfaceOverrideMaterial(0, new StandardMaterial3D
        {
            AlbedoColor = new Color(0.72f, 0.73f, 0.71f),
            Metallic = 0.34f,
            Roughness = 0.58f,
        });
        node.AddChild(centerBus);
        return node;
    }

    private void UpdateParachutes()
    {
        if (TargetVessel == null || _parachuteVisuals.Count == 0) return;
        foreach (var part in TargetVessel.Parts.Parts)
        {
            if (!_parachuteVisuals.TryGetValue(part.InstanceId, out var canopy))
                continue;
            canopy.Visible = part.IsDeployed;
        }
    }

    private static Color GetCategoryColor(PartCategory cat) => cat switch
    {
        PartCategory.Command   => new Color(0.9f, 0.9f, 0.9f),
        PartCategory.Engine    => new Color(0.6f, 0.6f, 0.65f),
        PartCategory.FuelTank  => new Color(0.8f, 0.85f, 0.9f),
        PartCategory.Decoupler => new Color(1f, 0.8f, 0.2f),
        PartCategory.Fairing   => new Color(0.94f, 0.94f, 0.92f),
        _                      => new Color(0.7f, 0.7f, 0.7f),
    };

    // ── Helpers ───────────────────────────────────────────────────────────

    // Bare 304L stainless: high metallic, low-ish roughness, full environment
    // reflection with a faint specular tint. Used for small steel details that
    // don't need the procedural weld/soot banding of the main hull.
    private static StandardMaterial3D Mat(Color albedo, float metallic, float roughness)
        => new()
        {
            AlbedoColor      = albedo,
            Metallic         = metallic > 0.45f ? Mathf.Min(metallic, 0.62f) : metallic,
            MetallicSpecular = 0.55f,
            Roughness        = roughness,
            RimEnabled       = false,
            // Bounded fill only (same order as steel.gdshader's fill_strength): metal in
            // space must not glow. The previous 2.2x blue-tinted emission lit the aft skirt
            // and weld rings like neon tubes.
            EmissionEnabled  = metallic > 0.45f,
            Emission         = albedo,
            EmissionEnergyMultiplier = metallic > 0.45f ? 0.05f : 0f,
        };

    // The procedural stainless-steel shader, loaded once and shared.
    private static Shader? _steelShader;
    private static Shader SteelShader =>
        _steelShader ??= GD.Load<Shader>("res://assets/shaders/steel.gdshader");

    // A continuous PBR stainless-steel material driven by steel.gdshader. Gives
    // weld-ring banding, brushed anisotropy, and an optional soot/heat gradient
    // near the engines (soot fades in below `sootTop` down to `sootBot`, in the
    // SAME local space as the mesh that uses it). Pass sootTop<=sootBot to disable.
    private ShaderMaterial SteelMat(
        Color tint, float metallic = 0.58f, float roughness = 0.28f,
        float weldSpacing = 1.6f, float weldDepth = 0.08f,
        float sootBot = -1000f, float sootTop = -1000f)
    {
        var m = new ShaderMaterial { Shader = SteelShader };
        m.SetShaderParameter("base_tint",    tint);
        m.SetShaderParameter("metallic_val", metallic);
        m.SetShaderParameter("rough_val",    roughness);
        m.SetShaderParameter("spec_val",     0.62f);
        m.SetShaderParameter("weld_spacing", weldSpacing);
        m.SetShaderParameter("weld_depth",   weldDepth);
        m.SetShaderParameter("brush_amt",    0.06f);
        m.SetShaderParameter("soot_y0",      sootTop);   // clean above
        m.SetShaderParameter("soot_y1",      sootBot);   // sooty toward engine
        m.SetShaderParameter("soot_color",   new Color(0.16f, 0.15f, 0.15f));
        m.SetShaderParameter("fill_strength", 0.038f);
        m.SetShaderParameter("rim_color",    new Color(0.55f, 0.72f, 1.0f));
        m.SetShaderParameter("rim_strength", 0.18f);
        m.SetShaderParameter("sky_bounce",   0.92f);
        m.SetShaderParameter("emit_strength", 0.0f);
        _steelMats.Add(m);
        return m;
    }

    // Black hexagonal heat-shield tiles: dark, matte, dielectric (non-metal),
    // with a touch of micro-specular so panel edges still catch light.
    private static Shader? _tileShader;
    private static Shader TileShader =>
        _tileShader ??= GD.Load<Shader>("res://assets/shaders/heat_tile.gdshader");

    /// <summary>
    /// Real hexagonal TPS (~0.36 m tiles) laid out in metres on the mesh: cylindrical arc
    /// length for hull and nose, the local XY plane for flap blades (<paramref name="planar"/>).
    /// <paramref name="tileScale"/> is kept for the legacy UV path of the shader.
    /// </summary>
    private static ShaderMaterial TileMat(float rimStrength = 0.06f, float tileScale = 11.0f, bool planar = false)
    {
        var m = new ShaderMaterial { Shader = TileShader };
        m.SetShaderParameter("tile_pitch", 0.36f / MetresPerUnit);
        m.SetShaderParameter("tile_mapping", planar ? 1 : 0);
        m.SetShaderParameter("albedo_color", TileBaseColor);
        m.SetShaderParameter("roughness_val", 0.93f);
        m.SetShaderParameter("hex_scale", tileScale);
        m.SetShaderParameter("gap_width", 0.055f);
        m.SetShaderParameter("char_amt", 0.0f);
        m.SetShaderParameter("rim_strength", rimStrength);
        m.SetShaderParameter("sky_bounce", 1.0f);
        m.SetShaderParameter("emit_strength", 0.0f);
        return m;
    }

    private MeshInstance3D AddMesh(string name, Mesh mesh, Material mat, Vector3 pos)
    {
        var node = new MeshInstance3D
        {
            Name = name,
            Mesh = mesh,
            Position = pos,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        node.SetSurfaceOverrideMaterial(0, mat);
        AddChild(node);
        return node;
    }

    private static ArrayMesh BuildGridFinPlateMesh(float rootChord, float tipChord, float height, float thickness)
    {
        float y0 = -height * 0.5f;
        float y1 =  height * 0.5f;
        float r0 = rootChord * 0.5f;
        float r1 = tipChord * 0.5f;
        float z0 = -thickness * 0.5f;
        float z1 =  thickness * 0.5f;

        var verts = new Vector3[]
        {
            new(-r0, y0, z0), new( r0, y0, z0), new( r1, y1, z0), new(-r1, y1, z0),
            new(-r0, y0, z1), new( r0, y0, z1), new( r1, y1, z1), new(-r1, y1, z1),
        };

        int[] idx =
        {
            0, 1, 2, 0, 2, 3, // front
            5, 4, 7, 5, 7, 6, // back
            4, 0, 3, 4, 3, 7, // left edge
            1, 5, 6, 1, 6, 2, // right edge
            3, 2, 6, 3, 6, 7, // top
            4, 5, 1, 4, 1, 0, // bottom
        };

        var arr = new Godot.Collections.Array();
        arr.Resize((int)Mesh.ArrayType.Max);
        arr[(int)Mesh.ArrayType.Vertex] = verts;
        arr[(int)Mesh.ArrayType.Index] = idx;

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
        return mesh;
    }

    // Shared material for thin darker weld/panel lines so the steel reads as
    // a real, built vehicle made of stacked, welded rings.
    private StandardMaterial3D? _weldMat;
    private StandardMaterial3D WeldMat =>
        _weldMat ??= Mat(new Color(0.36f, 0.36f, 0.39f), 0.85f, 0.45f);

    private StandardMaterial3D? _frostMat;
    private StandardMaterial3D FrostMat =>
        _frostMat ??= Mat(new Color(0.70f, 0.80f, 0.86f), 0.05f, 0.86f);

    // ── Cryogenic frost ───────────────────────────────────────────────────
    // Moist air freezes on the steel wherever subcooled propellant sits behind it, so the
    // frost covers each tank from its bottom up to the liquid level, LOX aft and CH4 above
    // (volume split from the loaded masses: LOX 1141 kg/m³, CH4 422 kg/m³). Tiles insulate
    // the windward side, so on Starship it forms only on the leeward steel. It sheds as
    // dynamic pressure and speed build early in ascent and is never present in space.
    private const double LoxDensityKgPerM3 = 1141.0;
    private const double MethaneDensityKgPerM3 = 422.0;
    private const double FrostShedSpeedMps = 350.0;
    private const double FrostShedAltitudeM = 12_000.0;

    private sealed class FrostBand
    {
        public required MeshInstance3D Node;
        public required string Role;
        public required bool Oxidizer;
        public required float Bottom;
        public required float Height;
    }

    private readonly List<FrostBand> _frostBands = new();

    private void AddFrostBands(string prefix, string role, float bodyBottom, float bodyTop, bool leewardOnly)
    {
        var tank = TargetVessel?.Parts.Parts.FirstOrDefault(p => p.Definition.HasVehicleRole(role));
        if (tank == null) return;
        double loxVolume = tank.Definition.FuelCapacityOx / LoxDensityKgPerM3;
        double methaneVolume = tank.Definition.FuelCapacityLF / MethaneDensityKgPerM3;
        if (loxVolume + methaneVolume <= 0.0) return;
        float span = bodyTop - bodyBottom;
        float loxHeight = span * (float)(loxVolume / (loxVolume + methaneVolume));
        float tpsArc = 2f * Mathf.DegToRad((float)StarshipAirframe.BarrelTileLineDeg);
        Mesh Sector() => leewardOnly
            ? BuildCylindricalSectorMesh(BodyR + 0.012f, 1f, Mathf.Pi + tpsArc * 0.5f, Mathf.Tau - tpsArc)
            : BuildCylindricalSectorMesh(BodyR + 0.012f, 1f, 0f, Mathf.Tau, radialSegments: 64);
        void Band(string name, bool oxidizer, float bottom, float height)
        {
            var node = AddMesh(name, Sector(), FrostMat, new Vector3(0f, bottom + height * 0.5f, 0f));
            node.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            node.Visible = false;
            _frostBands.Add(new FrostBand { Node = node, Role = role, Oxidizer = oxidizer, Bottom = bottom, Height = height });
        }
        if (loxVolume > 0.0) Band(prefix + "FrostLOX", true, bodyBottom, loxHeight);
        if (methaneVolume > 0.0) Band(prefix + "FrostCH4", false, bodyBottom + loxHeight, span - loxHeight);
    }

    private void UpdateFrostBands(CelestialBody? body)
    {
        if (TargetVessel == null) return;
        bool frostWeather = body?.Atmosphere != null
            && TargetVessel.GetAltitude(body) < FrostShedAltitudeM
            && TargetVessel.GetSurfaceVelocity(body).Magnitude < FrostShedSpeedMps;
        UpdateFrostShells(frostWeather);
        foreach (var band in _frostBands)
        {
            var tank = TargetVessel.Parts.Parts.FirstOrDefault(p => p.Definition.HasVehicleRole(band.Role));
            double capacity = tank == null ? 0.0
                : band.Oxidizer ? tank.Definition.FuelCapacityOx : tank.Definition.FuelCapacityLF;
            double load = tank == null ? 0.0 : band.Oxidizer ? tank.Oxidizer : tank.LiquidFuel;
            float fill = capacity > 0.0 ? (float)System.Math.Clamp(load / capacity, 0.0, 1.0) : 0f;
            band.Node.Visible = frostWeather && fill > 0.02f;
            if (!band.Node.Visible) continue;
            float height = band.Height * fill;
            band.Node.Scale = new Vector3(1f, height, 1f);
            band.Node.Position = new Vector3(0f, band.Bottom + height * 0.5f, 0f);
        }
    }

    // A thin ring proud of the hull marking a weld seam between barrel sections.
    private void AddWeldRing(string name, float radius, float y)
    {
        AddHullRing(name, radius, y, 0.06f, WeldMat);
    }

    private void AddHullRing(string name, float radius, float y, float height, Material mat)
    {
        AddMesh(name, new CylinderMesh
            { TopRadius = radius, BottomRadius = radius, Height = height, RadialSegments = 64 },
            mat, new Vector3(0, y, 0));
    }

    // A stack of evenly spaced weld rings between two heights.
    private void AddWeldRings(string prefix, float radius, float yStart, float yEnd, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float t = (i + 1f) / (count + 1f);
            AddWeldRing($"{prefix}{i}", radius, Mathf.Lerp(yStart, yEnd, t));
        }
    }

    private void AddSurfaceBox(string name, float angle, float y, float height,
        float width, float depth, Material mat, float radius)
    {
        float cos = Mathf.Cos(angle);
        float sin = Mathf.Sin(angle);
        var box = new MeshInstance3D
        {
            Name            = name,
            Mesh            = new BoxMesh { Size = new Vector3(width, height, depth) },
            Position        = new Vector3(radius * cos, y, radius * sin),
            RotationDegrees = new Vector3(0f, -Mathf.RadToDeg(angle) + 90f, 0f),
        };
        box.SetSurfaceOverrideMaterial(0, mat);
        AddChild(box);
    }

    private static ArrayMesh BuildCylindricalSectorMesh(float radius, float height,
        float startAngle, float arc, int radialSegments = 40, int axialSegments = 12)
    {
        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        for (int axial = 0; axial <= axialSegments; axial++)
        {
            float v = axial / (float)axialSegments;
            float y = Mathf.Lerp(-height * 0.5f, height * 0.5f, v);
            for (int radial = 0; radial <= radialSegments; radial++)
            {
                float u = radial / (float)radialSegments;
                float angle = startAngle + arc * u;
                surface.SetUV(new Vector2(u, v));
                surface.SetNormal(new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)));
                surface.AddVertex(new Vector3(
                    radius * Mathf.Cos(angle), y, radius * Mathf.Sin(angle)));
            }
        }

        int stride = radialSegments + 1;
        for (int axial = 0; axial < axialSegments; axial++)
        for (int radial = 0; radial < radialSegments; radial++)
        {
            int i00 = axial * stride + radial;
            int i10 = i00 + stride;
            int i01 = i00 + 1;
            int i11 = i10 + 1;
            // Godot treats clockwise winding as front-facing. Keep the generated
            // outward normal above and wind each quad for an exterior observer;
            // the previous order culled the complete body TPS in broadside views.
            surface.AddIndex(i00);
            surface.AddIndex(i11);
            surface.AddIndex(i10);
            surface.AddIndex(i00);
            surface.AddIndex(i01);
            surface.AddIndex(i11);
        }
        return surface.Commit()!;
    }

    // ── Raptor engine ─────────────────────────────────────────────────────
    // A real Raptor reads, from below, as: a flared regeneratively-cooled bell
    // (warm copper/inconel metallic), a darker recessed throat up inside it, and
    // a cluster of powerhead/turbopump plumbing on top. `pos` is the bell-exit
    // (lowest) point; the engine is built pointing down (-Y).
    private StandardMaterial3D? _bellMat, _throatMat, _powerMat, _bellLipMat;

    private void AddRaptor(string name, Vector3 pos, float exitR, float throatR, float bellLen,
        int bellRings = 4)
    {
        // Raptor's external nozzle hardware reads as dark Inconel/steel, not as
        // a uniform copper flowerpot. A brighter lip catches the exit-plane light.
        _bellMat   ??= Mat(new Color(0.17f, 0.16f, 0.15f), 0.94f, 0.30f);
        _bellLipMat ??= Mat(new Color(0.38f, 0.35f, 0.32f), 0.96f, 0.24f);
        // Recessed throat: very dark, slightly rough (soot + shadow up the bell).
        _throatMat ??= Mat(new Color(0.06f, 0.055f, 0.05f), 0.55f, 0.70f);
        _bellMat.EmissionEnabled = true;
        _bellLipMat.EmissionEnabled = true;
        _throatMat.EmissionEnabled = true;
        // Powerhead plumbing: greenish-grey inconel/steel.
        _powerMat  ??= Mat(new Color(0.34f, 0.35f, 0.33f), 0.88f, 0.40f);

        float topR = throatR * 1.25f;        // bell radius at its top (near throat)

        // Bell skirt — a real nozzle is a curved (bell) contour, not a straight
        // cone. Build it from a few stacked frusta whose radii follow a smooth
        // exponential flare from throat (top) to exit (bottom), with plenty of
        // radial segments so it reads as a round, machined bell.
        for (int s = 0; s < bellRings; s++)
        {
            float t0 = (float)s       / bellRings;   // 0 = top (throat), 1 = exit
            float t1 = (float)(s + 1) / bellRings;
            // ease-out flare: most of the widening happens near the exit
            float f0 = Mathf.Pow(t0, 0.62f);
            float f1 = Mathf.Pow(t1, 0.62f);
            float rTop = Mathf.Lerp(topR, exitR, f0);
            float rBot = Mathf.Lerp(topR, exitR, f1);
            float h    = bellLen / bellRings;
            // s=0 is the topmost ring; its centre sits high, exit ring at bottom.
            float yc = pos.Y + bellLen - (s + 0.5f) * h;
            AddMesh($"{name}Bell{s}",
                new CylinderMesh { TopRadius = rTop, BottomRadius = rBot,
                    Height = h * 1.05f, RadialSegments = 36,
                    CapTop = false, CapBottom = false },
                _bellMat, new Vector3(pos.X, yc, pos.Z));
        }

        var exitLip = AddMesh($"{name}ExitLip",
            new CylinderMesh { TopRadius = exitR * 1.015f, BottomRadius = exitR * 1.015f,
                Height = 0.055f, RadialSegments = 48, CapTop = false, CapBottom = false },
            _bellLipMat, new Vector3(pos.X, pos.Y + 0.028f, pos.Z));
        exitLip.AddToGroup(StarshipEngineExitGroup);
        exitLip.SetMeta("engine_variant", bellRings >= 8 ? "vacuum" : "sea_level");

        // Thin-wall RVac extensions have conspicuous longitudinal stiffeners.
        if (bellRings >= 8)
        {
            const int stiffeners = 12;
            for (int i = 0; i < stiffeners; i++)
            {
                float a = i * Mathf.Tau / stiffeners;
                float rr = exitR * 0.89f;
                var rib = new MeshInstance3D
                {
                    Name = $"{name}Stiffener{i}",
                    Mesh = new BoxMesh
                        { Size = new Vector3(0.028f, bellLen * 0.66f, 0.045f) },
                    Position = new Vector3(pos.X + rr * Mathf.Cos(a),
                        pos.Y + bellLen * 0.34f, pos.Z + rr * Mathf.Sin(a)),
                    RotationDegrees = new Vector3(0f, -Mathf.RadToDeg(a), 0f),
                };
                rib.SetSurfaceOverrideMaterial(0, _bellLipMat);
                AddChild(rib);
            }
        }

        // Recessed throat plug just inside the top of the bell — gives the dark
        // hollow the eye expects when looking up a nozzle from below.
        AddMesh($"{name}Throat",
            new CylinderMesh { TopRadius = throatR * 0.7f, BottomRadius = throatR, Height = bellLen * 0.45f, RadialSegments = 24 },
            _throatMat, new Vector3(pos.X, pos.Y + bellLen * 0.78f, pos.Z));

        // Powerhead / turbopump hint: a short wider drum on top of the throat.
        AddMesh($"{name}Power",
            new CylinderMesh { TopRadius = topR * 1.15f, BottomRadius = topR * 1.05f, Height = bellLen * 0.30f, RadialSegments = 24 },
            _powerMat, new Vector3(pos.X, pos.Y + bellLen + bellLen * 0.10f, pos.Z));

        // Two compact turbopump housings and feed-line risers flank the powerhead.
        float nub = topR * 0.9f;
        AddMesh($"{name}Pump0",
            new SphereMesh { Radius = topR * 0.5f, Height = topR, RadialSegments = 14, Rings = 8 },
            _powerMat, new Vector3(pos.X + nub, pos.Y + bellLen * 1.05f, pos.Z));
        AddMesh($"{name}Pump1",
            new SphereMesh { Radius = topR * 0.5f, Height = topR, RadialSegments = 14, Rings = 8 },
            _powerMat, new Vector3(pos.X - nub, pos.Y + bellLen * 1.05f, pos.Z));
        foreach (float side in new[] { -1f, 1f })
            AddMesh($"{name}Feed{(side < 0 ? "L" : "R")}",
                new CylinderMesh { TopRadius = topR * 0.10f, BottomRadius = topR * 0.10f,
                    Height = bellLen * 0.55f, RadialSegments = 10 },
                _bellLipMat, new Vector3(pos.X + side * topR * 0.72f,
                    pos.Y + bellLen * 0.90f, pos.Z + topR * 0.55f));
    }

    private void ClearNodes()
    {
        foreach (var child in GetChildren()) child.QueueFree();
        _partNodes.Clear();
        _parachuteVisuals.Clear();
        _tileZoneMats.Clear();
        _shipSteelMats.Clear();
        _steelMats.Clear();
        _engineBayLight = null;
        _engineRimLight = null;
        _skyFillLight = null;
        _vehicleLightsSuperHeavy = false;
        _flapRigs.Clear();
        _frostBands.Clear();
        _frostShells.Clear();
        _landingLegRigs.Clear();
        _landingGearDeployment = 0f;
        _plumes   = null;
        _usesGenericPlumes = false;
        _hasSuperHeavy = false;
        _selectedShipEngines = 6;
        _superHeavyEngineIds.Clear();
        _shipEngineIds.Clear();
        _perEngineThrottle.Clear();
        _engineReadoutScratch.Clear();
        _superHeavyReadoutScratch.Clear();
        _shipReadoutScratch.Clear();
        _engineVisualTimer = 0.0;
        _thermalVisualTimer = 0.0;
        _landingGearStateTimer = 0.0;
        _parachuteStateTimer = 0.0;
        _lastGlow = float.NaN;
        _lastVisualHotStage = null;
        _lastVisualSuperHeavyThrottle = float.NaN;
        _lastVisualShipThrottle = float.NaN;
        _cachedPresentationBody = null;
        _cachedPresentationAltitude = 0.0;
        _cachedPresentationPressureRatio = 0.0;
        _presentationSampleTimer = 0.0;
        _hullMesh = null;
    }

    private static Godot.Vector3 ToV3(Vector3d v) => new((float)v.X, (float)v.Y, (float)v.Z);
}
