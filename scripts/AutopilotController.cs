namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Physics;

/// <summary>
/// Executes a node planned on the map: a <see cref="ManeuverBurn"/> centred on the node, on the
/// simulation's control clock. The deorbit preset ends its burn on the live periapsis instead.
/// </summary>
public partial class AutopilotController : Node
{
    /// <summary>The scene's controller, so per-frame callers skip a tree search.</summary>
    public static AutopilotController? Instance { get; private set; }

    private ManeuverPlanner _planner = null!;
    private ManeuverBurn? _burn;

    public bool IsArmed => _burn != null;
    /// <summary>When the armed burn lights (s of simulation time).</summary>
    public double? IgnitionEpoch => _burn?.IgnitionEpoch;
    /// <summary>True from the engine command until the engines have stopped.</summary>
    public bool IsBurning => _burn?.Phase is ManeuverBurnPhase.Burning or ManeuverBurnPhase.Stopping;
    /// <summary>True while the vehicle is being physically prepared for atmospheric entry.</summary>
    public bool IsPreparingEntryAttitude => _entryAttitudePreparation;

    private bool   _controlling;
    private bool   _restoreSas;
    private bool   _deorbitBurn;
    private double _targetPeriapsisRadius;
    private bool   _entryAttitudePreparation;

    // Near a circular orbit, one more 0.1 s thrust slice can move periapsis by tens of
    // kilometres, so stop when a forecast of the next bounded slice reaches the requested
    // target instead of waiting for overshoot.
    private const double DeorbitForecastSeconds = 0.1;

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (ReferenceEquals(Instance, this)) Instance = null;
    }

    public override void _Ready()
    {
        // Guidance writers of the frame (HUD input, ascent assist) may publish a zero or old
        // stick command; the last word before the next physics step belongs to the burn.
        ProcessPriority = 150;
    }

    public void Bind(ManeuverPlanner planner) => _planner = planner;

    public void Arm()
    {
        if (SimulationBridge.Instance is not { IsGuidedStarshipExploration: false } bridge
            || bridge.ActiveVessel is not { } vessel) return;
        _entryAttitudePreparation = false;
        if (_planner is not { HasNode: true } || _planner.DeltaVMagnitude <= 0.01) return;
        var universe = bridge.Universe;
        var body = universe.GetDominantBody(vessel.Position);
        CaptureOrbit(vessel, body);
        if (!_planner.HasOrbit) return;

        _controlling = false;
        _deorbitBurn = _planner.IsDeorbitNode;
        _targetPeriapsisRadius = _planner.TargetPeriapsisRadius;
        double now = universe.CurrentTime, period = _planner.PeriodSeconds;
        // The deorbit preset of a near-circular orbit asks to burn now: as soon as the vehicle can point.
        bool immediate = _deorbitBurn && _planner.Eccentricity < 0.01;
        double lead = 0.0;
        for (int pass = 0; pass < (immediate ? 4 : 1); pass++)
        {
            if (immediate) _planner.MoveNode(_planner.TrueAnomalyNow + System.Math.Tau * lead / period);
            _burn = new ManeuverBurn(now + _planner.TimeToNode(), _planner.DeltaVInertial(), _deorbitBurn);
            _burn.Plan(vessel, body);
            lead = _burn.NodeEpoch - _burn.AlignmentEpoch + 1.0;
        }
        if (!immediate && _burn!.AlignmentEpoch < now && double.IsFinite(period))
        {
            // No time left to turn before this pass over the node: take the next one.
            _burn = new ManeuverBurn(_burn.NodeEpoch + period, _planner.DeltaVInertial(), _deorbitBurn);
            _burn.Plan(vessel, body);
        }

        // Explicit deorbit preset: leave ORBIT into COAST while waiting for ignition.
        if (_deorbitBurn && MissionManager.Instance?.Phase == MissionPhase.ORBIT)
            MissionManager.Instance.EnterPhase(MissionPhase.COAST);
    }

    public void Disarm()
    {
        _entryAttitudePreparation = false;
        EndBurn();
    }

    /// <summary>True while the entry attitude or an armed burn steers the vehicle.</summary>
    public bool RequiresFixedPhysicsCadence(Universe universe) =>
        _entryAttitudePreparation || _burn?.Controls(universe.CurrentTime) == true;

    /// <summary>Seconds to the next command the burn needs, at most one control period.</summary>
    public double NextControlIntervalSeconds => _burn?.NextIntervalSeconds ?? Universe.DeterministicControlPeriodSeconds;

    /// <summary>Simulated time until the armed burn takes the vehicle; infinite without one, zero while it steers.</summary>
    public double SecondsToControl(Universe universe) => _burn is not { } burn ? double.PositiveInfinity
        : System.Math.Max(0.0, burn.AlignmentEpoch - universe.CurrentTime);

    /// <summary>While the vehicle coasts to the node, follows the orbit it really flies.</summary>
    public override void _Process(double delta)
    {
        if (_burn is not { Phase: ManeuverBurnPhase.Coasting }) return;
        var bridge = SimulationBridge.Instance;
        if (bridge?.ActiveVessel is not { } vessel || bridge.Universe is not { } universe) { Disarm(); return; }
        UpdateNode(vessel, universe.GetDominantBody(vessel.Position), universe.CurrentTime);
    }

    /// <summary>One control step, before the physics it commands.</summary>
    public void AdvancePhysicsStep(Universe universe)
    {
        if (_entryAttitudePreparation)
        {
            _entryAttitudePreparation = GuidePreEntryAttitude();
            return;
        }
        if (_burn?.Controls(universe.CurrentTime) != true) return;
        if (SimulationBridge.Instance?.ActiveVessel is not { } vessel) { Disarm(); return; }

        var body = universe.GetDominantBody(vessel.Position);
        if (!_controlling)
        {
            _controlling = true;
            _restoreSas = vessel.SASEnabled;
        }
        UpdateNode(vessel, body, universe.CurrentTime);
        bool lit = IsBurning;
        _burn.Advance(vessel, body, universe.Bodies, universe.CurrentTime);
        // Orbital deorbit preset: expose RETRO_BURN on the mission track.
        if (_deorbitBurn && IsBurning && !lit) MissionManager.Instance?.EnterPhase(MissionPhase.RETRO_BURN);
        if (_burn.Missed(universe.CurrentTime))
        {
            GD.Print("[AUTOPILOT] burn dropped: the vehicle could not point in time");
            HUDController.Instance?.PushToast(HudText.Get("BURN DROPPED: VEHICLE CANNOT POINT"));
            Disarm();
            return;
        }
        if (_deorbitBurn && _burn.Phase == ManeuverBurnPhase.Burning
            && (_planner.PeriapsisRadius <= _targetPeriapsisRadius
                || PredictNextDeorbitPeriapsis(vessel, body) <= _targetPeriapsisRadius))
            _burn.CutOff(vessel);
        if (_burn.Phase != ManeuverBurnPhase.Complete) return;
        CaptureOrbit(vessel, body);
        GD.Print($"[AUTOPILOT] burn complete: {_burn.GainedDeltaVMps:F2} of {_burn.PlannedDeltaVMps:F2} m/s, lit "
            + $"{_burn.CommandEpoch - _burn.IgnitionEpoch:+0.00;-0.00} s from the centred ignition at T={_burn.IgnitionEpoch:F2}; "
            + $"orbit {(_planner.SemiMajorAxis * (1.0 + _planner.Eccentricity) - body.Radius) / 1000.0:F2} x "
            + $"{(_planner.PeriapsisRadius - body.Radius) / 1000.0:F2} km");
        FinishBurn(vessel);
    }

    /// <summary>Keeps the planner on the live orbit and the burn on the node of that orbit.</summary>
    private void UpdateNode(Vessel vessel, CelestialBody body, double epoch)
    {
        CaptureOrbit(vessel, body);
        if (!_planner.HasOrbit || !_planner.HasNode) return;
        _burn!.Retarget(NodeEpoch(epoch), _planner.DeltaVInertial(), epoch);
        _burn.Plan(vessel, body);
    }

    private void CaptureOrbit(Vessel vessel, CelestialBody body) => _planner.SetOrbit(
        vessel.CenterOfMass - body.Position, vessel.CenterOfMassVelocity - body.Velocity, body.GM);

    /// <summary>Epoch at which the live orbit crosses the node, on the pass the burn was planned for.</summary>
    private double NodeEpoch(double epoch)
    {
        double next = epoch + _planner.TimeToNode(), period = _planner.PeriodSeconds;
        return double.IsFinite(period) ? next + period * System.Math.Round((_burn!.NodeEpoch - next) / period) : next;
    }

    private double PredictNextDeorbitPeriapsis(Vessel vessel, CelestialBody refBody)
    {
        if (vessel.TotalMass <= 0.0) return double.PositiveInfinity;

        double pressure = refBody.Atmosphere?.GetPressure(refBody.GetAltitude(vessel.Position)) ?? 0.0;
        double thrust = vessel.ComputeThrust(refBody).Magnitude;
        double forecastThrust = 0.0;
        foreach (var engine in vessel.Parts.ActiveEngines)
        {
            double fullThrust = engine.GetFullThrottleThrustMagnitude(pressure);
            double nextThrottle = System.Math.Clamp(
                engine.ThrottleLevel + Part.SpoolRate * DeorbitForecastSeconds,
                0.0,
                1.0);
            forecastThrust += fullThrust * nextThrottle;
        }
        thrust = System.Math.Max(thrust, forecastThrust);
        if (!double.IsFinite(thrust) || thrust <= 0.0)
            return double.PositiveInfinity;

        Vector3d relativePosition = vessel.Position - refBody.Position;
        Vector3d relativeVelocity = vessel.Velocity - refBody.Velocity;
        Vector3d predictedVelocity = relativeVelocity
            + vessel.Orientation.Rotate(Vector3d.Up)
                * (thrust / vessel.TotalMass * DeorbitForecastSeconds);
        try
        {
            var predictedOrbit = OrbitalElements.FromStateVector(
                relativePosition,
                predictedVelocity,
                refBody.GM,
                refBody.Id,
                SimulationBridge.Instance?.Universe.CurrentTime ?? 0.0);
            return predictedOrbit.PeriapsisRadius;
        }
        catch (ArgumentException)
        {
            return double.PositiveInfinity;
        }
    }

    private void FinishBurn(Vessel vessel)
    {
        bool wasDeorbit = _deorbitBurn;
        EndBurn();
        _planner.ClearNode();

        // After the deorbit burn, coast toward entry interface so EDL can arm ENTRY
        // (RETRO_BURN alone is also used later for the landing flip and is InDescent).
        if (wasDeorbit
            && MissionManager.Instance?.Phase == MissionPhase.RETRO_BURN)
        {
            MissionManager.Instance.EnterPhase(MissionPhase.COAST);
        }

        if (wasDeorbit && ShouldPrepareEntry(vessel))
        {
            _entryAttitudePreparation = true;
            vessel.SASEnabled = false;
            GD.Print("[AUTOPILOT] post-deorbit entry attitude preparation armed");
        }
    }

    /// <summary>
    /// Rotates a Starship into its aerodynamic entry attitude during the coast after a
    /// deorbit burn. This uses the vessel's normal attitude actuators and never snaps the
    /// quaternion or changes translational state. EDL takes ownership at atmospheric entry.
    /// </summary>
    private bool GuidePreEntryAttitude()
    {
        var bridge = SimulationBridge.Instance;
        var vessel = bridge?.ActiveVessel;
        var universe = bridge?.Universe;
        var mission = MissionManager.Instance;
        if (bridge == null || vessel == null || universe == null || vessel.IsDestroyed)
            return false;

        var body = universe.GetDominantBody(vessel.Position);
        if (body?.Atmosphere == null)
            return false;

        double altitude = vessel.GetAltitude(body);
        var surfaceVelocity = vessel.GetSurfaceVelocity(body);
        bool handoff = mission?.Phase is MissionPhase.ENTRY
            or MissionPhase.PEAK_HEATING
            or MissionPhase.AERO_DESCENT
            or MissionPhase.RETRO_BURN
            or MissionPhase.FINAL_DESCENT
            or MissionPhase.LANDED
            or MissionPhase.CAUGHT
            or MissionPhase.CRASHED
            || vessel.IsAttemptingTowerCatch
            || altitude <= body.Atmosphere.MaxAltitude * 1.05;
        if (handoff)
        {
            vessel.PitchYawRoll = Vector3d.Zero;
            vessel.SASEnabled = false;
            GD.Print($"[AUTOPILOT] entry attitude handoff alt={altitude:F0} m " +
                     $"phase={mission?.Phase}");
            return false;
        }

        if (surfaceVelocity.Magnitude < 1.0)
        {
            vessel.PitchYawRoll = Vector3d.Zero;
            return true;
        }

        var up = (vessel.Position - body.Position).Normalized;
        var flow = surfaceVelocity.Normalized;
        // Start atmospheric interface lift-up. A continuous down-lift pre-entry target
        // steepens the trajectory before the corridor predictor has measured an overflight;
        // the entry guidance may still reverse lift later when downrange energy requires it.
        var target = EntryAttitudeGuidance.ComputeTarget(
            up, flow, liftTowardBody: false);
        vessel.PitchYawRoll = AttitudeGuidance.ComputeCommand(
            vessel.Orientation,
            target,
            vessel.AngularVelocity,
            proportionalGain: 1.8,
            dampingGain: 4.0,
            allowRoll: true);
        vessel.Throttle = 0.0;
        vessel.SASEnabled = false;
        return true;
    }

    private static bool ShouldPrepareEntry(Vessel vessel)
    {
        var bridge = SimulationBridge.Instance;
        var body = bridge?.Universe?.GetDominantBody(vessel.Position);
        if (body?.Atmosphere == null || vessel.IsDestroyed)
            return false;

        bool starship = vessel.Parts.Parts.Any(part =>
            part.Definition.IsStarshipFamily
            && part.Definition.HasVehicleRole("command"));
        bool shipEngines = vessel.Parts.Parts.Any(part =>
            part.Definition.IsStarshipFamily
            && part.Definition.HasVehicleRole("ship_engines"));
        return starship && shipEngines;
    }

    private void EndBurn()
    {
        if (_controlling && SimulationBridge.Instance?.ActiveVessel is { } vessel)
        {
            vessel.Throttle = 0.0;
            vessel.PitchYawRoll = Vector3d.Zero;
            vessel.SASEnabled = _restoreSas;
        }
        _burn = null;
        _controlling = false;
        _deorbitBurn = false;
        _targetPeriapsisRadius = 0.0;
    }
}
