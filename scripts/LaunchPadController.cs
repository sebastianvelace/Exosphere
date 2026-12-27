namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Presentation;
using Exosphere.Simulation.Parts;

/// <summary>
/// Site-aware orbital launch complex. Starbase receives its OLM/Mechazilla
/// reconstruction; Kennedy and LC-36 receive conventional flame-trench pads
/// sized for their selected vehicle instead of silently reusing Starbase.
/// SimulationBridge so it stays anchored to the Earth surface directly below
/// the vessel.
///
/// Scale: render units are ~2.8 m/unit (see VesselRenderer). The vessel sits
/// at the render origin with its base (booster engine tips) at y≈0 and a body
/// radius of ~1.607 units (~9 m diameter, matches VesselRenderer.BodyR). The
/// complex is translated down by the vehicle-interface height so civil grade,
/// the OLM deck, and the engine datum share one local vertical.
/// </summary>
public partial class LaunchPadController : Node3D
{
    public static LaunchPadController? Instance { get; private set; }

    // Flight→flight scene reloads (checkpoint revert) must not leave a freed node behind.
    public override void _ExitTree()
    {
        if (ReferenceEquals(Instance, this)) Instance = null;
    }
    [Export] public string LaunchSiteId { get; set; } = "starbase";
    private bool IsStarbaseSite =>
        LaunchSiteId.StartsWith("starbase", StringComparison.OrdinalIgnoreCase);
    public double VehicleInterfaceElevationM =>
        IsStarbaseSite
            ? LaunchComplexSpec.StarbasePostDeluge.VehicleInterfaceElevation
            : LaunchSiteId == "cape_canaveral_lc36" ? 5.5 : 4.0;

    // 1 render unit ≈ 2.8 m. Helper so the code below can read in metres.
    private const float U = 1f / 2.8f;   // metres → render units
    private static readonly LaunchComplexSpec Spec = LaunchComplexSpec.StarbasePostDeluge;
    private static Shader? _launchSurfaceShader;
    private static Shader? _launchSurfaceFadeShader;
    private const float GradeY = 0f;
    private const float SpaceportApronEastM = 340f, SpaceportApronNorthM = 310f;
    private static readonly float VehicleInterfaceY = (float)Spec.VehicleInterfaceElevation * U;

    // Match VesselRenderer.BodyR — 9 m Ø hull (4.5 m radius).
    private const float VesselBodyR = 1.607f;
    private const float RaptorShockCellM = 5.9f; // ExhaustJet, booster Raptor 2 at sea level
    private readonly List<SpotLight3D> _nightFloodlights = new();
    private Node3D? _padExhaustRoot;
    private MeshInstance3D? _wellFlame;
    private ShaderMaterial? _wellFlameMat;
    private OmniLight3D? _padExhaustLight;
    private readonly List<EngineReadout> _exhaustReadouts = new(39);
    private float _padExhaustIntensity;

    // ── Mechazilla catch feedback (cosmetic only — the sim decides the catch, see
    // Vessel.IsCaught / Universe.EvaluateCatchContact; this only animates the render) ──
    private readonly List<(Node3D node, float offsetFromCenterZ)> _chopstickArmNodes = new();
    private float _towerCenterZ;
    private float _chopstickCloseAmount;   // 0 = open/idle, 1 = fully closed on a caught ship
    private string _lastCatchVisualState = "UNARMED";
    private bool? _lastNightFloodlightsState;
    private double _catchStateTimer;
    private float _lastChopstickScale = float.NaN;
    // Every arm-assembly node with its Y at the idle carriage height (Spec.ArmHeightM).
    private readonly List<(Node3D node, float idleY)> _carriageNodes = new();
    private double _carriageHeightM = double.NaN;

    private const double CatchPresentationPeriodSeconds = 1.0 / 20.0;
    // The launch complex is a local-scene presentation. Once the active vessel is more
    // than 10 km above Earth, keeping the pad at the floating origin makes it appear in
    // orbital chase shots as if the vehicle never left the ground. SimulationBridge also
    // keeps it alive while a returning vessel is in the final catch approach.
    public const double PadVisibilityCeilingM = 10_000.0;

    /// <summary>Presentation telemetry for the physical catch state.</summary>
    public bool CatchApproachArmed { get; private set; }
    public bool CatchCaptured { get; private set; }
    public string CatchVisualState => CatchCaptured
        ? "CAUGHT"
        : CatchApproachArmed ? "ARMED" : "UNARMED";

    /// <summary>The high-mast floodlights, for <see cref="PadNightLighting"/>'s beam cones.</summary>
    public IReadOnlyList<SpotLight3D> NightFloodlights => _nightFloodlights;

    /// <summary>Number of presentation-only night work lights on the launch complex.</summary>
    public int NightFloodlightCount => _nightFloodlights.Count;

    /// <summary>Whether at least one night work light is currently enabled.</summary>
    public bool NightFloodlightsActive
    {
        get
        {
            foreach (var light in _nightFloodlights)
                if (light.Visible) return true;
            return false;
        }
    }

    public override void _Ready()
    {
        Instance = this;
        // SimulationBridge places the vessel origin at the real vehicle-interface
        // elevation above grade. Keep the static launch complex on that same datum:
        // its GradeY=0 becomes the ground below the vessel instead of coinciding
        // with the engine tips in the floating-origin scene.
        Position = new Vector3(0f, -(float)(VehicleInterfaceElevationM * U), 0f);
        BuildEnvironment();
        BuildStarbaseFarField();
        // After the complex exists: night lighting is placed from its structures.
        CallDeferred(Node.MethodName.AddChild, new PadNightLighting());
    }

    public override void _Process(double delta)
    {
        UpdateStarbaseFarField();
        UpdateHeroGeospatialFade();
        UpdatePadExhaustFx(delta);

        bool night = SunController.SolarPhase is "ASTRONOMICAL_TWILIGHT" or "NIGHT";
        if (!_lastNightFloodlightsState.HasValue || _lastNightFloodlightsState.Value != night)
        {
            _lastNightFloodlightsState = night;
            foreach (var light in _nightFloodlights)
                light.Visible = night;
        }

        if (_chopstickArmNodes.Count == 0) return;

        double safeDelta = System.Math.Max(0.0, delta);
        _catchStateTimer -= safeDelta;
        if (_catchStateTimer <= 0.0)
        {
            _catchStateTimer = CatchPresentationPeriodSeconds;
            RefreshCatchState();
        }
        UpdateChopstickCatchFeedback(safeDelta);
    }

    /// <summary>
    /// Raises the chopstick carriage to the simulation's catch height for the vehicle being
    /// caught. The physical cradle already moved (<c>LaunchComplexSpec.GetCatchCarriageHeightM</c>);
    /// this keeps the rendered arms on the same plane as the pins.
    /// </summary>
    public void SetCatchCarriageHeightM(double heightM)
    {
        if (!double.IsFinite(heightM) || System.Math.Abs(heightM - _carriageHeightM) < 0.01) return;
        _carriageHeightM = heightM;
        float dy = (float)((heightM - Spec.ArmHeightM) * U);
        foreach (var (node, idleY) in _carriageNodes)
        {
            var pos = node.Position;
            pos.Y = idleY + dy;
            node.Position = pos;
        }
    }

    /// <summary>
    /// Purely cosmetic: eases the two chopstick arms toward a closed pose while
    /// <see cref="Vessel.IsCaught"/> is true, and back open otherwise. The sim already
    /// decided the catch itself (<see cref="Universe.EvaluateCatchContact"/>); this only
    /// gives the player something to see happen at the tower.
    /// </summary>
    private void UpdateChopstickCatchFeedback(double delta)
    {
        if (_chopstickArmNodes.Count == 0) return;

        string visualState = CatchVisualState;
        if (visualState != _lastCatchVisualState)
        {
            _lastCatchVisualState = visualState;
            GD.Print($"[CATCH_VISUAL] state={visualState} arms=visible " +
                $"physical={(CatchApproachArmed || CatchCaptured ? "armed" : "idle")}");
        }

        // An armed approach keeps the arms explicitly in their ready/open pose. Only a
        // physical dual-pin settle is allowed to close them; merely entering the area or
        // missing the corridor never fakes a capture.
        float target = CatchCaptured ? 1f : 0f;
        const float closeSpeedPerSecond = 0.8f;   // ~1.25 s for a full open<->close sweep
        _chopstickCloseAmount = Mathf.MoveToward(
            _chopstickCloseAmount, target, closeSpeedPerSecond * (float)delta);

        // The pads already stand under the catch pins. Shrinking each node's offset from the tower
        // centreline brings the rub rails 0.3 m in, to 5 cm from the 4.5 m hull.
        const float closedFraction = 0.05f;
        float scale = 1f - _chopstickCloseAmount * closedFraction;
        if (float.IsNaN(_lastChopstickScale)
            || Mathf.Abs(scale - _lastChopstickScale) > 0.0001f)
        {
            _lastChopstickScale = scale;
            foreach (var (node, offsetFromCenterZ) in _chopstickArmNodes)
            {
                var pos = node.Position;
                pos.Z = _towerCenterZ + offsetFromCenterZ * scale;
                node.Position = pos;
            }
        }
    }

    // Catch state is owned by the simulation. The pad only samples it at presentation
    // cadence; the arm interpolation remains per-frame so the visible close/open motion is
    // smooth. This avoids a fleet scan and repeated node writes while the pad is idle.
    private void RefreshCatchState()
    {
        bool caught = false;
        bool armed = false;
        var vessels = SimulationBridge.Instance?.Universe.Vessels;
        if (vessels != null)
        {
            for (int vesselIndex = 0; vesselIndex < vessels.Count; vesselIndex++)
            {
                var vessel = vessels[vesselIndex];
                caught |= vessel.IsCaught;
                armed |= vessel.IsAttemptingTowerCatch;
                if (caught && armed) break;
            }
        }

        CatchCaptured = caught;
        CatchApproachArmed = armed;
    }

    private void BuildEnvironment()
    {
        // ── Shared materials (kept few so they batch) ──────────────────────
        var concrete  = Mat(new Color(0.34f, 0.33f, 0.31f), 0.95f, 0.0f);
        var concDark  = Mat(new Color(0.24f, 0.23f, 0.21f), 0.97f, 0.0f);
        var burnt     = Mat(new Color(0.09f, 0.08f, 0.07f), 0.98f, 0.0f);
        var steel     = Mat(new Color(0.55f, 0.56f, 0.58f), 0.55f, 0.85f); // grey lattice steel
        var darkSteel = Mat(new Color(0.28f, 0.28f, 0.31f), 0.60f, 0.80f); // OLM / dark steel
        var insul     = Mat(new Color(0.63f, 0.62f, 0.58f), 0.82f, 0.20f); // weathered cryogenic steel
        var cladding  = Mat(new Color(0.28f, 0.24f, 0.20f), 0.93f, 0.08f); // rusted campus walls
        // Weathered, slightly lighter concrete for the wide tarmac, plus a mid
        // scorch tone between clean concrete and fully-charred burnt.
        var tarmac    = Mat(new Color(0.30f, 0.30f, 0.28f), 0.96f, 0.0f); // weathered apron
        var scorch    = Mat(new Color(0.16f, 0.15f, 0.13f), 0.97f, 0.0f); // blast-zone stain
        var sandFill  = Mat(new Color(0.31f, 0.28f, 0.21f), 0.98f, 0.0f);
        var gravel    = Mat(new Color(0.20f, 0.19f, 0.17f), 0.98f, 0.0f);
        var asphalt   = Mat(new Color(0.08f, 0.085f, 0.08f), 0.96f, 0.0f);
        var paint     = Mat(new Color(0.62f, 0.52f, 0.22f), 0.88f, 0.0f);

        if (!IsStarbaseSite)
        {
            BuildConventionalLaunchComplex(
                LaunchSiteId == "cape_canaveral_lc36",
                concrete, concDark, burnt, steel, darkSteel, insul,
                tarmac, asphalt, paint);
            ApplyLaunchSurfaceMaterials();
            BuildNightFloodlights();
            return;
        }

        BuildStarbaseCivilWorks(sandFill, gravel, asphalt, tarmac, concDark, paint);
        BuildSupportCampus(cladding, darkSteel, asphalt, paint, insul, steel);
        BuildOrbitalLaunchMount(darkSteel, concDark);
        BuildMechazillaTower(steel, darkSteel);
        BuildTankFarm(insul, steel);
        BuildGroundSupport(insul, steel, darkSteel, concrete, concDark);
        BuildStarbaseGeospatialContext();
        ApplyLaunchSurfaceMaterials();
        BuildNightFloodlights();
        BuildPadExhaustFx();
    }

    private void ApplyLaunchSurfaceMaterials()
    {
        // Primitive civil meshes remain cheap to build, while dominant horizontal
        // surfaces receive deterministic concrete/asphalt/sand grain. Keep the
        // material families few so the launch complex still batches efficiently.
        var concrete = CreateLaunchSurfaceMaterial(
            new Color(0.34f, 0.33f, 0.31f), 0.24f, 0.18f, 0.08f, 0.04f);
        var asphalt = CreateLaunchSurfaceMaterial(
            new Color(0.08f, 0.085f, 0.08f), 0.32f, 0.25f, 0.11f, 0.12f);
        var sand = CreateLaunchSurfaceMaterial(
            new Color(0.31f, 0.28f, 0.21f), 0.18f, 0.34f, 0.16f, 0.0f);
        var gravel = CreateLaunchSurfaceMaterial(
            new Color(0.20f, 0.19f, 0.17f), 0.46f, 0.38f, 0.20f, 0.0f);
        var marsh = CreateLaunchSurfaceMaterial(
            // Keep the broad marsh variation low-frequency so the mapped OSM wetlands
            // carry the stronger local colour without introducing moire in the pad view.
            new Color(0.19f, 0.24f, 0.16f), 0.032f, 0.08f, 0.018f, 0.14f,
            edgeFade: 1f, edgeHalfX: 480f * U, edgeHalfZ: 430f * U);
        var burnt = CreateLaunchSurfaceMaterial(
            new Color(0.09f, 0.08f, 0.07f), 0.36f, 0.16f, 0.06f, 0.28f);

        if (IsStarbaseSite)
        {
            ApplySurface("OrbitalPadApron", concrete);
            ApplySurface("OlmFoundationMat", gravel);
            // Graded caliche, as bright as the yard around it in the NAIP photograph.
            var fill = CreateLaunchSurfaceMaterial(
                new Color(0.76f, 0.71f, 0.60f), 0.28f, 0.22f, 0.08f, 0.0f);
            ApplySurface("WestSupportFill", fill);
            ApplySurface("EastUtilityFill", fill);
            ApplySurface("PersonnelParking", asphalt);
            ApplySurface("StateHighway4Access", asphalt);
            ApplySurface("TankFarmServiceLane", asphalt);
        }
        else
        {
            // Pale worn concrete, close to the yards in the photographs of the Cape, dissolving into them.
            ApplySurface("SpaceportApron", CreateLaunchSurfaceMaterial(
                new Color(0.58f, 0.60f, 0.56f), 0.30f, 0.20f, 0.07f, 0.0f,
                edgeFade: 1f, edgeHalfX: 0.5f * SpaceportApronEastM * U, edgeHalfZ: 0.5f * SpaceportApronNorthM * U));
            ApplySurface("SpaceportWetlandSkirt", marsh);
            ApplySurface("RaisedLaunchDeck", concrete);
            ApplySurface("PadBase", concrete);
            ApplySurface("Ground", concrete);
            ApplySurface("FlameTrench", burnt);
            ApplySurface("TrenchFloor", burnt);
            ApplySurface("ScorchApron", burnt);
        }
    }

    private void ApplySurface(string nodeName, ShaderMaterial material)
    {
        if (GetNodeOrNull<MeshInstance3D>(nodeName) is { } mesh)
            mesh.SetSurfaceOverrideMaterial(0, material);
    }

    private static ShaderMaterial CreateLaunchSurfaceMaterial(
        Color color, float scale, float detail, float grain, float wetness,
        float edgeFade = 0f, float edgeHalfX = 1f, float edgeHalfZ = 1f)
    {
        _launchSurfaceShader ??= GD.Load<Shader>("res://assets/shaders/launch_surface.gdshader");
        _launchSurfaceFadeShader ??= GD.Load<Shader>("res://assets/shaders/launch_surface_fade.gdshader");
        var material = new ShaderMaterial { Shader = edgeFade > 0f ? _launchSurfaceFadeShader : _launchSurfaceShader };
        material.SetShaderParameter("base_color", color);
        material.SetShaderParameter("detail_scale", scale);
        material.SetShaderParameter("detail_strength", detail);
        material.SetShaderParameter("grain_strength", grain);
        material.SetShaderParameter("wetness", wetness);
        if (edgeFade > 0f)
        {
            material.SetShaderParameter("edge_fade", edgeFade);
            material.SetShaderParameter("edge_half", new Vector2(edgeHalfX, edgeHalfZ));
        }
        return material;
    }

    private void BuildConventionalLaunchComplex(
        bool newGlenn,
        StandardMaterial3D concrete,
        StandardMaterial3D concDark,
        StandardMaterial3D burnt,
        StandardMaterial3D steel,
        StandardMaterial3D darkSteel,
        StandardMaterial3D insul,
        StandardMaterial3D tarmac,
        StandardMaterial3D asphalt,
        StandardMaterial3D paint)
    {
        float interfaceM = (float)VehicleInterfaceElevationM;
        float deckRadiusM = newGlenn ? 18f : 13f;
        float towerHeightM = newGlenn ? 110f : 75f;
        float towerEastM = newGlenn ? -30f : -22f;

        Spawn("SpaceportApron",
            new BoxMesh { Size = new Vector3(SpaceportApronEastM * U, 1.0f * U, SpaceportApronNorthM * U) },
            tarmac, new Vector3(0, -0.5f * U, 0));
        var marsh = Mat(new Color(0.17f, 0.21f, 0.16f), 0.98f, 0.0f);
        // Stands in for the surroundings only where no photograph shows them.
        if (LaunchTerrainImagery.AreaOf(LaunchSiteId) is null) Spawn("SpaceportWetlandSkirt",
            new BoxMesh { Size = new Vector3(4800f * U, 0.28f * U, 3600f * U) },
            // The top lies 5 cm under the apron, which would otherwise be buried with its road.
            marsh, new Vector3(-40f * U, GradeY - 0.19f * U, 20f * U));
        Spawn("RaisedLaunchDeck",
            new CylinderMesh
            {
                TopRadius = deckRadiusM * U,
                BottomRadius = (deckRadiusM + 2f) * U,
                Height = interfaceM * U,
                RadialSegments = 48,
            },
            concrete, new Vector3(0, interfaceM * 0.5f * U, 0));
        Spawn("FlameOpening",
            new CylinderMesh
            {
                TopRadius = (newGlenn ? 5.2f : 3.2f) * U,
                BottomRadius = (newGlenn ? 6.5f : 4.5f) * U,
                Height = (interfaceM + 0.3f) * U,
                RadialSegments = 32,
            },
            burnt, new Vector3(0, interfaceM * 0.5f * U + 0.2f * U, 0));
        Spawn("FlameTrench",
            new BoxMesh
            {
                Size = new Vector3(
                    (newGlenn ? 15f : 10f) * U,
                    2.2f * U,
                    95f * U),
            },
            burnt, new Vector3(0, 0.35f * U, 38f * U));

        Spawn("ServiceTower",
            new BoxMesh
            {
                Size = new Vector3(
                    (newGlenn ? 14f : 10f) * U,
                    towerHeightM * U,
                    (newGlenn ? 12f : 9f) * U),
            },
            steel,
            new Vector3(towerEastM * U, towerHeightM * 0.5f * U, 0));
        for (int level = 1; level <= 8; level++)
        {
            float y = towerHeightM * level / 9f;
            Spawn($"TowerDeck{level}",
                new BoxMesh
                {
                    Size = new Vector3(
                        (newGlenn ? 19f : 15f) * U,
                        0.45f * U,
                        (newGlenn ? 16f : 12f) * U),
                },
                darkSteel, new Vector3(towerEastM * U, y * U, 0));
        }
        Spawn("CrewAccessArm",
            new BoxMesh
            {
                Size = new Vector3(
                    System.Math.Abs(towerEastM) * U,
                    1.1f * U,
                    2.2f * U),
            },
            darkSteel,
            new Vector3(towerEastM * 0.5f * U, towerHeightM * 0.72f * U, 0));

        for (int i = 0; i < 4; i++)
        {
            float angle = Mathf.Pi * 0.5f * i + Mathf.Pi * 0.25f;
            float radius = newGlenn ? 58f : 48f;
            Spawn($"LightningMast{i + 1}",
                new CylinderMesh
                {
                    TopRadius = 0.18f * U,
                    BottomRadius = 0.55f * U,
                    Height = (newGlenn ? 125f : 95f) * U,
                    RadialSegments = 10,
                },
                steel,
                new Vector3(
                    radius * Mathf.Cos(angle) * U,
                    (newGlenn ? 62.5f : 47.5f) * U,
                    radius * Mathf.Sin(angle) * U));
        }

        int tankCount = newGlenn ? 8 : 6;
        for (int i = 0; i < tankCount; i++)
        {
            float row = i / 4;
            float column = i % 4;
            Spawn($"CommodityTank{i + 1}",
                new CylinderMesh
                {
                    TopRadius = (newGlenn ? 5.5f : 4.2f) * U,
                    BottomRadius = (newGlenn ? 5.5f : 4.2f) * U,
                    Height = (newGlenn ? 17f : 13f) * U,
                    RadialSegments = 24,
                },
                insul,
                new Vector3(
                    (52f + column * 15f) * U,
                    (newGlenn ? 8.5f : 6.5f) * U,
                    (-25f + row * 22f) * U));
        }

        Spawn("AccessRoad",
            new BoxMesh { Size = new Vector3(14f * U, 0.12f * U, 280f * U) },
            asphalt, new Vector3(-72f * U, 0.08f * U, 40f * U));
        for (int i = 0; i < 9; i++)
            Spawn($"RoadMark{i}",
                new BoxMesh { Size = new Vector3(0.35f * U, 0.04f * U, 9f * U) },
                paint, new Vector3(-72f * U, 0.16f * U, (-70f + i * 27f) * U));

        Name = newGlenn
            ? "LaunchPadController_LC36"
            : "LaunchPadController_Kennedy";
    }

    private void BuildSupportCampus(StandardMaterial3D wall, StandardMaterial3D roof,
        StandardMaterial3D asphalt, StandardMaterial3D paint,
        StandardMaterial3D equipment, StandardMaterial3D steel)
    {
        // Campus fill is broken into a west support pad and east utilities pad so wetland
        // strips remain visible instead of covering Boca Chica with one rectangular slab.
        Spawn("WestSupportFill", new BoxMesh { Size = new Vector3(200f * U, 1.0f * U, 120f * U) },
            wall, new Vector3(-75f * U, GradeY - 0.5f * U, 75f * U));
        Spawn("EastUtilityFill", new BoxMesh { Size = new Vector3(125f * U, 1.0f * U, 175f * U) },
            wall, new Vector3(105f * U, GradeY - 0.5f * U, 18f * U));

        foreach (var b in LaunchSupportCampusSpec.StarbasePostDeluge)
            BuildMetalBuilding(b, wall, roof, paint);

        // Personnel parking opposite the VLA along the simplified Highway 4 corridor.
        Spawn("PersonnelParking", new BoxMesh { Size = new Vector3(62f * U, 0.16f * U, 42f * U) },
            asphalt, new Vector3(-134f * U, GradeY + 0.10f * U, 66f * U));
        for (int row = 0; row < 4; row++)
        for (int stall = 0; stall < 10; stall++)
            Spawn($"ParkingMark{row}_{stall}", new BoxMesh
                { Size = new Vector3(0.10f * U, 0.03f * U, 5f * U) }, paint,
                new Vector3((-159f + stall * 5.5f) * U, GradeY + 0.20f * U,
                    (51f + row * 10f) * U));

        // Electrical substation: shared transformer/bus geometry, visually fenced by rails.
        Spawn("SubstationSlab", new BoxMesh { Size = new Vector3(30f * U, 0.25f * U, 22f * U) },
            asphalt, new Vector3(-42f * U, GradeY + 0.12f * U, -62f * U));
        for (int i = 0; i < 6; i++)
        {
            Spawn($"Transformer{i}", new BoxMesh { Size = new Vector3(3.2f * U, 3.0f * U, 2.4f * U) },
                equipment, new Vector3((-53f + (i % 3) * 10f) * U, GradeY + 1.5f * U,
                    (-67f + (i / 3) * 10f) * U));
        }

        // Two process vessels at the documented desalination category (layout estimated).
        foreach (float south in new[] { -55f, -69f })
            Spawn("WaterProcessTank", new CylinderMesh
                { TopRadius = 3.5f * U, BottomRadius = 3.5f * U,
                    Height = 9f * U, RadialSegments = 20 }, equipment,
                new Vector3(116f * U, GradeY + 4.5f * U, south * U));

        // Retention pond and raised berm for storm/deluge handling.
        var water = Mat(new Color(0.08f, 0.20f, 0.24f), 0.30f, 0.05f);
        Spawn("RetentionPond", new BoxMesh { Size = new Vector3(55f * U, 0.12f * U, 28f * U) },
            water, new Vector3(112f * U, GradeY - 0.45f * U, -105f * U));
        foreach (var (x, z, sx, sz) in new[]
        {
            (84.5f, -105f, 2f, 32f), (139.5f, -105f, 2f, 32f),
            (112f, -121f, 57f, 2f), (112f, -89f, 57f, 2f),
        })
            Spawn("PondBerm", new BoxMesh { Size = new Vector3(sx * U, 1.2f * U, sz * U) },
                wall, new Vector3(x * U, GradeY + 0.25f * U, z * U));
    }

    private void BuildMetalBuilding(CampusBuildingSpec b, StandardMaterial3D wall,
        StandardMaterial3D roof, StandardMaterial3D accent)
    {
        Spawn($"Campus_{b.Id}", new BoxMesh { Size = new Vector3(
            (float)b.Width * U, (float)b.Height * U, (float)b.Depth * U) }, wall,
            new Vector3((float)b.East * U, GradeY + (float)b.Height * U * 0.5f,
                (float)b.South * U));
        Spawn($"Campus_{b.Id}_Roof", new BoxMesh { Size = new Vector3(
            ((float)b.Width + 0.8f) * U, 0.35f * U, ((float)b.Depth + 0.8f) * U) }, roof,
            new Vector3((float)b.East * U, GradeY + ((float)b.Height + 0.18f) * U,
                (float)b.South * U));
        Spawn($"Campus_{b.Id}_Door", new BoxMesh
            { Size = new Vector3(System.Math.Min((float)b.Width * 0.35f, 6f) * U,
                System.Math.Min((float)b.Height * 0.65f, 4.5f) * U, 0.18f * U) }, accent,
            new Vector3((float)b.East * U,
                GradeY + System.Math.Min((float)b.Height * 0.65f, 4.5f) * U * 0.5f,
                ((float)b.South - (float)b.Depth * 0.5f - 0.10f) * U));
    }

    /// <summary>
    /// One coherent grade-level civil assembly for Boca Chica. This replaces the former
    /// stack of overlapping 700 m ground boxes, four apron skins and duplicated roads.
    /// Dimensions are in metres and share <see cref="GradeY"/> with every structural footing.
    /// </summary>
    private void BuildStarbaseCivilWorks(StandardMaterial3D sandFill, StandardMaterial3D gravel,
        StandardMaterial3D asphalt, StandardMaterial3D concrete, StandardMaterial3D joint,
        StandardMaterial3D paint)
    {
        // Do not add a solid island/skirt under the site. The EarthGround shader owns
        // the continuous marsh/sand/water context; an opaque cylinder here becomes a
        // visible oval at the first pull-back and z-fights the geodetic relief.
        Spawn("OrbitalPadApron",
            new BoxMesh { Size = new Vector3(126f * U, 0.35f * U, 112f * U) },
            concrete, new Vector3(0, GradeY + 0.175f * U, 0));
        Spawn("OlmFoundationMat",
            new CylinderMesh { TopRadius = 22f * U, BottomRadius = 24f * U,
                Height = 1.2f * U, RadialSegments = 48 },
            gravel, new Vector3(0, GradeY + 0.6f * U, 0));

        // Active Starbase path: the deluge field must sit above the OLM foundation.
        // The older coastal-site constructor also had a ring, but it is not called by
        // this post-deluge layout; keeping the named children here makes the visible
        // water-deluge hardware and its visual telemetry agree with the live scene.
        float delugeDeckY = GradeY + 1.2f * U;
        Spawn("DelugePadRing", new TorusMesh
            { InnerRadius = 13f * U, OuterRadius = 14.2f * U,
                RingSegments = 32, Rings = 6 },
            joint, new Vector3(0, delugeDeckY + 0.06f * U, 0));
        for (int i = 0; i < 16; i++)
        {
            float a = i * Mathf.Tau / 16f;
            SpawnRot($"DelugeOutlet{i}",
                new BoxMesh { Size = new Vector3(1.4f * U, 0.6f * U, 2.4f * U) },
                joint,
                new Vector3(13.8f * U * Mathf.Cos(a), delugeDeckY + 0.35f * U,
                    13.8f * U * Mathf.Sin(a)),
                new Vector3(0, -Mathf.RadToDeg(a), 0));
        }

        // Highway 4 / site access approaches from inland and terminates west of the pad.
        const float roadYawDeg = -5f;
        var roadCentre = new Vector3(-92f, 0.12f, 58f);
        SpawnRot("StateHighway4Access",
            new BoxMesh { Size = new Vector3(14f * U, 0.18f * U, 330f * U) },
            asphalt, roadCentre * U + new Vector3(0, GradeY, 0), new Vector3(0, roadYawDeg, 0));
        Spawn("TankFarmServiceLane",
            new BoxMesh { Size = new Vector3(115f * U, 0.16f * U, 11f * U) },
            asphalt, new Vector3(52f * U, GradeY + 0.11f * U, 38f * U));

        // Expansion joints are sparse and non-coplanar with the slab to avoid z-fighting.
        for (int i = -2; i <= 2; i++)
        {
            Spawn($"ApronJointX{i}", new BoxMesh
                { Size = new Vector3(0.18f * U, 0.04f * U, 108f * U) },
                joint, new Vector3(i * 20f * U, GradeY + 0.37f * U, 0));
            Spawn($"ApronJointZ{i}", new BoxMesh
                { Size = new Vector3(122f * U, 0.04f * U, 0.18f * U) },
                joint, new Vector3(0, GradeY + 0.37f * U, i * 18f * U));
        }

        // The marks follow the road, which is not aligned with the pad grid.
        var roadDirection = Vector3.Back.Rotated(Vector3.Up, Mathf.DegToRad(roadYawDeg));
        for (int i = 0; i < 12; i++)
            SpawnRot($"HighwayCenterMark{i}", new BoxMesh
                { Size = new Vector3(0.35f * U, 0.04f * U, 8f * U) },
                paint, (roadCentre + roadDirection * (-154f + i * 28f)) * U
                    + new Vector3(0, GradeY + 0.11f * U, 0), new Vector3(0, roadYawDeg, 0));
    }

    private void BuildNightFloodlights()
    {
        // High-mast industrial floodlights keep the vehicle and working deck visible during
        // a physically dark launch window. They switch off in daylight instead of adding a
        // permanent fill light to every exterior scene. Each fixture aims at a different
        // work sector: keeping all four aimed at the OLM made the centre readable while
        // leaving the tank farm and service apron as an uninformative black silhouette.
        // Keep this at four shadow-casting lights; the launch complex is already one of the
        // denser local scenes and a fifth shadow map would be a needless frame-cost jump.
        var fixtures = new (Vector3 position, Vector3 target)[]
        {
            (new Vector3(-26f, 30f, -30f), new Vector3(-4f, 3f, -2f)),
            (new Vector3( 26f, 30f, -30f), new Vector3( 34f, 3f, 28f)),
            (new Vector3(-28f, 24f,  32f), new Vector3(-42f, 3f, 38f)),
            (new Vector3( 30f, 24f,  38f), new Vector3( 52f, 3f, 48f)),
        };
        foreach (var (position, target) in fixtures)
        {
            var light = new SpotLight3D
            {
                Name = "NightFloodlight",
                LightColor = new Color(1.0f, 0.86f, 0.68f),
                // Four lower-energy pools read as industrial work lights without
                // flattening the night sky or clipping the white stack.
                LightEnergy = 30f,
                SpotRange = 170f,
                SpotAngle = 50f,
                ShadowEnabled = true,
                Visible = false,
            };
            AddChild(light);
            light.LookAtFromPosition(position, target, Vector3.Up);
            _nightFloodlights.Add(light);
        }
    }

    // ── Raised concrete pad + flame deflector / trench ────────────────────
    private void BuildConcretePad(StandardMaterial3D concrete, StandardMaterial3D concDark,
                                  StandardMaterial3D burnt)
    {
        // Large ground apron (well below the mount so the pad reads as raised).
        Spawn("Ground", new BoxMesh { Size = new Vector3(700f * U, 1f, 700f * U) },
            concrete, new Vector3(0, -22f * U - 0.5f, 0));

        // Raised square concrete launch-pad base the mount stands on (~75 m wide,
        // ~6 m thick), top a couple of metres below the mount legs' footing.
        Spawn("PadBase", new BoxMesh { Size = new Vector3(75f * U, 6f * U, 75f * U) },
            concrete, new Vector3(0, -22f * U + 3f * U, 0));

        // Flame deflector / trench: a sloped concrete wedge below the OLM centre
        // that throws the exhaust out to one side (-Z direction).
        Spawn("FlameTrench", new BoxMesh { Size = new Vector3(36f * U, 14f * U, 90f * U) },
            burnt, new Vector3(0, -22f * U + 7f * U, 38f * U));

        // Sloped deflector face directly under the mount, tilted to vent exhaust.
        var deflector = new MeshInstance3D
        {
            Name            = "FlameDeflector",
            Mesh            = new BoxMesh { Size = new Vector3(30f * U, 2f * U, 40f * U) },
            Position        = new Vector3(0, -22f * U + 13f * U, 22f * U),
            RotationDegrees = new Vector3(28f, 0, 0),
        };
        deflector.SetSurfaceOverrideMaterial(0, burnt);
        AddChild(deflector);

        // Charred apron immediately around the mount footing.
        Spawn("ScorchApron", new CylinderMesh
            { TopRadius = 22f * U, BottomRadius = 22f * U, Height = 0.5f * U, RadialSegments = 32 },
            concDark, new Vector3(0, -22f * U + 6.1f * U, 0));

        // ── Open flame channel venting the exhaust out to +Z ──────────────
        // Two angled side walls forming a sloped concrete channel, and a long
        // open trough downstream of the deflector so the trench reads as a real
        // vent rather than a solid block.
        const float padY    = -22f * U + 6.5f * U;
        const float trenchZ0 = 18f * U;       // channel starts just past the mount
        const float trenchLen = 70f * U;       // runs well out to +Z
        const float wallH    = 9f * U;
        const float halfChan = 13f * U;        // half-width of the open channel

        foreach (var side in new[] { -1f, 1f })
        {
            var wall = new MeshInstance3D
            {
                Name            = side < 0 ? "TrenchWallL" : "TrenchWallR",
                Mesh            = new BoxMesh { Size = new Vector3(2.5f * U, wallH, trenchLen) },
                Position        = new Vector3(side * (halfChan + 1f * U),
                                              padY + wallH * 0.5f - 1f * U,
                                              trenchZ0 + trenchLen * 0.5f),
                RotationDegrees = new Vector3(0, 0, side * 14f),  // splay outward at top
            };
            wall.SetSurfaceOverrideMaterial(0, burnt);
            AddChild(wall);
        }

        // Charred channel floor between the walls (slightly below pad surface).
        Spawn("TrenchFloor", new BoxMesh
            { Size = new Vector3(halfChan * 2f, 1f * U, trenchLen) },
            burnt, new Vector3(0, padY - 0.5f * U, trenchZ0 + trenchLen * 0.5f));

        // Raised lip/berm at the far end where the exhaust exits the trench.
        Spawn("TrenchExitBerm", new BoxMesh
            { Size = new Vector3(halfChan * 2.4f, 5f * U, 4f * U) },
            concDark, new Vector3(0, padY + 1.5f * U, trenchZ0 + trenchLen));
    }

    // ── Coastal launch site: filled island, access roads and service marks ──
    private void BuildCoastalSite(StandardMaterial3D sandFill, StandardMaterial3D gravel,
                                  StandardMaterial3D asphalt, StandardMaterial3D tarmac,
                                  StandardMaterial3D concDark, StandardMaterial3D paint)
    {
        const float padY = GradeY;
        const float fillTop = padY - 0.08f * U;
        const float surfaceY = padY + 0.03f * U;

        // Broad compacted coastal fill under the concrete complex. This breaks
        // the "green field" read and gives the pad a Starbase-like industrial
        // island silhouette before the real Earth texture takes over in the far
        // distance.
        Spawn("CoastalFill", new BoxMesh { Size = new Vector3(360f * U, 0.65f * U, 300f * U) },
            sandFill, new Vector3(-8f * U, fillTop - 0.32f * U, 0));
        Spawn("GravelPadShoulder", new BoxMesh { Size = new Vector3(245f * U, 0.22f * U, 220f * U) },
            gravel, new Vector3(0, fillTop + 0.02f * U, 0));

        // The true-scale Earth patch sits at the surface under the vehicle and
        // can visually cover old below-grade pad slabs. These thin ground skins
        // sit just above that patch, with a centre opening so they do not cover
        // the OLM table or hold-down hardware.
        const float skinY = 0.08f * U;
        Spawn("SurfaceApronNorth", new BoxMesh { Size = new Vector3(190f * U, 0.10f * U, 62f * U) },
            tarmac, new Vector3(0, skinY, -61f * U));
        Spawn("SurfaceApronSouth", new BoxMesh { Size = new Vector3(190f * U, 0.10f * U, 62f * U) },
            tarmac, new Vector3(0, skinY, 61f * U));
        Spawn("SurfaceApronWest", new BoxMesh { Size = new Vector3(62f * U, 0.10f * U, 66f * U) },
            tarmac, new Vector3(-64f * U, skinY, 0));
        Spawn("SurfaceApronEast", new BoxMesh { Size = new Vector3(62f * U, 0.10f * U, 66f * U) },
            tarmac, new Vector3(64f * U, skinY, 0));
        Spawn("SurfaceFillWest", new BoxMesh { Size = new Vector3(70f * U, 0.10f * U, 250f * U) },
            sandFill, new Vector3(-145f * U, skinY - 0.01f * U, 0));
        Spawn("SurfaceFillEast", new BoxMesh { Size = new Vector3(70f * U, 0.10f * U, 250f * U) },
            sandFill, new Vector3(145f * U, skinY - 0.01f * U, 0));
        Spawn("SurfaceFillNorth", new BoxMesh { Size = new Vector3(250f * U, 0.10f * U, 58f * U) },
            sandFill, new Vector3(0, skinY - 0.01f * U, -128f * U));
        Spawn("SurfaceFillSouth", new BoxMesh { Size = new Vector3(250f * U, 0.10f * U, 58f * U) },
            sandFill, new Vector3(0, skinY - 0.01f * U, 128f * U));

        SpawnRot("SurfaceMainRoad", new BoxMesh { Size = new Vector3(18f * U, 0.08f * U, 330f * U) },
            asphalt, new Vector3(-84f * U, skinY + 0.04f * U, 20f * U), new Vector3(0, -7f, 0));
        SpawnRot("SurfaceTankRoad", new BoxMesh { Size = new Vector3(15f * U, 0.08f * U, 145f * U) },
            asphalt, new Vector3(54f * U, skinY + 0.045f * U, 42f * U), new Vector3(0, 88f, 0));

        for (int i = 1; i < 6; i++)
        {
            float off = (-90f + i * 30f) * U;
            Spawn($"SurfaceJointNorth{i}", new BoxMesh { Size = new Vector3(190f * U, 0.04f * U, 0.55f * U) },
                concDark, new Vector3(0, skinY + 0.07f * U, off - 61f * U));
            Spawn($"SurfaceJointSouth{i}", new BoxMesh { Size = new Vector3(190f * U, 0.04f * U, 0.55f * U) },
                concDark, new Vector3(0, skinY + 0.07f * U, off + 61f * U));
        }
        for (int i = 1; i < 5; i++)
        {
            float off = (-76f + i * 30f) * U;
            Spawn($"SurfaceJointWest{i}", new BoxMesh { Size = new Vector3(0.55f * U, 0.04f * U, 66f * U) },
                concDark, new Vector3(off - 64f * U, skinY + 0.07f * U, 0));
            Spawn($"SurfaceJointEast{i}", new BoxMesh { Size = new Vector3(0.55f * U, 0.04f * U, 66f * U) },
                concDark, new Vector3(off + 64f * U, skinY + 0.07f * U, 0));
        }

        // Low berms around the filled site, visible at pad/liftoff camera height.
        Spawn("NorthBerm", new BoxMesh { Size = new Vector3(340f * U, 2.2f * U, 5f * U) },
            sandFill, new Vector3(-8f * U, padY + 0.75f * U, -145f * U));
        Spawn("SouthBerm", new BoxMesh { Size = new Vector3(340f * U, 2.2f * U, 5f * U) },
            sandFill, new Vector3(-8f * U, padY + 0.75f * U, 145f * U));
        Spawn("WestBerm", new BoxMesh { Size = new Vector3(5f * U, 2.0f * U, 280f * U) },
            sandFill, new Vector3(-185f * U, padY + 0.65f * U, 0));

        // Service roads and paved access lanes. Slight rotations avoid a toy-like
        // grid while still reading clearly from the launch camera.
        SpawnRot("MainAccessRoad", new BoxMesh { Size = new Vector3(18f * U, 0.18f * U, 360f * U) },
            asphalt, new Vector3(-84f * U, surfaceY, 18f * U), new Vector3(0, -7f, 0));
        SpawnRot("TankFarmServiceRoad", new BoxMesh { Size = new Vector3(16f * U, 0.18f * U, 150f * U) },
            asphalt, new Vector3(52f * U, surfaceY + 0.01f * U, 38f * U), new Vector3(0, 88f, 0));
        SpawnRot("TowerServiceRoad", new BoxMesh { Size = new Vector3(13f * U, 0.18f * U, 120f * U) },
            asphalt, new Vector3(-47f * U, surfaceY + 0.01f * U, -35f * U), new Vector3(0, -32f, 0));

        // Painted centre and hold-short marks. Thin boxes keep the cost low and
        // add scale cues when the vehicle lifts off through smoke.
        for (int i = 0; i < 13; i++)
        {
            float z = (-145f + i * 24f) * U;
            SpawnRot($"AccessCenterLine{i}", new BoxMesh { Size = new Vector3(0.7f * U, 0.06f * U, 9f * U) },
                paint, new Vector3(-84f * U, surfaceY + 0.05f * U, z + 18f * U), new Vector3(0, -7f, 0));
        }
        for (int i = 0; i < 6; i++)
        {
            SpawnRot($"HoldShortStripe{i}", new BoxMesh { Size = new Vector3(2.0f * U, 0.07f * U, 18f * U) },
                paint, new Vector3((-92f + i * 3.2f) * U, surfaceY + 0.06f * U, -58f * U),
                new Vector3(0, 83f, 0));
        }

        // Subtle patched slabs around the main apron so the concrete reads as
        // poured and repaired instead of a single procedural plate.
        var patches = new (float x, float z, float sx, float sz, float yaw)[]
        {
            (-52f, -62f, 26f, 14f,  2f), (58f, -48f, 22f, 18f, -4f),
            (-64f,  40f, 18f, 22f, -3f), (42f,  68f, 28f, 12f,  5f),
            (  8f, -78f, 32f, 10f,  0f),
        };
        foreach (var (x, z, sx, sz, yaw) in patches)
        {
            SpawnRot("ConcreteRepairPatch", new BoxMesh { Size = new Vector3(sx * U, 0.08f * U, sz * U) },
                concDark, new Vector3(x * U, surfaceY + 0.02f * U, z * U), new Vector3(0, yaw, 0));
        }

        // Water-deluge outlets around the OLM deck: small dark nozzles plus a
        // feed ring on the pad surface. They show why smoke/steam blooms from
        // around the mount during ignition.
        Spawn("DelugePadRing", new TorusMesh
            { InnerRadius = 13f * U, OuterRadius = 14.2f * U, RingSegments = 32, Rings = 6 },
            concDark, new Vector3(0, surfaceY + 0.12f * U, 0));
        for (int i = 0; i < 16; i++)
        {
            float a = i * Mathf.Tau / 16f;
            SpawnRot($"DelugeOutlet{i}", new BoxMesh { Size = new Vector3(1.4f * U, 0.6f * U, 2.4f * U) },
                concDark,
                new Vector3(13.8f * U * Mathf.Cos(a), surfaceY + 0.35f * U, 13.8f * U * Mathf.Sin(a)),
                new Vector3(0, -Mathf.RadToDeg(a), 0));
        }
    }

    // ── Wide weathered launch apron / tarmac with panels + scorch zones ───
    private void BuildLaunchApron(StandardMaterial3D tarmac, StandardMaterial3D concDark,
                                  StandardMaterial3D scorch, StandardMaterial3D burnt)
    {
        // The apron sits flush with the pad surface so the complex reads as
        // standing on a real spaceport surface, not bare ground.
        const float padY   = -22f * U + 6.5f * U;
        const float apron  = 180f * U;        // ~180 m square tarmac
        const float topY   = padY + 0.05f * U;

        // Main weathered concrete slab.
        Spawn("ApronSlab", new BoxMesh { Size = new Vector3(apron, 1f * U, apron) },
            tarmac, new Vector3(0, topY - 0.5f * U, 0));

        // Expansion-joint / panel lines: thin darker strips on a grid so the
        // surface reads as cast concrete panels rather than one flat colour.
        const int   panels   = 9;             // grid divisions
        const float jointW   = 0.5f * U;      // thin line width
        const float surfaceY = topY + 0.02f * U;
        float step = apron / panels;
        float half = apron * 0.5f;
        for (int i = 1; i < panels; i++)
        {
            float off = -half + i * step;
            // Line running along Z (constant X).
            Spawn($"JointX{i}", new BoxMesh { Size = new Vector3(jointW, 0.1f * U, apron) },
                concDark, new Vector3(off, surfaceY, 0));
            // Line running along X (constant Z).
            Spawn($"JointZ{i}", new BoxMesh { Size = new Vector3(apron, 0.1f * U, jointW) },
                concDark, new Vector3(0, surfaceY, off));
        }

        // Radiating blast/scorch stains fanning out from the mount centre — a
        // few thin charred wedges (long boxes) at angles, darkening toward the
        // exhaust vent direction (+Z).
        var streaks = new (float ang, float len, StandardMaterial3D mat)[]
        {
            ( 90f, 78f * U, burnt),   // straight down the flame trench
            ( 60f, 52f * U, scorch),
            (120f, 52f * U, scorch),
            ( 35f, 40f * U, scorch),
            (145f, 40f * U, scorch),
            (  0f, 34f * U, scorch),
            (180f, 34f * U, scorch),
            (270f, 30f * U, scorch),  // back side, lighter reach
        };
        foreach (var (angDeg, len, mat) in streaks)
        {
            float a   = Mathf.DegToRad(angDeg);
            float mid = 18f * U + len * 0.5f;   // start outside the scorch apron
            var streak = new MeshInstance3D
            {
                Name            = $"Scorch{(int)angDeg}",
                Mesh            = new BoxMesh { Size = new Vector3(len, 0.12f * U, 9f * U) },
                Position        = new Vector3(mid * Mathf.Cos(a), surfaceY + 0.01f * U,
                                              mid * Mathf.Sin(a)),
                RotationDegrees = new Vector3(0, -angDeg, 0),
            };
            streak.SetSurfaceOverrideMaterial(0, mat);
            AddChild(streak);
        }
    }

    // ── Propellant lines, GSE blockhouse and water-deluge tower ───────────
    private void BuildGroundSupport(StandardMaterial3D insul, StandardMaterial3D steel,
                                    StandardMaterial3D darkSteel, StandardMaterial3D concrete,
                                    StandardMaterial3D concDark)
    {
        const float padY = GradeY;

        // ── Propellant pipe runs from the tank farm toward the OLM ─────────
        // The tank farm sits near (+45,+45). Run a couple of insulated lines on
        // low pipe-rack supports angling in toward the mount QD side.
        var pipeStart = new Vector3(40f * U, padY, 40f * U);
        var pipeEnd   = new Vector3(13f * U, padY, 13f * U);
        Vector3 d     = pipeEnd - pipeStart;
        float   run   = new Vector2(d.X, d.Z).Length();
        float   yaw   = Mathf.RadToDeg(Mathf.Atan2(d.Z, d.X));
        Vector3 pmid  = (pipeStart + pipeEnd) * 0.5f;

        foreach (var (lane, tag) in new[] { (-1.4f * U, "LOX"), (1.4f * U, "CH4") })
        {
            // Perpendicular offset so the two lines run parallel.
            float ox =  Mathf.Sin(Mathf.Atan2(d.Z, d.X)) * lane;
            float oz = -Mathf.Cos(Mathf.Atan2(d.Z, d.X)) * lane;
            var pipe = new MeshInstance3D
            {
                Name            = $"Pipe{tag}",
                Mesh            = new CylinderMesh
                    { TopRadius = 0.9f * U, BottomRadius = 0.9f * U, Height = run, RadialSegments = 10 },
                Position        = new Vector3(pmid.X + ox, padY + 1.6f * U, pmid.Z + oz),
                // Cylinder default axis is +Y; lay it down along the run direction.
                RotationDegrees = new Vector3(0, -yaw, 90f),
            };
            pipe.SetSurfaceOverrideMaterial(0, insul);
            AddChild(pipe);
        }

        // Low pipe-rack support posts under the lines.
        int racks = 5;
        for (int i = 1; i < racks; i++)
        {
            float t = i / (float)racks;
            Vector3 p = pipeStart.Lerp(pipeEnd, t);
            Spawn($"PipeRack{i}", new BoxMesh { Size = new Vector3(4.5f * U, 1.6f * U, 0.6f * U) },
                steel, new Vector3(p.X, padY + 0.8f * U, p.Z));
        }

        // ── Deluge header tank and continuous high-flow pipe route ─────
        // The actual post-2023 system is dominated by ground-level storage and a
        // pressurised manifold. This compact header tank is deliberately not the
        // former oversized water-tower silhouette.
        var delugePos = new Vector3(52f * U, padY, -22f * U);
        const float delH = 18f * U, delR = 5f * U, standH = 6f * U;
        // Support stand legs.
        for (int i = 0; i < 4; i++)
        {
            float a  = i * Mathf.Tau / 4f + Mathf.Pi / 4f;
            float lx = delugePos.X + Mathf.Cos(a) * delR * 0.8f;
            float lz = delugePos.Z + Mathf.Sin(a) * delR * 0.8f;
            Spawn($"DelugeLeg{i}", new BoxMesh { Size = new Vector3(0.7f * U, standH, 0.7f * U) },
                steel, new Vector3(lx, padY + standH * 0.5f, lz));
        }
        Spawn("DelugeTank", new CylinderMesh
            { TopRadius = delR, BottomRadius = delR, Height = delH, RadialSegments = 20 },
            insul, new Vector3(delugePos.X, padY + standH + delH * 0.5f, delugePos.Z));
        var delDome = new MeshInstance3D
        {
            Name     = "DelugeDome",
            Mesh     = new SphereMesh
                { Radius = delR, Height = delR, IsHemisphere = true, RadialSegments = 20, Rings = 7 },
            Position = new Vector3(delugePos.X, padY + standH + delH, delugePos.Z),
        };
        delDome.SetSurfaceOverrideMaterial(0, insul);
        AddChild(delDome);
        Vector3 tankOutlet = new(delugePos.X, padY + standH + 1.2f * U, delugePos.Z);
        Vector3 pumpInlet = new(37f * U, padY + 1.2f * U, -22f * U);
        Vector3 manifold = new(15f * U, padY + 1.2f * U, -10f * U);
        Vector3 plateFeed = new(7f * U, padY + 0.55f * U, -4f * U);
        AddPipeBetween("DelugeDowncomer", tankOutlet, pumpInlet, 0.65f * U, steel);
        AddPipeBetween("DelugeMain", pumpInlet, manifold, 0.72f * U, steel);
        AddPipeBetween("DelugePlateFeed", manifold, plateFeed, 0.60f * U, steel);

        // ── A couple of horizontal GSE / nitrogen bullet tanks near the farm ─
        foreach (var (zoff, tag) in new[] { (0f, "A"), (8f * U, "B") })
        {
            var bullet = new MeshInstance3D
            {
                Name            = $"GseBullet{tag}",
                Mesh            = new CylinderMesh
                    { TopRadius = 2.2f * U, BottomRadius = 2.2f * U, Height = 16f * U, RadialSegments = 14 },
                Position        = new Vector3(66f * U, padY + 2.5f * U, 30f * U + zoff),
                RotationDegrees = new Vector3(0, 0, 90f),  // lay horizontal along X
            };
            bullet.SetSurfaceOverrideMaterial(0, insul);
            AddChild(bullet);
            // Saddle supports.
            Spawn($"GseSaddle{tag}1", new BoxMesh { Size = new Vector3(1f * U, 2.5f * U, 3f * U) },
                steel, new Vector3(60f * U, padY + 1.2f * U, 30f * U + zoff));
            Spawn($"GseSaddle{tag}2", new BoxMesh { Size = new Vector3(1f * U, 2.5f * U, 3f * U) },
                steel, new Vector3(72f * U, padY + 1.2f * U, 30f * U + zoff));
        }

        // ── Cable / utility tray running from the support campus toward the tower ──
        // Elevated tray on short posts (reads as the buried-run riser bringing
        // power and data from the control building to the OLM/OLIT).
        var trayStart = new Vector3(-45f * U, padY, 45f * U);
        var trayEnd   = new Vector3(-30f * U, padY, 6f * U);
        Vector3 td    = trayEnd - trayStart;
        float trayRun = new Vector2(td.X, td.Z).Length();
        float trayYaw = Mathf.RadToDeg(Mathf.Atan2(td.Z, td.X));
        Vector3 tmid  = (trayStart + trayEnd) * 0.5f;
        var tray = new MeshInstance3D
        {
            Name            = "CableTray",
            Mesh            = new BoxMesh { Size = new Vector3(trayRun, 0.5f * U, 1.4f * U) },
            Position        = new Vector3(tmid.X, padY + 1.4f * U, tmid.Z),
            RotationDegrees = new Vector3(0, -trayYaw, 0),
        };
        tray.SetSurfaceOverrideMaterial(0, darkSteel);
        AddChild(tray);
        int trayPosts = 5;
        for (int i = 0; i <= trayPosts; i++)
        {
            Vector3 p = trayStart.Lerp(trayEnd, i / (float)trayPosts);
            Spawn($"TrayPost{i}", new BoxMesh { Size = new Vector3(0.5f * U, 1.4f * U, 0.5f * U) },
                steel, new Vector3(p.X, padY + 0.7f * U, p.Z));
        }

        // A couple of short vertical GSE bottle tanks near the farm (N2/He).
        foreach (var (xoff, tag) in new[] { (0f, "X"), (7f * U, "Y") })
        {
            Spawn($"GseBottle{tag}", new CylinderMesh
                { TopRadius = 2.0f * U, BottomRadius = 2.0f * U, Height = 11f * U, RadialSegments = 16 },
                insul, new Vector3(58f * U + xoff, padY + 5.5f * U, 12f * U));
        }
    }

    // ── Orbital Launch Mount (OLM): ring table on splayed legs ────────────
    private void BuildOrbitalLaunchMount(StandardMaterial3D steel, StandardMaterial3D conc)
    {
        // The booster base sits at y=0; engines fire down through the centre.
        // OLM table top should land just under the booster base. Table is ~20 m
        // (≈7 units) outer diameter with a centre hole the engines clear.
        float tableTopY         = VehicleInterfaceY - 0.6f * U;
        const float tableThick  = 4f * U;                    // table deck thickness
        const float outerR      = 10.5f * U;                 // ~21 m outer diameter
        const float innerR      = VesselBodyR + 0.06f;       // ~9.2 m Ø (was legacy 7.2 m)
        float tableMidY = tableTopY - tableThick * 0.5f;

        // Steel ring deck — built as an annulus from a tube of trapezoid segments
        // so the booster engines fire through the open centre.
        const int segs = 24;
        float ringMidR = (outerR + innerR) * 0.5f;
        float ringW    = outerR - innerR;
        for (int i = 0; i < segs; i++)
        {
            float a = i * Mathf.Tau / segs;
            var seg = new MeshInstance3D
            {
                Name            = $"OLMRing{i}",
                Mesh            = new BoxMesh
                    { Size = new Vector3(ringMidR * Mathf.Tau / segs * 1.05f, tableThick, ringW) },
                Position        = new Vector3(ringMidR * Mathf.Cos(a), tableMidY, ringMidR * Mathf.Sin(a)),
                RotationDegrees = new Vector3(0, -Mathf.RadToDeg(a), 0),
            };
            seg.SetSurfaceOverrideMaterial(0, steel);
            AddChild(seg);
        }

        // Segmented outer and inner skirt panels preserve the open engine throat. Godot's
        // CylinderMesh is capped/solid and previously filled the hole it was meant to frame.
        for (int i = 0; i < segs; i++)
        {
            float a = (i + 0.5f) * Mathf.Tau / segs;
            float panelW = outerR * Mathf.Tau / segs * 1.03f;
            SpawnRot($"OLMOuterSkirt{i}", new BoxMesh
                { Size = new Vector3(panelW, 7f * U, 0.45f * U) }, steel,
                new Vector3(outerR * Mathf.Cos(a), tableTopY - tableThick - 3.5f * U,
                    outerR * Mathf.Sin(a)), new Vector3(0, -Mathf.RadToDeg(a), 0));
            // Open well: a solid inner skirt boxed the 33-Raptor column inside a
            // steel bucket, so pad cameras saw a dry stack. Keep sparse columns.
            if (i % 4 == 0)
                SpawnRot($"OLMWellColumn{i}", new BoxMesh
                    { Size = new Vector3(0.55f * U, 6f * U, 0.55f * U) }, steel,
                    new Vector3(innerR * Mathf.Cos(a), tableTopY - tableThick - 3f * U,
                        innerR * Mathf.Sin(a)), new Vector3(0, -Mathf.RadToDeg(a), 0));
        }

        // ── Hold-down clamps + QD plate hardware around the centre hole ───────
        // Twenty clamps that carry the booster by its skirt edge, 2.75 m above the engine exits,
        // plus a few taller stanchions reading as the booster QD / shielding pylons. A held
        // vehicle stands the 1 m site altitude below the interface (Vessel.GroundOffset).
        const int clamps = 20;
        for (int i = 0; i < clamps; i++)
        {
            float a  = i * Mathf.Tau / clamps;
            float cr = innerR + 0.32f;
            Vector3 turn = new(0, -Mathf.RadToDeg(a), 0);
            float postH = VehicleInterfaceY + 1.75f * U - tableTopY;
            SpawnRot($"HoldDownClamp{i}", new BoxMesh { Size = new Vector3(0.9f * U, postH, 0.7f * U) },
                conc, new Vector3(cr * Mathf.Cos(a), tableTopY + postH * 0.5f, cr * Mathf.Sin(a)), turn);
            float hookR = VesselBodyR + 0.3f * U, hookY = tableTopY + postH - 0.2f * U;
            SpawnRot($"HoldDownClampHook{i}", new BoxMesh { Size = new Vector3(0.9f * U, 0.4f * U, 0.5f * U) },
                conc, new Vector3(hookR * Mathf.Cos(a), hookY, hookR * Mathf.Sin(a)), turn);
        }

        // Booster Quick-Disconnect (BQD) shield mast rising from the deck on the
        // tower side — the tall housing the booster plugs into at lift-off.
        Spawn("BQDMast", new BoxMesh { Size = new Vector3(2.4f * U, 16f * U, 3.0f * U) },
            steel, new Vector3(-(innerR + 1.6f * U), tableTopY + 8f * U, 0));
        Spawn("BQDHead", new BoxMesh { Size = new Vector3(3.2f * U, 2.6f * U, 3.8f * U) },
            conc, new Vector3(-(innerR + 1.6f * U), tableTopY + 15f * U, 0));

        // ── Water-cooled steel flame deflector plate beneath the centre hole ──
        // A heavy plate slung under the table that the booster exhaust strikes,
        // sitting above the concrete trench. Reads as the steel "shower head".
        // Water-cooled showerhead: an annular ring, not a solid lid that hid the flame.
        Spawn("DeflectorRing", new TorusMesh
        {
            InnerRadius = innerR * 0.20f,
            OuterRadius = innerR * 0.70f,
            RingSegments = 28,
            Rings = 10,
        }, steel, new Vector3(0, GradeY + 0.8f * U, 0));
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.Tau / 8f;
            SpawnRot($"DeflectorRib{i}", new BoxMesh
                { Size = new Vector3(innerR * 1.15f, 0.35f * U, 0.45f * U) }, steel,
                new Vector3(0, GradeY + 0.8f * U, 0),
                new Vector3(0, -Mathf.RadToDeg(a), 0));
        }

        // ── Splayed support legs (~6, ~20 m tall) ─────────────────────────
        // Legs run from under the table skirt down to the pad footing, splayed
        // outward at the base. Footing is at the scorch-apron level.
        const int legCount = 6;
        float legTopY = tableTopY - tableThick - 1f * U;
        const float legBotY = GradeY;                         // shared grade datum
        float legLen        = legTopY - legBotY;             // ~20 m
        const float legTopR = outerR - 1.5f * U;             // attach under skirt
        const float legBotR = outerR + 2.5f * U;             // splayed out at base

        for (int i = 0; i < legCount; i++)
        {
            float a    = i * Mathf.Tau / legCount + Mathf.Pi / legCount;
            float cos  = Mathf.Cos(a);
            float sin  = Mathf.Sin(a);
            float topX = legTopR * cos, topZ = legTopR * sin;
            float botX = legBotR * cos, botZ = legBotR * sin;
            float midX = (topX + botX) * 0.5f;
            float midZ = (topZ + botZ) * 0.5f;
            float midY = (legTopY + legBotY) * 0.5f;

            // Lean angle of the splayed leg.
            float dr   = legBotR - legTopR;
            float lean = Mathf.Atan2(dr, legLen);            // tilt outward

            var leg = new MeshInstance3D
            {
                Name            = $"OLMLeg{i}",
                Mesh            = new BoxMesh
                    { Size = new Vector3(1.8f * U, legLen + 1.5f * U, 1.8f * U) },
                Position        = new Vector3(midX, midY, midZ),
                RotationDegrees = new Vector3(
                    Mathf.RadToDeg(lean) * sin,
                    -Mathf.RadToDeg(a),
                    -Mathf.RadToDeg(lean) * cos),
            };
            leg.SetSurfaceOverrideMaterial(0, steel);
            AddChild(leg);

            // Concrete footing pad at the base of each leg.
            Spawn($"LegFoot{i}", new BoxMesh { Size = new Vector3(4f * U, 1.5f * U, 4f * U) },
                conc, new Vector3(botX, legBotY + 0.5f * U, botZ));
        }

        // Cross-bracing ring tying the legs together mid-height.
        for (int i = 0; i < legCount; i++)
        {
            float a0 = i * Mathf.Tau / legCount + Mathf.Pi / legCount;
            float a1 = (i + 1) * Mathf.Tau / legCount + Mathf.Pi / legCount;
            float braceR = (legTopR + legBotR) * 0.5f;
            float x0 = braceR * Mathf.Cos(a0), z0 = braceR * Mathf.Sin(a0);
            float x1 = braceR * Mathf.Cos(a1), z1 = braceR * Mathf.Sin(a1);
            float mx = (x0 + x1) * 0.5f, mz = (z0 + z1) * 0.5f;
            float len = Mathf.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
            float ang = Mathf.Atan2(z1 - z0, x1 - x0);
            var brace = new MeshInstance3D
            {
                Name            = $"OLMBrace{i}",
                Mesh            = new BoxMesh { Size = new Vector3(len, 0.8f * U, 0.8f * U) },
                Position        = new Vector3(mx, (legTopY + legBotY) * 0.5f, mz),
                RotationDegrees = new Vector3(0, -Mathf.RadToDeg(ang), 0),
            };
            brace.SetSurfaceOverrideMaterial(0, steel);
            AddChild(brace);
        }

        // A second, lower bracing ring near the footing so the legs read as a
        // proper braced frame, plus diagonal kickers between the two rings.
        for (int i = 0; i < legCount; i++)
        {
            float a0 = i * Mathf.Tau / legCount + Mathf.Pi / legCount;
            float a1 = (i + 1) * Mathf.Tau / legCount + Mathf.Pi / legCount;
            float braceR = legBotR - 0.5f * U;
            float bY = legBotY + 4f * U;
            float x0 = braceR * Mathf.Cos(a0), z0 = braceR * Mathf.Sin(a0);
            float x1 = braceR * Mathf.Cos(a1), z1 = braceR * Mathf.Sin(a1);
            float mx = (x0 + x1) * 0.5f, mz = (z0 + z1) * 0.5f;
            float len = Mathf.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
            float ang = Mathf.Atan2(z1 - z0, x1 - x0);
            var brace = new MeshInstance3D
            {
                Name            = $"OLMBraceLo{i}",
                Mesh            = new BoxMesh { Size = new Vector3(len, 0.7f * U, 0.7f * U) },
                Position        = new Vector3(mx, bY, mz),
                RotationDegrees = new Vector3(0, -Mathf.RadToDeg(ang), 0),
            };
            brace.SetSurfaceOverrideMaterial(0, steel);
            AddChild(brace);
        }

        // Insulated propellant feed manifold ring slung under the table deck.
        Spawn("OLMFeedRing", new TorusMesh
            { InnerRadius = innerR + 1.0f * U, OuterRadius = innerR + 2.0f * U, RingSegments = 24, Rings = 8 },
            steel, new Vector3(0, tableTopY - tableThick - 1.5f * U, 0));
    }

    // ── Mechazilla: tall square lattice integration tower + chopstick arms ─
    private void BuildMechazillaTower(StandardMaterial3D steel, StandardMaterial3D darkSteel)
    {
        // ~145 m tall (~52 units), square cross-section ~12 m, set ~35 m to one
        // side of the OLM so the booster clears it.
        float towerH          = (float)Spec.OlitHeight * U;
        const float towerW     = 12f * U;
        const float baseY      = GradeY;
        float towerX           = (float)Spec.OlitEast * U;
        const float towerZ     = 0f;
        const float halfW      = towerW * 0.5f;

        Vector3 center = new(towerX, baseY + towerH * 0.5f, towerZ);

        // Four vertical corner columns.
        float[] cx = { -halfW,  halfW,  halfW, -halfW };
        float[] cz = { -halfW, -halfW,  halfW,  halfW };
        for (int c = 0; c < 4; c++)
        {
            Spawn($"TowerCol{c}", new BoxMesh { Size = new Vector3(1.2f * U, towerH, 1.2f * U) },
                _latticeMat, new Vector3(towerX + cx[c], center.Y, towerZ + cz[c]));
        }

        // Horizontal + diagonal lattice bracing every few metres up each face.
        const int levels = 22;
        float dy = towerH / levels;
        for (int l = 0; l <= levels; l++)
        {
            float y = baseY + l * dy;
            // Horizontal ring beams across the 4 faces.
            AddBeam($"TLatXn{l}", new Vector3(towerX, y, towerZ - halfW), towerW, 0, true);
            AddBeam($"TLatXp{l}", new Vector3(towerX, y, towerZ + halfW), towerW, 0, true);
            AddBeam($"TLatZn{l}", new Vector3(towerX - halfW, y, towerZ), towerW, 0, false);
            AddBeam($"TLatZp{l}", new Vector3(towerX + halfW, y, towerZ), towerW, 0, false);

            // Diagonal cross braces on the two side faces (cheap X look).
            if (l < levels)
            {
                float diagLen = Mathf.Sqrt(towerW * towerW + dy * dy);
                float diagAng = Mathf.RadToDeg(Mathf.Atan2(dy, towerW));
                AddDiag($"TDiagN{l}", new Vector3(towerX, y + dy * 0.5f, towerZ - halfW),
                    diagLen, diagAng, true);
                AddDiag($"TDiagS{l}", new Vector3(towerX, y + dy * 0.5f, towerZ + halfW),
                    diagLen, diagAng, true);
            }
        }

        // ── Solid utility / elevator spine running up the back (-X) face ──────
        // The real OLIT has a clad service core; here a slim solid box column on
        // the back face reads as the elevator + cable spine against the lattice.
        Spawn("TowerSpine", new BoxMesh
            { Size = new Vector3(2.0f * U, towerH * 0.96f, towerW * 0.7f) },
            darkSteel, new Vector3(towerX - halfW - 0.6f * U, baseY + towerH * 0.5f, towerZ));

        // Broad dark service cladding is a defining feature of the operational
        // integration tower. It is painted panel, not the same metal as the
        // lattice, so the bays stay readable against the booster.
        var clad = Mat(new Color(0.16f, 0.16f, 0.17f), 0.84f, 0.05f);
        for (int zone = 0; zone < 3; zone++)
        {
            float panelH = towerH * 0.275f;
            float panelY = baseY + towerH * (0.17f + zone * 0.315f);
            Spawn($"OlitCladdingBack{zone}", new BoxMesh
                { Size = new Vector3(0.32f * U, panelH, towerW * 0.88f) }, clad,
                new Vector3(towerX - halfW - 0.20f * U, panelY, towerZ));
            Spawn($"OlitCladdingNorth{zone}", new BoxMesh
                { Size = new Vector3(towerW * 0.78f, panelH, 0.30f * U) }, clad,
                new Vector3(towerX - 0.6f * U, panelY, towerZ - halfW - 0.18f * U));
            Spawn($"OlitCladdingSouth{zone}", new BoxMesh
                { Size = new Vector3(towerW * 0.78f, panelH, 0.30f * U) }, clad,
                new Vector3(towerX - 0.6f * U, panelY, towerZ + halfW + 0.18f * U));
        }

        // Clad service-section panels at a few levels on the front face so the
        // tower isn't pure open lattice (equipment rooms / cable trays).
        for (int p = 0; p < 4; p++)
        {
            float py = baseY + towerH * (0.18f + p * 0.22f);
            Spawn($"TowerPanel{p}", new BoxMesh
                { Size = new Vector3(0.4f * U, towerH * 0.16f, towerW * 0.8f) },
                clad, new Vector3(towerX + halfW + 0.3f * U, py, towerZ));
        }

        // ── Perimeter walkways / railings at several work levels ──────────────
        for (int w = 1; w <= 5; w++)
        {
            float wy = baseY + towerH * (w / 6f);
            float ext = halfW + 1.2f * U;
            // Four railing rails ringing the tower (thin beams).
            AddBeam($"WalkXn{w}", new Vector3(towerX, wy, towerZ - ext), towerW + 2.4f * U, 0, true);
            AddBeam($"WalkXp{w}", new Vector3(towerX, wy, towerZ + ext), towerW + 2.4f * U, 0, true);
            AddBeam($"WalkZn{w}", new Vector3(towerX - ext, wy, towerZ), towerW + 2.4f * U, 0, false);
            AddBeam($"WalkZp{w}", new Vector3(towerX + ext, wy, towerZ), towerW + 2.4f * U, 0, false);
            // Thin grating deck.
            Spawn($"WalkDeck{w}", new BoxMesh
                { Size = new Vector3(towerW + 2.2f * U, 0.15f * U, towerW + 2.2f * U) },
                darkSteel, new Vector3(towerX, wy - 0.6f * U, towerZ));
        }

        // Structural cap remains inside the FAA 480 ft tower envelope.
        Spawn("TowerCap", new BoxMesh { Size = new Vector3(towerW + 1.5f * U, 5f * U, towerW + 1.5f * U) },
            darkSteel, new Vector3(towerX, baseY + towerH - 2.5f * U, towerZ));
        float rodHeight = (float)Spec.LightningRodHeight * U;
        Spawn("OlitLightningRod", new CylinderMesh
            { TopRadius = 0.08f * U, BottomRadius = 0.28f * U,
                Height = rodHeight, RadialSegments = 8 }, steel,
            new Vector3(towerX, baseY + towerH + rodHeight * 0.5f, towerZ));

        // ── Chopstick catch arms (two horizontal arms partway up) ─────────
        // Built at the idle carriage height; SetCatchCarriageHeightM rides the assembly
        // up to the catch height of the vehicle being caught. They point toward the OLM (+X).
        int carriageFirstChild = GetChildCount();
        BuildChopstickArms(towerX, towerZ, halfW, baseY, darkSteel, steel);
        for (int i = carriageFirstChild; i < GetChildCount(); i++)
            if (GetChild(i) is Node3D carriageNode)
                _carriageNodes.Add((carriageNode, carriageNode.Position.Y));

        BuildTowerServiceDetails(towerX, towerZ, halfW, baseY, towerH, steel, darkSteel);

    }

    private void BuildChopstickArms(float towerX, float towerZ, float halfW, float baseY,
                                    StandardMaterial3D armMat, StandardMaterial3D pivotMat)
    {
        const float padTopM = 1.8f;                          // pads above the arm centreline
        // The pins rest on the pads, so it is their top that stands at the carriage height.
        float armY   = ((float)Spec.ArmHeightM - padTopM) * U;
        float armLen = (float)Spec.ArmReachM * U;            // reconstruction estimate
        float armGap = (float)Spec.ArmGapM * U;              // half-spacing either side
        float armBaseX      = towerX + halfW;                // arms exit the +X face toward OLM
        float armMidX       = armBaseX + armLen * 0.5f;
        _towerCenterZ = towerZ;

        // Carriage that rides up/down the tower (the arms' mount).
        Spawn("ArmCarriage", new BoxMesh
            { Size = new Vector3(3f * U, 10f * U, halfW * 2f + 3f * U) },
            armMat, new Vector3(armBaseX, baseY + armY, towerZ));

        // Two parallel chopstick arms.
        foreach (var (zoff, tag) in new[] { (-armGap, "L"), (armGap, "R") })
        {
            var chopstick = Spawn($"Chopstick{tag}", new BoxMesh
                { Size = new Vector3(armLen, 2.5f * U, 2.5f * U) },
                armMat, new Vector3(armMidX, baseY + armY, towerZ + zoff));

            // Cradle pad on the inner top edge of each arm.
            var pad = Spawn($"ChopstickPad{tag}", new BoxMesh
                { Size = new Vector3(armLen * 0.7f, 0.6f * U, 1.1f * U) },
                pivotMat, new Vector3(armMidX, baseY + armY + (padTopM - 0.3f) * U,
                    towerZ + zoff + (zoff < 0 ? 0.9f * U : -0.9f * U)));

            // Dark elastomer/rub rail below the pad and nose roller at the catch end. These
            // small high-contrast shapes make the arms read as catch hardware,
            // not just two rectangular beams.
            var rubRail = Spawn($"ChopstickRubRail{tag}", new BoxMesh
                { Size = new Vector3(armLen * 0.58f, 0.35f * U, 0.45f * U) },
                armMat, new Vector3(armMidX + armLen * 0.08f, baseY + armY + 0.9f * U,
                    towerZ + zoff + (zoff < 0 ? 1.225f * U : -1.225f * U)));
            var roller = new MeshInstance3D
            {
                Name            = $"ChopstickNoseRoller{tag}",
                Mesh            = new CylinderMesh
                    { TopRadius = 0.75f * U, BottomRadius = 0.75f * U, Height = 2.0f * U, RadialSegments = 10 },
                Position        = new Vector3(armBaseX + armLen - 1.4f * U, baseY + armY + 1.0f * U, towerZ + zoff),
                RotationDegrees = new Vector3(90f, 0, 0),
            };
            roller.SetSurfaceOverrideMaterial(0, pivotMat);
            AddChild(roller);

            // Catch feedback: these four meshes are the ones that visibly "close" on a
            // caught ship (see UpdateChopstickCatchFeedback). Struts/cables/carriage stay
            // put — animating every part of the assembly for a cosmetic tween isn't worth
            // the complexity this pass.
            foreach (var node in new Node3D[] { chopstick, pad, rubRail, roller })
                _chopstickArmNodes.Add((node, node.Position.Z - towerZ));
        }

        // Tilt linkage struts from the carriage out to the arm tips.
        foreach (var zoff in new[] { -armGap, armGap })
        {
            var strut = new MeshInstance3D
            {
                Name            = $"ArmStrut{(zoff < 0 ? "L" : "R")}",
                Mesh            = new BoxMesh { Size = new Vector3(armLen * 0.9f, 1.2f * U, 1.2f * U) },
                Position        = new Vector3(armMidX, baseY + armY + 5f * U, towerZ + zoff * 1.25f), // clear of the flaps
                RotationDegrees = new Vector3(0, 0, -10f),
            };
            strut.SetSurfaceOverrideMaterial(0, armMat);
            AddChild(strut);
        }

        var cableMat = Mat(new Color(0.06f, 0.06f, 0.07f), 0.9f, 0.35f);
        foreach (var zoff in new[] { -armGap, armGap })
        {
            Vector3 towerSheave = new(towerX + halfW, baseY + 94f * U, towerZ + zoff);
            Vector3 armTip      = new(armBaseX + armLen - 2f * U, baseY + armY + 4.5f * U, towerZ + zoff);
            AddCable($"CatchLiftCable{(zoff < 0 ? "L" : "R")}", towerSheave, armTip, cableMat);
        }
    }

    private void BuildTowerServiceDetails(float towerX, float towerZ, float halfW, float baseY, float towerH,
                                          StandardMaterial3D steel, StandardMaterial3D darkSteel)
    {
        var blackRubber = Mat(new Color(0.025f, 0.025f, 0.030f), 0.75f, 0.25f);
        var caution     = Mat(new Color(0.78f, 0.62f, 0.16f), 0.82f, 0.0f);
        var cableMat    = Mat(new Color(0.055f, 0.055f, 0.065f), 0.86f, 0.25f);

        // Vertical rails where the catch-arm carriage rides, plus small sheave
        // boxes near the top. These are very visible in side pad shots.
        float railY = baseY + towerH * 0.48f;
        float railH = towerH * 0.78f;
        for (int i = 0; i < 2; i++)
        {
            float z = towerZ + (i == 0 ? -4.0f * U : 4.0f * U);
            Spawn($"CarriageRail{i}", new BoxMesh { Size = new Vector3(0.55f * U, railH, 0.45f * U) },
                blackRubber, new Vector3(towerX + halfW + 0.75f * U, railY, z));
            Spawn($"CarriageSheave{i}", new BoxMesh { Size = new Vector3(1.6f * U, 1.4f * U, 1.6f * U) },
                steel, new Vector3(towerX + halfW + 0.9f * U, baseY + towerH * 0.86f, z));
        }

        // Ship quick-disconnect arm at upper-stage height. It reaches toward the
        // leeward side of the Ship but stops short of the hull so it does not
        // visually intersect the rocket.
        float sqdY = baseY + 108f * U;
        float armBaseX = towerX + halfW + 0.8f * U;
        float armLen = 28f * U;
        Spawn("ShipQDArmTruss", new BoxMesh { Size = new Vector3(armLen, 1.7f * U, 1.5f * U) },
            darkSteel, new Vector3(armBaseX + armLen * 0.5f, sqdY, towerZ + 3.4f * U));
        Spawn("ShipQDArmPipe", new CylinderMesh
            { TopRadius = 0.42f * U, BottomRadius = 0.42f * U, Height = armLen * 0.9f, RadialSegments = 8 },
            steel, new Vector3(armBaseX + armLen * 0.5f, sqdY + 1.0f * U, towerZ + 2.2f * U))
            .RotationDegrees = new Vector3(0, 90f, 90f);
        Spawn("ShipQDHead", new BoxMesh { Size = new Vector3(2.6f * U, 4.0f * U, 3.8f * U) },
            darkSteel, new Vector3(armBaseX + armLen - 1.2f * U, sqdY - 0.6f * U, towerZ + 3.4f * U));
        Spawn("ShipQDSoftSeal", new BoxMesh { Size = new Vector3(0.55f * U, 3.0f * U, 2.8f * U) },
            blackRubber, new Vector3(armBaseX + armLen + 0.3f * U, sqdY - 0.6f * U, towerZ + 3.4f * U));

        // Cable tray and caution bands around the working platforms.
        Spawn("UpperCableTray", new BoxMesh { Size = new Vector3(4.0f * U, towerH * 0.52f, 0.55f * U) },
            blackRubber, new Vector3(towerX - halfW - 1.9f * U, baseY + towerH * 0.55f, towerZ + halfW + 0.8f * U));
        for (int b = 0; b < 5; b++)
        {
            float y = baseY + towerH * (0.20f + b * 0.13f);
            Spawn($"TowerCautionBand{b}", new BoxMesh { Size = new Vector3(0.25f * U, 0.35f * U, halfW * 1.8f) },
                caution, new Vector3(towerX + halfW + 0.6f * U, y, towerZ));
        }

        Vector3 cableTop = new(towerX + halfW + 0.6f * U, baseY + towerH * 0.86f, towerZ + 3.4f * U);
        Vector3 cableEnd = new(armBaseX + armLen - 2.0f * U, sqdY + 1.6f * U, towerZ + 3.4f * U);
        AddCable("ShipQDSupportCable", cableTop, cableEnd, cableMat);
    }

    // ── Tank farm: cluster of tall white cryo storage tanks on a bund ─────
    private void BuildTankFarm(StandardMaterial3D insul, StandardMaterial3D steel)
    {
        // Off to the +X / +Z corner, away from the tower.
        Vector3 origin = new(58f * U, GradeY, 48f * U);
        const float tankR = 4.2f * U;
        float baseH = (float)Spec.CommodityTankMaxHeight * U;

        // Concrete containment bund (spill berm) the whole farm sits on.
        var bundCol = Mat(new Color(0.42f, 0.41f, 0.39f), 0.95f, 0.0f);
        Spawn("TankBund", new BoxMesh { Size = new Vector3(60f * U, 1.6f * U, 44f * U) },
            bundCol, new Vector3(origin.X + 20f * U, origin.Y + 0.8f * U, origin.Z + 10f * U));
        // Low retaining wall around the bund (four thin boxes).
        foreach (var (dx, dz, lx, lz) in new[]
        {
            (-30f * U, 0f, 1.0f * U, 44f * U), (30f * U, 0f, 1.0f * U, 44f * U),
            (0f, -22f * U, 60f * U, 1.0f * U), (0f, 22f * U, 60f * U, 1.0f * U),
        })
        {
            Spawn("BundWall", new BoxMesh { Size = new Vector3(lx, 2.4f * U, lz) },
                bundCol, new Vector3(origin.X + 20f * U + dx, origin.Y + 1.2f * U, origin.Z + 10f * U + dz));
        }

        // FAA baseline: approximately fifteen vertical commodity tanks up to 100 ft.
        float[] hMul = { 1.0f, .92f, .78f, .96f, .84f,
                         .88f, 1.0f, .72f, .94f, .80f,
                         .76f, .90f, .68f, .86f, .74f };
        int idx = 0;
        for (int gz = 0; gz < 3; gz++)
        for (int gx = 0; gx < 5; gx++)
        {
            float tankH = baseH * hMul[idx];
            float px = origin.X + gx * 10f * U;
            float pz = origin.Z + gz * 10f * U;
            string n = $"Tank{gx}_{gz}";

            // Tank body.
            Spawn($"{n}Body", new CylinderMesh
                { TopRadius = tankR, BottomRadius = tankR, Height = tankH, RadialSegments = 24 },
                insul, new Vector3(px, origin.Y + tankH * 0.5f, pz));

            // Domed top cap.
            var dome = new MeshInstance3D
            {
                Name     = $"{n}Dome",
                Mesh     = new SphereMesh
                    { Radius = tankR, Height = tankR, IsHemisphere = true, RadialSegments = 24, Rings = 8 },
                Position = new Vector3(px, origin.Y + tankH, pz),
            };
            dome.SetSurfaceOverrideMaterial(0, insul);
            AddChild(dome);

            // Short support skirt at the base.
            Spawn($"{n}Skirt", new CylinderMesh
                { TopRadius = tankR * 0.95f, BottomRadius = tankR, Height = 2f * U, RadialSegments = 20 },
                steel, new Vector3(px, origin.Y + 1f * U, pz));

            idx++;
        }

        // Top-of-tank interconnect piping header running along each row.
        foreach (int row in new[] { 0, 1, 2 })
        {
            float pz   = origin.Z + row * 10f * U;
            float topY = origin.Y + baseH + 1.5f * U;
            Spawn($"TankHeader{row}", new CylinderMesh
                { TopRadius = 0.65f * U, BottomRadius = 0.65f * U, Height = 42f * U, RadialSegments = 10 },
                steel, new Vector3(origin.X + 20f * U, topY, pz))
                .RotationDegrees = new Vector3(0, 90f, 90f);
        }
        // Cross header tying the two rows together at the tower side.
        Spawn("TankCrossHeader", new CylinderMesh
            { TopRadius = 0.65f * U, BottomRadius = 0.65f * U, Height = 22f * U, RadialSegments = 10 },
            steel, new Vector3(origin.X, origin.Y + baseH + 1.5f * U, origin.Z + 10f * U))
            .RotationDegrees = new Vector3(90f, 0, 0);
    }

    // ── Lightning-protection towers (thin tall masts) ─────────────────────
    private void BuildLightningTowers(StandardMaterial3D steel)
    {
        const float mastH = 130f * U;     // ~130 m masts
        const float baseY = -22f * U + 6.5f * U;

        // Three masts ringing the pad, clear of the stack and tower.
        var spots = new (float x, float z)[]
        {
            ( 38f * U, -38f * U),
            (-30f * U,  42f * U),
            ( 50f * U,   2f * U),
        };

        var tips = new Vector3[spots.Length];
        int idx = 0;
        foreach (var (x, z) in spots)
        {
            // Tapered mast.
            Spawn($"Mast{idx}", new CylinderMesh
                { TopRadius = 0.25f * U, BottomRadius = 1.4f * U, Height = mastH, RadialSegments = 8 },
                steel, new Vector3(x, baseY + mastH * 0.5f, z));

            // Tip spike (the air terminal).
            Spawn($"MastTip{idx}", new CylinderMesh
                { TopRadius = 0.04f * U, BottomRadius = 0.25f * U, Height = 6f * U, RadialSegments = 6 },
                steel, new Vector3(x, baseY + mastH + 3f * U, z));

            // A short crossarm keeps the mast from reading as a bare pole
            // at the pad chase distance.
            Spawn($"MastArm{idx}", new BoxMesh
                { Size = new Vector3(8f * U, 0.35f * U, 0.35f * U) },
                steel, new Vector3(x, baseY + mastH * 0.86f, z));

            // Concrete footing block under each mast.
            Spawn($"MastFoot{idx}", new BoxMesh { Size = new Vector3(5f * U, 1.5f * U, 5f * U) },
                Mat(new Color(0.40f, 0.39f, 0.37f), 0.95f, 0.0f), new Vector3(x, baseY + 0.75f * U, z));

            tips[idx] = new Vector3(x, baseY + mastH + 6f * U, z);
            idx++;
        }

        // Implied overhead catenary cabling strung between the mast tips: a thin
        // dark wire per pair, sagging slightly (split into two angled segments).
        var cableMat = Mat(new Color(0.06f, 0.06f, 0.07f), 0.9f, 0.2f);
        for (int i = 0; i < tips.Length; i++)
        {
            Vector3 a = tips[i];
            Vector3 b = tips[(i + 1) % tips.Length];
            Vector3 mid = (a + b) * 0.5f - new Vector3(0, 8f * U, 0); // sag downward
            AddCable($"LightCableA{i}", a, mid, cableMat);
            AddCable($"LightCableB{i}", mid, b, cableMat);
        }
    }

    // Thin straight cable segment between two points (for catenary wiring).
    private void AddCable(string name, Vector3 a, Vector3 b, StandardMaterial3D mat)
    {
        Vector3 d   = b - a;
        float   len = d.Length();
        if (len < 0.001f) return;
        var node = new MeshInstance3D
        {
            Name     = name,
            Mesh     = new CylinderMesh
                { TopRadius = 0.12f * U, BottomRadius = 0.12f * U, Height = len, RadialSegments = 5 },
            Position = a + d * 0.5f,
        };
        // Orient cylinder (+Y axis) along the cable direction.
        Vector3 up  = Vector3.Up;
        Vector3 dir = d.Normalized();
        Vector3 axis = up.Cross(dir);
        if (axis.LengthSquared() > 1e-6f)
            node.Quaternion = new Quaternion(axis.Normalized(), Mathf.Acos(Mathf.Clamp(up.Dot(dir), -1f, 1f)));
        node.SetSurfaceOverrideMaterial(0, mat);
        AddChild(node);
    }

    // Straight cylindrical pipe with a true endpoint-to-endpoint connection.
    private void AddPipeBetween(string name, Vector3 a, Vector3 b, float radius,
        StandardMaterial3D mat)
    {
        Vector3 d = b - a;
        float len = d.Length();
        if (len < 0.001f) return;
        var node = new MeshInstance3D
        {
            Name = name,
            Mesh = new CylinderMesh
                { TopRadius = radius, BottomRadius = radius, Height = len, RadialSegments = 10 },
            Position = a + d * 0.5f,
        };
        Vector3 dir = d / len;
        Vector3 axis = Vector3.Up.Cross(dir);
        if (axis.LengthSquared() > 1e-6f)
            node.Quaternion = new Quaternion(axis.Normalized(),
                Mathf.Acos(Mathf.Clamp(Vector3.Up.Dot(dir), -1f, 1f)));
        node.SetSurfaceOverrideMaterial(0, mat);
        AddChild(node);
    }

    // ── Beam helpers for the tower lattice ────────────────────────────────
    // Horizontal beam spanning `length` along X (alongX=true) or Z (false).
    private void AddBeam(string name, Vector3 pos, float length, float _, bool alongX)
    {
        var size = alongX
            ? new Vector3(length, 0.5f / 2.8f, 0.5f / 2.8f)
            : new Vector3(0.5f / 2.8f, 0.5f / 2.8f, length);
        Spawn(name, new BoxMesh { Size = size }, _latticeMat, pos);
    }

    // Diagonal brace on an X-facing face, rotated about Z.
    private void AddDiag(string name, Vector3 pos, float length, float angDeg, bool _)
    {
        var node = new MeshInstance3D
        {
            Name            = name,
            Mesh            = new BoxMesh { Size = new Vector3(length, 0.4f / 2.8f, 0.4f / 2.8f) },
            Position        = pos,
            RotationDegrees = new Vector3(0, 0, angDeg),
        };
        node.SetSurfaceOverrideMaterial(0, _latticeMat);
        AddChild(node);
    }

    // Cached lattice material so the columns and small beams share one material.
    // The same stainless shader as the booster, duller, so the tower catches
    // the sky without turning into a second white stack.
    private Material? _latticeMatCache;
    private Material _latticeMat =>
        _latticeMatCache ??= CreateTowerLatticeSteel();

    private static ShaderMaterial CreateTowerLatticeSteel()
    {
        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://assets/shaders/steel.gdshader"),
        };
        material.SetShaderParameter("base_tint", new Color(0.46f, 0.47f, 0.49f));
        material.SetShaderParameter("metallic_val", 0.82f);
        material.SetShaderParameter("rough_val", 0.50f);
        material.SetShaderParameter("spec_val", 0.55f);
        material.SetShaderParameter("weld_spacing", 6.0f);
        material.SetShaderParameter("weld_depth", 0.05f);
        material.SetShaderParameter("brush_amt", 0.04f);
        material.SetShaderParameter("soot_y0", -1000f);
        material.SetShaderParameter("soot_y1", -1000f);
        return material;
    }

    private static StandardMaterial3D Mat(Color albedo, float roughness, float metallic)
    {
        return new StandardMaterial3D { AlbedoColor = albedo, Roughness = roughness, Metallic = metallic };
    }

    private MeshInstance3D Spawn(string name, Mesh mesh, Material mat, Vector3 pos)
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

    private MeshInstance3D SpawnRot(string name, Mesh mesh, StandardMaterial3D mat, Vector3 pos,
                                    Vector3 rotationDegrees)
    {
        var node = Spawn(name, mesh, mat, pos);
        node.RotationDegrees = rotationDegrees;
        return node;
    }

    /// <summary>
    /// Pad-anchored IFT exhaust: a well flame plus a steam wall that stays on the
    /// OLM while the vehicle climbs. Vessel plumes travel with the stack; this is
    /// the ground cloud the pad camera must see at T=0.
    /// </summary>
    private void BuildPadExhaustFx()
    {
        _padExhaustRoot = new Node3D { Name = "PadExhaustFx", Visible = false };
        AddChild(_padExhaustRoot);

        var plumeShader = GD.Load<Shader>("res://assets/shaders/raptor_plume.gdshader");
        _wellFlameMat = new ShaderMaterial { Shader = plumeShader, RenderPriority = 2 };
        _wellFlameMat.SetShaderParameter("core_color", new Color(0.95f, 0.97f, 1.00f));
        _wellFlameMat.SetShaderParameter("edge_color", new Color(1.0f, 0.48f, 0.14f));
        _wellFlameMat.SetShaderParameter("tail_radius", 0.42f);
        _wellFlameMat.SetShaderParameter("energy", 3.4f);
        _wellFlameMat.SetShaderParameter("throttle", 1f);
        _wellFlameMat.SetShaderParameter("expansion", 0f);
        _wellFlameMat.SetShaderParameter("atmo_pressure", 1f);
        _wellFlameMat.SetShaderParameter("throttle_level", 1f);
        _wellFlameMat.SetShaderParameter("shock_cell_strength", 0.28f);
        _wellFlameMat.SetShaderParameter("shock_cell_softness", 0.30f);
        _wellFlameMat.SetShaderParameter("steam_occlusion", 0.64f);
        _wellFlameMat.SetShaderParameter("afterburn_strength", 1f);
        _wellFlameMat.SetShaderParameter("pad_interaction", 1f);

        float wellLen = Mathf.Max(2.4f, VehicleInterfaceY - GradeY);
        _wellFlameMat.SetShaderParameter("shock_cell_length", RaptorShockCellM * U / wellLen);
        _wellFlame = new MeshInstance3D
        {
            Name = "WellFlame",
            Mesh = new CylinderMesh
            {
                TopRadius = VesselBodyR * 0.72f,
                BottomRadius = VesselBodyR * 1.15f,
                Height = 1f,
                RadialSegments = 20,
                Rings = 10,
                CapTop = false,
                CapBottom = false,
            },
            Position = new Vector3(0f, VehicleInterfaceY - wellLen * 0.5f, 0f),
            Scale = new Vector3(1f, wellLen, 1f),
            MaterialOverride = _wellFlameMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            SortingOffset = 3f,
            CustomAabb = new Aabb(new Vector3(-6f, -2f, -6f), new Vector3(12f, 4f, 12f)),
        };
        _padExhaustRoot.AddChild(_wellFlame);

        _padExhaustLight = new OmniLight3D
        {
            Name = "PadExhaustLight",
            Position = new Vector3(0f, VehicleInterfaceY - 1.2f, 0f),
            LightColor = new Color(0.92f, 0.88f, 0.78f),
            LightEnergy = 0f,
            OmniRange = 38f,
            ShadowEnabled = false,
            LightSpecular = 0.25f,
        };
        _padExhaustRoot.AddChild(_padExhaustLight);
    }

    private void UpdatePadExhaustFx(double delta)
    {
        if (_padExhaustRoot == null) return;

        float target = 0f;
        var vessel = SimulationBridge.Instance?.ActiveVessel;
        if (vessel != null && vessel.Throttle > 0.02 && vessel.HasActiveEngineParts)
        {
            var body = SimulationBridge.Instance?.Universe?.GetDominantBody(vessel.Position);
            double alt = body != null ? vessel.GetAltitude(body) : 0.0;
            vessel.FillEngineReadoutsAtPressure(_exhaustReadouts, vessel.GetAmbientPressure(body));
            float delivered = (float)EngineHudPresentation.DeliveredThrottle(_exhaustReadouts);
            if (alt < 260.0)
                target = delivered * (1f - Mathf.SmoothStep(40f, 260f, (float)alt));
        }

        float rate = target > _padExhaustIntensity ? 10f : 2.2f;
        _padExhaustIntensity = Mathf.Lerp(_padExhaustIntensity, target,
            Mathf.Clamp((float)delta * rate, 0f, 1f));

        bool on = _padExhaustIntensity > 0.02f;
        _padExhaustRoot.Visible = on;
        if (!on) return;

        float k = _padExhaustIntensity;
        _wellFlameMat?.SetShaderParameter("throttle", k);
        _wellFlameMat?.SetShaderParameter("throttle_level", k);
        _wellFlameMat?.SetShaderParameter("energy", 4.4f + 2.2f * k);
        if (_wellFlame != null)
            _wellFlame.Scale = new Vector3(0.85f + 0.45f * k, _wellFlame.Scale.Y, 0.85f + 0.45f * k);

        if (_padExhaustLight != null)
            _padExhaustLight.LightEnergy = 26f * k;
    }

}
