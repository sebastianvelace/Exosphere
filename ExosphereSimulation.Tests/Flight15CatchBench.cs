namespace ExosphereSimulation.Tests;

using System.Text.Json;
using Exosphere.Simulation;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Persistence;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Physics;

/// <summary>
/// Flies the Flight 15 single-burn catch from a state the game saved, with the same control
/// laws the game's EDL director runs: the terminal belly-flop glide
/// (<see cref="TowerCatchGlideGuidance"/>, <see cref="BellyFlopAttitudeReference"/>), the
/// ignition test, and <see cref="TowerCatchBurn"/>. Control runs through
/// <see cref="IPhysicsStepController"/> at the universe's deterministic control period, as
/// in the game, so the frame rate only changes how the time is sliced.
/// </summary>
internal sealed class Flight15CatchBench : IPhysicsStepController
{
    // The EDL director's belly-flop attitude gains on a catch return.
    private const double CatchAeroProportionalGain = 5.5;
    private const double CatchAeroDampingGain = 2.4;

    private readonly CelestialBody _earth;
    private readonly LaunchSite _site;
    private readonly Part _engines;
    private readonly TowerCatchGlideGuidance _glide = new();
    private readonly BellyFlopAttitudeReference _attitude = new();
    private readonly TowerCatchPhysicalGlide _physicalGlide = new();
    private Vector3d _liftReference;

    /// <summary>When set, the glide flies the physical Flight 14/15 belly-flop attitude law.</summary>
    public Flight14DescentDefinition? PhysicalDescent { get; set; }
    public double LastGlideAngleOfAttackDeg { get; private set; }
    public Quaterniond LastDescentReference => _physicalGlide.Reference;
    public TowerCatchPhysicalGlide PhysicalGlide => _physicalGlide;
    public Vector3d LastLiftReference { get; private set; }
    /// <summary>Replaces the glide guidance's lift reference (bench, flow-up, flow) for identification.</summary>
    public Func<Flight15CatchBench, Vector3d, Vector3d, Vector3d>? LiftOverride { get; set; }
    /// <summary>When true the bench never ignites; it keeps gliding.</summary>
    public bool GlideOnly { get; set; }
    public Universe Universe { get; }
    public Vessel Ship { get; }
    public TowerCatchBurnDefinition Definition { get; }
    public TowerCatchBurn? Burn { get; private set; }
    public double IgnitionTime { get; private set; } = double.NaN;
    public double IgnitionClearanceM { get; private set; } = double.NaN;
    public double IgnitionDescentMps { get; private set; } = double.NaN;
    public double IgnitionGlideTowardTowerMps { get; private set; } = double.NaN;
    public double IgnitionMissM { get; private set; } = double.NaN;
    public double IgnitionNoseTowardTower { get; private set; } = double.NaN;
    /// <summary>Optional per-control-step observer, called after the commands are set.</summary>
    public Action<Flight15CatchBench>? OnControlStep { get; set; }
    /// <summary>
    /// Turns the arms at ignition so they lie along the approach (the ship–cradle line), as if
    /// the tower faced the arrival. Lets the burn be studied apart from the glide's heading.
    /// </summary>
    public bool AlignArmsWithIgnitionApproach { get; set; }
    private double _armRotationRad;

    private Flight15CatchBench(Universe universe, Vessel ship, CelestialBody earth, LaunchSite site,
        TowerCatchBurnDefinition definition)
    {
        Universe = universe; Ship = ship; _earth = earth; _site = site; Definition = definition;
        _engines = ship.Parts.Parts.Single(p => p.Definition.HasVehicleRole("ship_engines"));
        universe.PhysicsStepController = this;
    }

    /// <summary>Restores fixture <paramref name="capture"/> (SaveGameV2 plus its universe switches).</summary>
    public static Flight14DescentDefinition Flight15Descent() =>
        Flight14DescentDefinition.LoadFromJson(Path.Combine(DataDirectory(), "flight_profiles",
            "starship_flight15_descent_estimate.json"));

    public static Flight15CatchBench Restore(string capture, TowerCatchBurnDefinition? definition = null,
        Action<PartCatalog>? catalogEdit = null)
    {
        string data = DataDirectory();
        string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "flight15_catch");
        if (!Directory.Exists(fixtures))
            fixtures = Path.Combine(data, "..", "ExosphereSimulation.Tests", "Fixtures", "flight15_catch");
        var env = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixtures, capture + ".env.json"))).RootElement;
        // The game flies a heliocentric Earth; the bench holds it at the origin and moves the
        // vessels into its frame, which leaves every body-relative quantity unchanged.
        var earth = CelestialBody.LoadFromJson(Path.Combine(data, "bodies/earth.json"));
        earth.Position = Vector3d.Zero; earth.Velocity = Vector3d.Zero; earth.OrbitalElements = null;
        var site = LaunchSite.LoadFromJson(Path.Combine(data, "launch_sites/starbase_pad2.json"));
        var universe = new Universe();
        universe.AddBody(earth);
        var save = SaveGameV2Json.DeserializeOrMigrate(File.ReadAllText(Path.Combine(fixtures, capture + ".save.json")));
        var catalog = PartCatalog.LoadFromDirectory(Path.Combine(data, "parts"));
        catalogEdit?.Invoke(catalog);
        SaveGameV2Codec.Restore(universe, save, catalog);
        universe.SchedulerBudgetEnabled = env.GetProperty("SchedulerBudgetEnabled").GetBoolean();
        universe.DeferredPhysicsCandidateEnabled = env.GetProperty("DeferredPhysicsCandidateEnabled").GetBoolean();
        universe.DistributedAerodynamicsEnabled = env.GetProperty("DistributedAerodynamicsEnabled").GetBoolean();
        universe.PhysicalBodyFlapsEnabled = env.GetProperty("PhysicalBodyFlapsEnabled").GetBoolean();
        universe.GravityGradientEnabled = env.GetProperty("GravityGradientEnabled").GetBoolean();
        universe.VariableMassTransportEnabled = env.GetProperty("VariableMassTransportEnabled").GetBoolean();
        universe.PropellantSloshEnabled = env.GetProperty("PropellantSloshEnabled").GetBoolean();
        var p = env.GetProperty("bodyPosition"); var v = env.GetProperty("bodyVelocity");
        var bodyPosition = new Vector3d(p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble());
        var bodyVelocity = new Vector3d(v[0].GetDouble(), v[1].GetDouble(), v[2].GetDouble());
        foreach (var vessel in universe.Vessels) { vessel.Position -= bodyPosition; vessel.Velocity -= bodyVelocity; }
        var ship = universe.ActiveVessel!;
        ship.ConfigureCatchContactsFromParts();
        ship.IsAttemptingTowerCatch = true;
        var bench = new Flight15CatchBench(universe, ship, earth, site,
            definition ?? TowerCatchBurnTests.Bench.Definition());
        bench.RefreshCatchTarget(universe.CurrentTime);
        return bench;
    }

    /// <summary>
    /// The Flight 15 catch chapter's 70 km entry state, built as <c>SimulationBridge</c> builds
    /// it (1.8 km/s, 120 m/s down, belly first with lift down), <paramref name="upstreamM"/>
    /// up the cradle's ground track and <paramref name="northM"/> across it. The vessel and
    /// switches come from the 4 km glide capture, whose mass is the 215 t chapter entry mass.
    /// </summary>
    public static Flight15CatchBench FromChapterEntry(double upstreamM, double northM,
        TowerCatchBurnDefinition? definition = null, Action<PartCatalog>? catalogEdit = null,
        string capture = "glide_4km")
    {
        var bench = Restore(capture, definition, catalogEdit);
        var ship = bench.Ship;
        var earth = bench._earth;
        // As SimulationBridge places it: from the cradle at the arms' default height, so the
        // entry does not move with the ship's pin station (the carriage rides to the pins).
        var cradle = LaunchComplexSpec.StarbasePostDeluge.GetCatchCradlePosition(bench._site, earth,
            bench.Universe.CurrentTime) - earth.Position;
        var cradleUp = cradle.Normalized;
        var cradleEast = earth.RotationAxis.Cross(cradleUp).Normalized;
        var ground = cradle - cradleEast * upstreamM + cradleUp.Cross(cradleEast) * northM;
        var up = ground.Normalized;
        var east = earth.RotationAxis.Cross(up).Normalized;
        var air = east * 1_800.0 - up * 120.0;
        ship.Position = earth.Position + up * (earth.Radius + 70_000.0);
        ship.Velocity = earth.Velocity + earth.GetSurfaceVelocity(ship.CatchTargetPositionWorld) + air;
        ship.Orientation = AerodynamicsModel.ComputeBellyFirstOrientation(
            AerodynamicsModel.ComputeLiftDownEntryAxis(up, air.Normalized), air.Normalized);
        ship.AngularVelocity = Vector3d.Zero;
        return bench;
    }

    /// <summary>
    /// The game's chapter entry: the seed <c>SimulationBridge</c> reads from
    /// <c>starship_flight15_entry_estimate.json</c>, shifted by the given offsets for sweeps.
    /// </summary>
    public static Flight15CatchBench FromGameEntry(TowerCatchBurnDefinition? definition = null,
        double upstreamShiftM = 0.0, double northShiftM = 0.0, Action<PartCatalog>? catalogEdit = null)
    {
        var approach = Flight15Mission.LoadEntryApproach(DataDirectory());
        return FromChapterEntry(approach.UpstreamDistanceM + upstreamShiftM, approach.NorthOffsetM + northShiftM,
            definition, catalogEdit);
    }

    /// <summary>
    /// The 148 t candidate entry on the Flight 15 vehicle, built on the state the game saved at
    /// 70 km with that vehicle and mass (flaps and engines as the chapter starts them), re-placed
    /// at the candidate seed. The game's chapter does not fly it yet: from this state the
    /// terminal glide does not reach the ignition point (MODEL_COMPARISON.md item 7).
    /// </summary>
    public static Flight15CatchBench FromCandidateEntry(TowerCatchBurnDefinition? definition = null,
        Action<PartCatalog>? catalogEdit = null, double upstreamShiftM = 0.0, double northShiftM = 0.0) =>
        FromChapterEntry(CandidateUpstreamM + upstreamShiftM, CandidateNorthM + northShiftM,
            definition, catalogEdit, CandidateEntryCapture);

    /// <summary>Candidate 148 t seed: 6.37 km downrange and 2.0 km north of the legacy one.</summary>
    public const double CandidateUpstreamM = 136_770.0, CandidateNorthM = 5_100.0;

    /// <summary>The game's 70 km entry with the Flight 15 vehicle at 148 t, saved with <c>EXOSPHERE_CATCH_GLIDE_SAVE</c>.</summary>
    public const string CandidateEntryCapture = "entry_70km_148t";

    /// <summary>Starts the burn now, as when the state was saved at ignition.</summary>
    public void IgniteNow() => Ignite(Universe.CurrentTime);

    /// <summary>Runs until caught, blocked or <paramref name="maximumS"/>, in frames of <paramref name="frameS"/>.</summary>
    public void Run(double maximumS, double frameS = 1.0 / 60.0)
    {
        double end = Universe.CurrentTime + maximumS;
        while (Universe.CurrentTime < end && !Ship.IsDestroyed
            && Burn?.Phase is not (TowerCatchBurnPhase.Caught or TowerCatchBurnPhase.Blocked))
            Universe.Tick(frameS);
    }

    public bool RequiresFixedCadence(Universe universe) => true;

    public void BeforePhysicsStep(Universe universe, double controlIntervalSeconds)
    {
        double time = universe.CurrentTime;
        RefreshCatchTarget(time);
        if (Burn == null)
        {
            var cradleUp = Ship.CatchTargetUpWorld.Normalized;
            double clearance = TowerCatchBurn.UprightPinClearanceM(Ship, time);
            double descent = -(Ship.Velocity - Ship.CatchTargetVelocityWorld).Dot(cradleUp);
            // As the game's EDL: the ignition rule is armed only below the arm altitude.
            bool armed = Definition.IgnitionArmAltitudeM <= 0.0
                || _earth.GetAltitude(Ship.Position) < Definition.IgnitionArmAltitudeM;
            if (!GlideOnly && armed && Definition.ShouldIgnite(clearance, descent)) Ignite(time);
        }
        if (Burn != null)
            Burn.Advance(universe, controlIntervalSeconds);
        else
            FlyGlide(time, controlIntervalSeconds);
        OnControlStep?.Invoke(this);
    }

    private void FlyGlide(double time, double interval)
    {
        var up = (Ship.Position - _earth.Position).Normalized;
        var surfVel = Ship.GetSurfaceVelocity(_earth);
        double altitude = _earth.GetAltitude(Ship.Position);
        double verticalSpeed = surfVel.Dot(up);
        var velDir = surfVel.Magnitude > 1e-3 ? surfVel.Normalized : -up;
        double gForce = Ship.GetProperAcceleration(_earth).Magnitude / EntryLoadTracker.StandardGravity;
        if (_liftReference.MagnitudeSquared < 1e-12)
        {
            // A save does not carry the director's previous lift reference; the lift the
            // attitude now flies is the axis across the airflow.
            var axis = Ship.Orientation.Rotate(Vector3d.Up).Normalized;
            var across = axis - velDir * axis.Dot(velDir);
            if (across.MagnitudeSquared > 1e-12) _liftReference = across.Normalized;
        }
        Ship.FlapCommandOverride = null;
        Ship.SASEnabled = false;
        _engines.SelectEngineCount(System.Math.Min(3, System.Math.Max(1, _engines.Definition.EngineCount)));
        Ship.Throttle = 0.0;
        var steering = _glide.Steer(Ship, _earth, time, Ship.GetCatchTargetPositionAt(time), up, velDir, surfVel,
            altitude, verticalSpeed, _earth.GetSurfaceGravity(), gForce, _liftReference, Definition);
        // As the EDL director: above 1 km/s the next step's bank side comes from the lift
        // limited to the entry corridor, not from the raw guidance lift.
        _liftReference = TowerCatchGlideGuidance.LimitEntryLift(Ship, _earth, steering.LiftReference,
            _liftReference, up, velDir, surfVel, altitude, verticalSpeed);
        var desired = _attitude.Update(Ship.Orientation, steering.AimAxis, velDir, interval);
        if (PhysicalDescent != null)
        {
            // The physical catch glide shared with the game's EDL director.
            var liftReference = LiftOverride?.Invoke(this, up, velDir) ?? steering.LiftReference;
            Ship.PilotRateEnvelopeEnabled = false;
            Ship.PitchYawRoll = _physicalGlide.Command(Ship, _earth, PhysicalDescent, Definition, liftReference,
                Ship.GetCatchTargetPositionAt(time), interval);
            LastGlideAngleOfAttackDeg = _physicalGlide.LastAngleOfAttackDegrees;
            LastLiftReference = _physicalGlide.LastLiftReference;
            return;
        }
        Ship.PitchYawRoll = AttitudeGuidance.ComputeCommand(Ship.Orientation, desired, Ship.AngularVelocity,
            proportionalGain: CatchAeroProportionalGain, dampingGain: CatchAeroDampingGain, allowRoll: true);
    }

    private void Ignite(double time)
    {
        Ship.BodyFlapAllocationAxisWeights = null;
        var up = Ship.CatchTargetUpWorld.Normalized;
        IgnitionTime = time;
        IgnitionClearanceM = TowerCatchBurn.UprightPinClearanceM(Ship, time);
        var relative = Ship.Velocity - Ship.CatchTargetVelocityWorld;
        IgnitionDescentMps = -relative.Dot(up);
        var offset = Ship.Position - Ship.GetCatchTargetPositionAt(time);
        offset -= up * offset.Dot(up);
        IgnitionMissM = offset.Magnitude;
        if (AlignArmsWithIgnitionApproach && offset.MagnitudeSquared > 1e-6)
        {
            var arms = Ship.CatchTargetRails.ArmAxisWorld;
            arms = (arms - up * arms.Dot(up)).Normalized;
            var toward = offset.Normalized;
            if (arms.Dot(toward) < 0.0) toward = -toward;
            _armRotationRad = System.Math.Atan2(arms.Cross(toward).Dot(up), arms.Dot(toward));
            RefreshCatchTarget(time);
        }
        IgnitionGlideTowardTowerMps = offset.MagnitudeSquared > 1e-9 ? -relative.Dot(offset.Normalized) : 0.0;
        var axis = Ship.Orientation.Rotate(Vector3d.Up);
        var nose = axis - up * axis.Dot(up);
        IgnitionNoseTowardTower = nose.MagnitudeSquared > 1e-9 && offset.MagnitudeSquared > 1e-9
            ? -nose.Normalized.Dot(offset.Normalized) : 0.0;
        Burn = new TowerCatchBurn(Ship, _earth, Definition, _engines.EngineStates.First().EngineModelId);
    }

    private void RefreshCatchTarget(double time)
    {
        var spec = LaunchComplexSpec.StarbasePostDeluge;
        var cradle = spec.GetCatchCradlePosition(_site, _earth, time, Ship);
        Ship.CatchTargetPositionWorld = cradle;
        Ship.CatchTargetUpWorld = _site.GetLocalFrame(_earth, time).Up;
        Ship.CatchTargetVelocityWorld = _earth.Velocity + _earth.GetSurfaceVelocity(cradle);
        Ship.CatchTargetEpochSeconds = time;
        var rails = spec.GetCatchArmRails(_site, _earth, time);
        if (_armRotationRad != 0.0)
            rails = rails with { ArmAxisWorld = Quaterniond.FromAxisAngle(Ship.CatchTargetUpWorld.Normalized, _armRotationRad)
                .Rotate(rails.ArmAxisWorld) };
        Ship.CatchTargetRails = rails;
    }

    private static string DataDirectory()
    {
        if (System.Environment.GetEnvironmentVariable("EXOSPHERE_TEST_DATA") is { Length: > 0 } overridden) return overridden;
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "data"))) directory = directory.Parent;
        return Path.Combine(directory!.FullName, "data");
    }
}
