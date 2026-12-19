namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Propulsion;

public enum TowerCatchBurnPhase { Flip, Braking, Cutoff, Caught, Blocked }

/// <summary>Engine count selected from <see cref="TimeS"/> seconds after ignition.</summary>
public readonly record struct TowerCatchEngineStep(double TimeS, int EngineCount);

/// <summary>
/// The single landing burn of a tower catch, as flown on Flight 15: three sea-level Raptors
/// light out of the belly flop and turn the ship upright, the count falls monotonically as the
/// demand drops (three, two, one), and the last engine cuts when the pins can take the drop.
/// No engine relights. It reuses the powered-descent vector law of
/// <see cref="Flight14LandingBurn"/>, with the clearance measured to the cradle and a
/// horizontal channel that homes onto the cradle instead of only damping drift.
/// </summary>
public sealed class TowerCatchBurn
{
    private const double MissedCatchTimeoutS = 10.0;
    private readonly Vessel _ship;
    private readonly CelestialBody _body;
    private readonly Part _engines;
    private readonly TowerCatchBurnDefinition _definition;
    private readonly EngineModelDefinition _model;
    private readonly List<TowerCatchEngineStep> _engineSteps = [];
    private readonly Dictionary<string, int> _startsAtIgnition = [];
    private double _steeringDelayS;
    private double _lastDescent = double.NaN;
    private double _verticalBias;
    private int _engineCount = 3;
    private double _ignitionTime = double.NaN;
    private Vector3d _thrustTrim;
    private Vector3d _previousHorizontalVelocity;
    private Vector3d _lateralAcceleration;
    private bool _hasPreviousHorizontalVelocity;
    private const double LateralAccelerationFilterS = 0.5;
    private bool _settlingOnPins;
    private Vector3d _ignitionAxis;

    private TowerCatchLateralPlanner? _lateralPlanner;
    private int _lateralPlannerEngines;
    private const double LateralObserverTimeConstantS = 1.0;
    private Vector3d _lateralDisturbance;
    private double _disturbanceFilterS;
    /// <summary>Miss, as a multiple of the alignment tolerance, that abandons the settle onto the pins.</summary>
    private const double SettleReleaseFactor = 1.5;

    public TowerCatchBurnPhase Phase { get; private set; } = TowerCatchBurnPhase.Flip;
    public string? BlockReason { get; private set; }
    public IReadOnlyList<TowerCatchEngineStep> EngineSteps => _engineSteps;
    public double CutoffTimeS { get; private set; } = double.NaN;
    public double CaughtTimeS { get; private set; } = double.NaN;
    public double IgnitionClearanceM { get; private set; } = double.NaN;
    public double IgnitionDescentSpeedMps { get; private set; } = double.NaN;
    public TowerCatchCutoffDecision LastCutoffDecision { get; private set; }
    public double MaximumHorizontalMissM { get; private set; }
    public double MaximumAngularRateRadPerSecond { get; private set; }
    /// <summary>Seconds from ignition to the end of the engines' low-thrust start hold.</summary>
    public double StartHoldEndS { get; private set; } = double.NaN;
    /// <summary>Seconds from ignition to the held engines' release to mainstage.</summary>
    public double MainstageS { get; private set; } = double.NaN;
    /// <summary>Seconds from ignition to the end of the flip.</summary>
    public double FlipCompletedS { get; private set; } = double.NaN;
    /// <summary>Horizontal datum offset from the cradle at the end of the flip, in the cradle frame.</summary>
    public Vector3d FlipEndHorizontalOffset { get; private set; }
    public Vector3d FlipEndHorizontalVelocity { get; private set; }
    /// <summary>Roll the pins still need to face the arms, folded to ±90° (rad).</summary>
    public double RollErrorRad { get; private set; }
    /// <summary>Thrust axis the last step commanded, in world axes.</summary>
    public Vector3d LastAimWorld { get; private set; }
    /// <summary>Horizon of the last side-acceleration plan (s).</summary>
    public double LastTimeToGoS { get; private set; }
    /// <summary>Horizontal acceleration the last step asked for (m/s²).</summary>
    public Vector3d LastHorizontalAccelerationCommand { get; private set; }

    public TowerCatchBurn(Vessel ship, CelestialBody body, TowerCatchBurnDefinition definition,
        string seaLevelModelId)
    {
        definition.Validate();
        if (!ship.HasCatchPins) throw new ArgumentException("The ship carries no catch pins.", nameof(ship));
        _ship = ship; _body = body; _definition = definition;
        _engines = ship.Parts.Parts.Single(p => p.Definition.HasVehicleRole("ship_engines"));
        if (!_engines.Definition.ResolvedEngineModels.TryGetValue(seaLevelModelId, out var model))
            throw new ArgumentException($"Unknown sea-level engine model '{seaLevelModelId}'.", nameof(seaLevelModelId));
        _model = model;
    }

    /// <summary>Engine starts beyond the single ignition of each engine since the burn began.</summary>
    public int Relights => _engines.EngineStates.Sum(e =>
        _startsAtIgnition.TryGetValue(e.InstanceId, out int start) ? System.Math.Max(0, e.StartAttempts - start - 1) : 0);

    public double ElapsedS(Universe universe) =>
        double.IsNaN(_ignitionTime) ? 0.0 : universe.CurrentTime - _ignitionTime;

    /// <summary>Pin clearance above the cradle if the ship stood upright at its current centre of mass.</summary>
    public static double UprightPinClearanceM(Vessel ship, double simulationTime)
    {
        var up = ship.CatchTargetUpWorld.Normalized;
        var cradle = ship.GetCatchTargetPositionAt(simulationTime);
        return (ship.CenterOfMass - cradle).Dot(up)
            - ship.CenterOfMassOffsetLocal.Y + ship.CatchPinContactHeightAboveDatumM;
    }

    internal static double FlipFloorMps2(Vessel ship)
    {
        var cluster = ship.Parts.Parts.Single(p => p.Definition.HasVehicleRole("ship_engines"));
        var model = cluster.Definition.ResolvedEngineModels[cluster.EngineStates.First().EngineModelId];
        return cluster.Definition.MinThrottle * (3 * model.RatedThrustSeaLevelN) / ship.TotalMass;
    }

    public void Advance(Universe universe, double interval)
    {
        if (!double.IsFinite(interval) || interval <= 0) throw new ArgumentOutOfRangeException(nameof(interval));
        if (Phase is TowerCatchBurnPhase.Blocked or TowerCatchBurnPhase.Caught) return;
        if (_ship.IsDestroyed || _ship.StructuralControlLost) { Block("vehicle-lost"); return; }

        var windStart = _body.Wind == null ? null : _definition.DriftGuidance?.WindEntry?.WindStart;
        if (double.IsNaN(_ignitionTime))
        {
            _ignitionTime = universe.CurrentTime;
            foreach (var engine in _engines.EngineStates)
                _startsAtIgnition[engine.InstanceId] = engine.StartAttempts;
            IgnitionClearanceM = UprightPinClearanceM(_ship, universe.CurrentTime);
            IgnitionDescentSpeedMps = -(_ship.Velocity - _ship.CatchTargetVelocityWorld).Dot(_ship.CatchTargetUpWorld.Normalized);
            RecordEngines(universe, 3);
            _ignitionAxis = _ship.Orientation.Rotate(Vector3d.Up).Normalized;
            // With a release tilt the engines hold until the controller sends them to mainstage.
            _engines.StartHoldSeconds = _definition.IgnitionHoldSeconds <= 0.0 ? 0.0
                : _definition.IgnitionHoldReleaseTiltDegrees > 0.0 ? double.PositiveInfinity
                : _definition.IgnitionHoldSeconds;
            _engines.StartHoldThrottle = _definition.IgnitionHoldThrottle;
            if (windStart != null)
            {
                // Additional horizontal impulse counters drift away from the
                // target. Higher pressure also gives earlier gimbal authority.
                var vertical = _ship.CatchTargetUpWorld.Normalized;
                var heading = _ignitionAxis - vertical * _ignitionAxis.Dot(vertical);
                double outward = -_ship.GetSurfaceVelocity(_body).Dot(heading.Normalized);
                double blend = windStart.HoldBlend(outward);
                _engines.StartHoldThrottle += windStart.AdditionalThrottle * blend;
                _steeringDelayS = windStart.SteeringDelayS * blend;
            }
        }
        // The belly-flop part of the start: the engines light and hold, the attitude waits.
        bool startHold = Phase == TowerCatchBurnPhase.Flip && _definition.IgnitionHoldSeconds > 0.0
            && _engines.AnyEngineBefore(3, _definition.IgnitionHoldSeconds);
        if (!startHold && _definition.IgnitionHoldSeconds > 0.0 && double.IsNaN(StartHoldEndS))
            StartHoldEndS = ElapsedS(universe);
        if (!startHold && _engines.StartHoldSeconds > 0.0)
        {
            double tiltNow = System.Math.Acos(System.Math.Clamp(_ship.Orientation.Rotate(Vector3d.Up).Normalized
                .Dot(_ship.CatchTargetUpWorld.Normalized), -1.0, 1.0)) * MathUtils.RAD_TO_DEG;
            if (Phase != TowerCatchBurnPhase.Flip || _definition.IgnitionHoldReleaseTiltDegrees <= 0.0
                || tiltNow <= _definition.IgnitionHoldReleaseTiltDegrees)
            {
                _engines.StartHoldSeconds = 0.0;
                MainstageS = ElapsedS(universe);
            }
        }

        if (Phase == TowerCatchBurnPhase.Cutoff)
        {
            CutEngines();
            if (_ship.IsCaught) { Phase = TowerCatchBurnPhase.Caught; CaughtTimeS = ElapsedS(universe); }
            else if (ElapsedS(universe) - CutoffTimeS > MissedCatchTimeoutS) Block("pins-did-not-settle");
            return;
        }
        if (ElapsedS(universe) > _definition.MaximumBurnSeconds) { Block("burn-duration"); return; }
        if (_engines.IsBroken || _engines.FuelDepleted) { Block("engines-unavailable"); return; }

        var up = _ship.CatchTargetUpWorld.Normalized;
        var cradle = _ship.GetCatchTargetPositionAt(universe.CurrentTime);
        var relativeVelocity = _ship.Velocity - _ship.CatchTargetVelocityWorld;
        double verticalSpeed = relativeVelocity.Dot(up);
        var horizontalVelocity = relativeVelocity - up * verticalSpeed;
        var offset = _ship.Position - cradle;
        var horizontalOffset = offset - up * offset.Dot(up);
        MaximumHorizontalMissM = System.Math.Max(MaximumHorizontalMissM, horizontalOffset.Magnitude);
        MaximumAngularRateRadPerSecond = System.Math.Max(MaximumAngularRateRadPerSecond, _ship.AngularVelocity.Magnitude);
        double gravity = _body.GM / (_ship.Position - _body.Position).MagnitudeSquared;
        double pressure = _ship.GetAmbientPressure(_body);

        if (Phase == TowerCatchBurnPhase.Braking)
        {
            var geometry = TowerCatchPinGeometry.Measure(_ship.CatchContactPoints, offset, _ship.Orientation, up,
                _ship.CatchTargetRails, 0.5 * _ship.MaximumDiameter);
            if (geometry.EnabledPins == 2 && geometry.LastPinGapM <= TowerCatchCutoff.MaxGapM)
            {
                var (transverseRate, rollRate) = SplitAngularRate(_ship);
                LastCutoffDecision = TowerCatchCutoff.Decide(geometry, _ship.CatchContactPoints, _ship.TotalMass,
                    gravity, verticalSpeed, horizontalVelocity.Magnitude, transverseRate, rollRate,
                    CatchPinPair.Measure(_ship, cradle, _ship.CatchTargetVelocityWorld, up));
                if (LastCutoffDecision.Commit)
                {
                    Phase = TowerCatchBurnPhase.Cutoff;
                    CutoffTimeS = ElapsedS(universe);
                    CutEngines();
                    RecordEngines(universe, 0);
                    return;
                }
            }
        }

        double clearance = UprightPinClearanceM(_ship, universe.CurrentTime);
        // The burn flies to the pins, not to the ground below them. Far from the tower and low
        // over the cradle, hand over to a leg landing while there is height to do it.
        if (Phase == TowerCatchBurnPhase.Braking
            && clearance < _definition.MissedApproachClearanceM
            && horizontalOffset.Magnitude > _definition.MissedApproachRadiusM)
        { Block("missed-approach"); return; }
        // With rails, "centred enough to descend" is where both fittings would land on their rails
        // with margin, not a fixed radius: the catch zone runs ±9.5 m along the arms.
        double missForHold = horizontalOffset.Magnitude;
        if (_ship.CatchTargetRails.IsDefined && Phase == TowerCatchBurnPhase.Braking)
        {
            var railGeometry = TowerCatchPinGeometry.Measure(_ship.CatchContactPoints, offset, _ship.Orientation, up,
                _ship.CatchTargetRails, 0.5 * _ship.MaximumDiameter);
            if (railGeometry.UsesRails && railGeometry.RailSlackM >= _definition.RailDescentSlackM)
                missForHold = 0.0;
        }
        // Hysteresis: once the ship is centred and below the hold clearance it keeps settling
        // onto the pins unless the miss grows well past the tolerance. Without it a drift that
        // crosses the threshold in the last half metre sent the ship back up to the hold.
        if (Phase == TowerCatchBurnPhase.Braking)
        {
            if (missForHold <= _definition.AlignedMissM && clearance < _definition.AlignmentHoldClearanceM)
                _settlingOnPins = true;
            else if (horizontalOffset.Magnitude > _definition.AlignedMissM * SettleReleaseFactor)
                _settlingOnPins = false;
            if (_settlingOnPins) missForHold = 0.0;
            // The fittings must face the arms before they go between them: a pin lowered
            // beside an arm and then rolled into it strikes the arm from the side. Until the
            // roll is aligned, hold at the hold clearance as for a lateral miss.
            if (_ship.CatchTargetRails.IsDefined && _definition.RollAlignedToleranceDegrees > 0.0
                && clearance < 2.0 * _definition.AlignmentHoldClearanceM
                && System.Math.Abs(PinRollErrorRad(_ship.Orientation, up, _ship.CatchTargetRails.ArmAxisWorld))
                    > _definition.RollAlignedToleranceDegrees * MathUtils.DEG_TO_RAD)
            {
                _settlingOnPins = false;
                missForHold = System.Math.Max(missForHold, 2.0 * _definition.AlignedMissM);
            }
        }
        double targetDown = _definition.TargetDescentSpeedMps(clearance, missForHold);
        double feedForward = targetDown > 0.0
            ? _definition.TargetDecelerationMps2(clearance)
                * System.Math.Max(0, -verticalSpeed) / System.Math.Max(1, targetDown)
            : 0.0;
        double verticalAcceleration = System.Math.Max(0, gravity + feedForward
            + _definition.VerticalDampingPerSecond * (-verticalSpeed - targetDown));
        // Above the terminal gate brake uniformly from the state the flip left onto the gate,
        // not onto a fixed-shape profile: a ship below that profile would otherwise be told
        // to fall faster, ride the throttle floor and arrive early on the horizontal clock.
        if (Phase == TowerCatchBurnPhase.Braking && clearance > _definition.TerminalProfileClearanceM
            && -verticalSpeed > _definition.TargetDescentSpeedMps(_definition.TerminalProfileClearanceM))
            verticalAcceleration = gravity
                + TowerCatchTerminalGuidance.GateDecelerationMps2(_definition, clearance, -verticalSpeed);
        // The descent must not reach the gate before the side channel can bring the ship over
        // the cradle: slow it so the time left matches the shortest lateral manoeuvre.
        if (Phase == TowerCatchBurnPhase.Braking && _definition.LateralAuthorityMps2 > 0.0
            && clearance > _definition.TerminalProfileClearanceM)
        {
            double lateralTime = TowerCatchTerminalGuidance.LateralTimeS(horizontalOffset, horizontalVelocity,
                _definition.LateralAuthorityMps2) * _definition.LateralTimeMargin;
            double gateSpeed = _definition.TargetDescentSpeedMps(_definition.TerminalProfileClearanceM);
            double allowed = System.Math.Max(_definition.ContactDescentSpeedMps,
                2.0 * (clearance - _definition.TerminalProfileClearanceM) / System.Math.Max(1e-3, lateralTime) - gateSpeed);
            if (-verticalSpeed > allowed)
                verticalAcceleration = System.Math.Max(verticalAcceleration,
                    gravity + _definition.VerticalDampingPerSecond * (-verticalSpeed - allowed));
        }
        var timing = _definition.DriftGuidance?.TimedBurn;
        double time = ElapsedS(universe);
        double ratedFlip = 3 * _model.RatedThrustSeaLevelN;
        double floor = _engines.Definition.MinThrottle * ratedFlip / _ship.TotalMass;
        double blendFloor = timing?.Blend(floor) ?? 0;
        if (timing != null && Phase == TowerCatchBurnPhase.Braking)
        {
            // Estimate the uncommanded vertical acceleration at the centre of mass.
            // Differencing datum velocity here would count the rotating lever arm.
            double down = -(_ship.CenterOfMassVelocity - _ship.CatchTargetVelocityWorld).Dot(up);
            double actual = _ship.Orientation.Rotate(_ship.Parts.GetTotalThrust(pressure)).Dot(up) / _ship.TotalMass;
            if (double.IsFinite(_lastDescent))
                _verticalBias += System.Math.Min(1, interval / timing.BiasTimeConstantS)
                    * ((_lastDescent - down) / interval + gravity - actual - _verticalBias);
            _lastDescent = down;
            verticalAcceleration = gravity + timing.Braking(time, down, clearance, _verticalBias);
        }
        double tiltLimit = Phase == TowerCatchBurnPhase.Flip
            ? _definition.FlipMaximumTiltDegrees : _definition.MaximumTiltDegrees;
        // One off-axis Raptor rolls the ship whenever it gimbals far; it only settles.
        if (Phase == TowerCatchBurnPhase.Braking && _engineCount == 1 && _definition.SingleEngineMaximumTiltDegrees > 0.0)
            tiltLimit = System.Math.Min(tiltLimit, _definition.SingleEngineMaximumTiltDegrees);
        double tanTilt = System.Math.Tan(tiltLimit * MathUtils.DEG_TO_RAD);
        // The tilt, and with it the sideways thrust, follows the command only after the attitude
        // lag. Feed back the velocity that the thrust acting now will have produced one lag
        // ahead, so the loop stops leaning toward the cradle before it overshoots it.
        // Use the measured sideways acceleration, not the thrust: in a steady hold the thrust
        // still balances the off-axis engine and aero, while the acceleration is zero.
        if (_hasPreviousHorizontalVelocity)
        {
            var measured = (horizontalVelocity - _previousHorizontalVelocity) / interval;
            double blend = System.Math.Min(1.0, interval / LateralAccelerationFilterS);
            _lateralAcceleration += (measured - _lateralAcceleration) * blend;
        }
        _previousHorizontalVelocity = horizontalVelocity;
        _hasPreviousHorizontalVelocity = true;
        // Close the miss on the descent's own clock: uniform deceleration to rest over the
        // cradle by the time the descent reaches the terminal gate. That trajectory needs no
        // feedback, so the velocity gain stays inside the attitude bandwidth of the lit
        // engines. Below the gate, and while hovering, close at the plain closing gain.
        int lit = Phase == TowerCatchBurnPhase.Flip ? 3 : _engineCount;
        double timeToGate = TowerCatchTerminalGuidance.TimeToGateS(_definition, clearance, -verticalSpeed);
        // Plan the side acceleration through the identified plant, whose tilt reversal makes a
        // feedback law overshoot: null offset and velocity when the descent reaches the gate,
        // never sooner than the shortest horizon the reversal allows. Below the gate, or once
        // the descent has stopped, keep a fixed receding horizon.
        double lateralHorizon = timeToGate > 0.0 && double.IsFinite(timeToGate)
            ? System.Math.Max(_definition.LateralMinimumHorizonS(lit), timeToGate)
            : _definition.LateralMinimumHorizonS(lit);
        LastTimeToGoS = lateralHorizon;
        var planner = LateralPlannerFor(lit);
        var plannedOffset = horizontalOffset;
        if (timing != null && Phase == TowerCatchBurnPhase.Braking)
            plannedOffset += timing.Lead(_ignitionAxis, up, _ship.CatchTargetRails.ArmAxisWorld, blendFloor, time);
        if (windStart != null && Phase == TowerCatchBurnPhase.Braking)
        {
            var across = up.Cross(_ship.CatchTargetRails.ArmAxisWorld).Normalized;
            var wind = _ship.GetSurfaceVelocity(_body) - _ship.GetAirRelativeVelocity(_body);
            plannedOffset += across * (System.Math.Max(0, wind.Dot(across)) * windStart.CrossLeadS);
        }
        var homing = planner.Command(plannedOffset, horizontalVelocity, lateralHorizon);
        // A persistent side force the plant model does not carry (body lift and flap force on
        // the descending hull) is estimated apart from the plant state and cancelled, instead of
        // being folded into a plant state the plan expects to decay.
        if (Phase == TowerCatchBurnPhase.Braking && _disturbanceFilterS > 0.0)
            homing -= _lateralDisturbance / planner.Model.Gain;
        // Approach-velocity schedule: the wanted side velocity toward the cradle never exceeds
        // what the side acceleration available inside the tilt cone can stop in the distance
        // left (κ of it, for the attitude and tilt-reversal lag), and the command closes the
        // velocity error at a gain below the attitude bandwidth. Unlike a fixed-horizon plan it
        // cannot arrive faster than it can brake.
        if (Phase == TowerCatchBurnPhase.Braking && _definition.LateralScheduleGainPerSecond > 0.0)
        {
            double tanCone = System.Math.Tan(_definition.MaximumTiltDegrees * MathUtils.DEG_TO_RAD);
            double lateralAuthority = System.Math.Max(0.1, verticalAcceleration * tanCone);
            var toCradle = -horizontalOffset;
            double distance = toCradle.Magnitude;
            var wantedVelocity = Vector3d.Zero;
            if (distance > 1e-3)
                wantedVelocity = toCradle / distance * System.Math.Min(_definition.LateralScheduleMaximumSpeedMps,
                    System.Math.Min(System.Math.Sqrt(2.0 * _definition.LateralScheduleAuthorityFraction * lateralAuthority * distance),
                        _definition.LateralSchedulePositionGainPerSecond * distance));
            homing = (wantedVelocity - horizontalVelocity) * _definition.LateralScheduleGainPerSecond;
            if (homing.Magnitude > lateralAuthority) homing = homing.Normalized * lateralAuthority;
        }
        if (Phase == TowerCatchBurnPhase.Braking && _definition.LateralStoppingMargin > 0.0
            && clearance > _definition.TerminalProfileClearanceM)
            homing = TowerCatchTerminalGuidance.StoppingCommand(horizontalOffset, horizontalVelocity, homing,
                _definition.LateralStoppingMargin, _definition.LateralStoppingCrossGainPerSecond);
        // The flip turns the ship in its pitch plane, where the body flaps add their authority
        // to the gimbals. A side command out of that plane would make it flip partly in yaw on
        // the gimbals alone: a nose 18° off the tower line stretched the flip from about 6 s
        // to 9–10 s and threw the ship past the tower. The planner takes the side error after.
        // The planner cannot see the throw the flip is about to give (thrust along a still
        // horizontal axis): homing toward the cradle during the flip only adds to it. With
        // the flip aimed at the vertical, the braking plans from the throw that happened.
        if (Phase == TowerCatchBurnPhase.Flip && (_definition.FlipAimsVertical || _definition.FlipAimsRetrograde))
            homing = Vector3d.Zero;
        if (Phase == TowerCatchBurnPhase.Flip)
        {
            var axisNow = _ship.Orientation.Rotate(Vector3d.Up).Normalized;
            var noseHorizontal = axisNow - up * axisNow.Dot(up);
            if (noseHorizontal.MagnitudeSquared > 1e-6)
            {
                noseHorizontal = noseHorizontal.Normalized;
                homing = noseHorizontal * homing.Dot(noseHorizontal);
            }
        }
        // No integral term: the thrust trim below already removes the steady side force of an
        // off-axis Raptor, and a velocity integral is a spring on position (∫v dt = r) that
        // wound up over the slow one-engine approach and carried the ship past the cradle.
        var horizontalAcceleration = homing;
        if (horizontalAcceleration.Magnitude > verticalAcceleration * tanTilt)
            horizontalAcceleration = horizontalAcceleration.Normalized * (verticalAcceleration * tanTilt);
        double demandAcceleration = System.Math.Sqrt(verticalAcceleration * verticalAcceleration
            + horizontalAcceleration.MagnitudeSquared);

        if (Phase == TowerCatchBurnPhase.Flip)
            _engines.SelectEngineCount(3);
        else if (timing != null)
        {
            // Schedule the earliest step. Retain the current count if the next
            // one cannot support the thrust and moment needed for the descent.
            double earliest = _engineCount == 3 ? timing.TwoEngineTime(blendFloor, _model.GimbalRateDegPerS)
                : timing.SingleEngineTargetS;
            bool highForOne = _engineCount == 2 && _definition.SingleEngineMaximumClearanceM > 0
                && clearance > _definition.SingleEngineMaximumClearanceM && verticalSpeed < -0.5;
            if (_engineCount > 1 && !highForOne && time >= earliest)
            {
                int needed = MonotoneLandingEngineSelection.Select(_ship, _body, _engines, _engineCount,
                    demandAcceleration * _ship.TotalMass, pressure, _model.GimbalRangeDeg,
                    _definition.ThrottleHeadroom, _definition.ControlAuthorityMargin);
                int selected = System.Math.Max(needed, _engineCount - 1);
                _engines.SelectEngineCount(selected);
                if (selected != _engineCount) RecordEngines(universe, selected);
                _engineCount = selected;
            }
        }
        else
        {
            // Shutdown is irreversible: keep enough engines to stop the current descent in the
            // clearance that remains, not only to meet this instant's demand.
            double descent = System.Math.Max(0.0, -verticalSpeed);
            double room = System.Math.Max(1.0, clearance - _definition.AlignmentHoldClearanceM);
            double arrestForce = _ship.TotalMass * (gravity + descent * descent / (2.0 * room))
                * _definition.ThrottleHeadroom / _definition.ArrestThrottleHeadroom;
            // Nor may it leave fewer engines than the rest of the profile needs: a ship almost
            // stopped high up has a small demand now, but will fall back onto the braking
            // segment below, which one Raptor cannot fly (it lit one engine 385 m up, fell to
            // 37 m/s and braked at 3.8 m/s² for 40 s).
            double profileForce = _ship.TotalMass * (gravity + System.Math.Max(
                TowerCatchTerminalGuidance.GateDecelerationMps2(_definition, clearance, descent),
                clearance > _definition.TerminalProfileClearanceM ? 0.0 : _definition.TerminalDecelerationMps2));
            arrestForce = System.Math.Max(arrestForce, profileForce);
            // The side acceleration still planned counts too, unclipped by the tilt cone: going
            // to two engines with the lateral braking unfinished leaves them at full throttle
            // and the plan saturated.
            double plannedAcceleration = System.Math.Sqrt(verticalAcceleration * verticalAcceleration
                + homing.MagnitudeSquared);
            // Two Raptors at their floor out-thrust the ship near the end; a count that cannot
            // throttle down to the vertical need would stop the descent and hover.
            double currentFloorAcceleration = _engines.GetFullThrottleThrustMagnitude(pressure)
                * _engines.Definition.MinThrottle / System.Math.Max(1, _ship.TotalMass);
            int selected = MonotoneLandingEngineSelection.Select(_ship, _body, _engines, _engineCount,
                System.Math.Max(plannedAcceleration * _ship.TotalMass, arrestForce), pressure,
                _definition.ControlCalibrationGimbalRangeDeg > 0.0 ? _definition.ControlCalibrationGimbalRangeDeg : _model.GimbalRangeDeg,
                _definition.ThrottleHeadroom, _definition.ControlAuthorityMargin);
            // The last engine settles the ship; it cannot also fly it across. Keep the second
            // engine until the ship is moving slowly and close over the cradle, as on Flight 15
            // where two engines carried it between the arms and one ran for the final second.
            // Two engines at their floor out-thrust the weight, so this only holds while the
            // ship is still coming down; once it stops descending the second engine must go.
            // With TwoEngineHoldAllowsHover the second engine stays even where two at their floor
            // out-thrust the weight: the ship then hovers or rises slightly while it translates
            // between the arms, as Flight 15 did on two Raptors, instead of crossing the last
            // metres on one off-axis engine whose tilt spins it in roll.
            // With SingleEngineMaximumClearanceM the last engine flies alone only for the final
            // metres onto the pins (Flight 15: about one second): two at their floor brake the
            // terminal segment at about its own deceleration, while one off-axis Raptor drifts
            // and rolls the ship over the arms.
            bool highForOne = _definition.SingleEngineMaximumClearanceM > 0.0
                && clearance > _definition.SingleEngineMaximumClearanceM && verticalSpeed < -0.5;
            if (_engineCount == 2 && selected == 1
                && (highForOne || ((_definition.TwoEngineHoldAllowsHover || (verticalSpeed < -0.5
                    && currentFloorAcceleration < verticalAcceleration))
                && (horizontalVelocity.Magnitude > _definition.SingleEngineMaximumLateralSpeedMps
                    || horizontalOffset.Magnitude > _definition.SingleEngineMaximumMissM))))
            {
                selected = 2;
                _engines.SelectEngineCount(2);
            }
            // Nor may the third go while the throw is still being braked: sliding sideways the
            // upright hull meets a strong crossflow, and two engines lost the tilt and tumbled
            // (29° to 66° to 144° in 7 s). Flight 15 kept three Raptors for about 10 s.
            if (_engineCount == 3 && selected < 3 && _definition.TwoEngineMaximumLateralSpeedMps > 0.0
                && verticalSpeed < -0.5
                && horizontalVelocity.Magnitude > _definition.TwoEngineMaximumLateralSpeedMps)
            {
                selected = 3;
                _engines.SelectEngineCount(3);
            }
            // Nor while two engines could not stop the closing speed before the cradle: their side
            // acceleration is the vertical need times the tan of the tilt limit, and a ship that
            // steps down closing faster than that overshoots the arms.
            if (_engineCount == 3 && selected < 3 && _definition.TwoEngineLateralStoppingFraction > 0.0
                && verticalSpeed < -0.5
                && TowerCatchTerminalGuidance.StoppingDecelerationMps2(horizontalOffset, horizontalVelocity)
                    > _definition.TwoEngineLateralStoppingFraction * System.Math.Max(gravity, verticalAcceleration)
                        * System.Math.Tan(_definition.MaximumTiltDegrees * MathUtils.DEG_TO_RAD))
            {
                selected = 3;
                _engines.SelectEngineCount(3);
            }
            // Roll onto the arms on three engines, whose differential gimbal leaves no side force.
            if (_engineCount == 3 && selected < 3 && _definition.ThreeEngineHoldUntilRollAligned
                && _ship.CatchTargetRails.IsDefined && verticalSpeed < -0.5
                && System.Math.Abs(PinRollErrorRad(_ship.Orientation, up, _ship.CatchTargetRails.ArmAxisWorld))
                    > _definition.RollAlignedToleranceDegrees * MathUtils.DEG_TO_RAD)
            {
                selected = 3;
                _engines.SelectEngineCount(3);
            }
            if (_definition.EngineStepDownOneAtATime && selected < _engineCount - 1)
            {
                selected = _engineCount - 1;
                _engines.SelectEngineCount(selected);
            }
            if (selected != _engineCount)
                RecordEngines(universe, selected);
            _engineCount = selected;
        }

        // The lit engines cannot throttle below their floor. Steer that surplus into the homing
        // direction inside the tilt cone instead of spending it all as extra climb.
        double floorAcceleration = _engines.GetFullThrottleThrustMagnitude(pressure)
            * _engines.Definition.MinThrottle / System.Math.Max(1, _ship.TotalMass);
        if (tanTilt > 1e-9 && homing.MagnitudeSquared > 1e-6 && floorAcceleration > demandAcceleration)
        {
            double sinTilt = System.Math.Sin(tiltLimit * MathUtils.DEG_TO_RAD);
            double lateral = System.Math.Min(System.Math.Sqrt(System.Math.Max(0,
                    floorAcceleration * floorAcceleration - verticalAcceleration * verticalAcceleration)),
                System.Math.Min(floorAcceleration * sinTilt, homing.Magnitude));
            if (lateral > horizontalAcceleration.Magnitude)
                horizontalAcceleration = homing.Normalized * lateral;
            verticalAcceleration = System.Math.Max(verticalAcceleration,
                System.Math.Sqrt(System.Math.Max(0, floorAcceleration * floorAcceleration - lateral * lateral)));
        }

        if (Phase == TowerCatchBurnPhase.Braking)
        {
            planner.Advance(horizontalAcceleration, interval);
            if (_disturbanceFilterS > 0.0)
            {
                var residual = _lateralAcceleration - planner.ModelAcceleration;
                _lateralDisturbance += (residual - _lateralDisturbance)
                    * System.Math.Min(1.0, interval / _disturbanceFilterS);
            }
            else
            {
                planner.Observe(_lateralAcceleration, interval, LateralObserverTimeConstantS);
            }
        }
        var thrustAcceleration = up * verticalAcceleration + horizontalAcceleration;
        var aim = thrustAcceleration.MagnitudeSquared > 1e-12 ? thrustAcceleration.Normalized : up;
        // Retrograde predictor-corrector braking: thrust along the reversed velocity (no
        // crossflow, no tilt reversals for the slow powered attitude loop), turned off it by the
        // Newton step that moves the predicted end of the braking over the cradle.
        if (Phase == TowerCatchBurnPhase.Braking && _definition.RetrogradeSteeringMaximumDegrees > 0.0)
        {
            var relative = _ship.Velocity - _ship.CatchTargetVelocityWorld;
            if (relative.Magnitude > _definition.RetrogradeHandoverSpeedMps
                && clearance > _definition.RetrogradeHandoverClearanceM)
            {
                double gravityNow = gravity;
                double plannedThrust = System.Math.Max(gravityNow + 0.5, verticalAcceleration
                    / System.Math.Max(0.3, -relative.Normalized.Dot(up)));
                var miss = PredictBrakingEnd(horizontalOffset, relative, up, gravityNow, plannedThrust, Vector3d.Zero, 0.0);
                var steeredAim = -relative.Normalized;
                if (miss.Magnitude > 0.5)
                {
                    var direction = -miss.Normalized;
                    double probe = 2.0 * MathUtils.DEG_TO_RAD;
                    var probed = PredictBrakingEnd(horizontalOffset, relative, up, gravityNow, plannedThrust, direction, probe);
                    double sensitivity = (miss.Magnitude - probed.Dot(miss.Normalized)) / probe;
                    double steer = sensitivity > 1e-3 ? miss.Magnitude / sensitivity : 0.0;
                    steer = System.Math.Clamp(steer, 0.0, _definition.RetrogradeSteeringMaximumDegrees * MathUtils.DEG_TO_RAD);
                    steeredAim = (steeredAim * System.Math.Cos(steer) + direction * System.Math.Sin(steer)).Normalized;
                }
                LastPredictedBrakingMissM = miss.Magnitude;
                aim = steeredAim;
                // Never steeper than the braking tilt limit.
                double tiltNow = System.Math.Acos(System.Math.Clamp(aim.Dot(up), -1.0, 1.0));
                double cap = _definition.MaximumTiltDegrees * MathUtils.DEG_TO_RAD;
                if (tiltNow > cap)
                {
                    var tiltAxis = up.Cross(aim);
                    if (tiltAxis.MagnitudeSquared > 1e-12)
                        aim = Quaterniond.FromAxisAngle(tiltAxis.Normalized, cap).Rotate(up).Normalized;
                }
            }
        }
        // Upright with the throw still sideways, the vertical is an unstable attitude (the air
        // meets the hull across); the retrograde air-relative direction is the neutral one, so
        // the flip may turn straight onto it.
        if (Phase == TowerCatchBurnPhase.Flip && _definition.FlipAimsRetrograde)
        {
            var airNow = _ship.GetAirRelativeVelocity(_body);
            if (airNow.Magnitude > 1.0)
            {
                var retrograde = -airNow.Normalized;
                // Never steeper than the braking tilt limit.
                double tiltNow = System.Math.Acos(System.Math.Clamp(retrograde.Dot(up), -1.0, 1.0));
                double cap = _definition.MaximumTiltDegrees * MathUtils.DEG_TO_RAD;
                if (tiltNow > cap)
                {
                    var tiltAxis = up.Cross(retrograde);
                    if (tiltAxis.MagnitudeSquared > 1e-12)
                        retrograde = Quaterniond.FromAxisAngle(tiltAxis.Normalized, cap).Rotate(up).Normalized;
                }
                aim = retrograde;
            }
            // The flip throws the ship along its nose heading. A heading a few degrees off the
            // cradle line (3.6° in the 50 Hz game ignition) leaves 10-15 m of cross-track that
            // the upright braking cannot remove. While the axis still lies well over, a small
            // horizontal aim component across the heading turns it (yaw about the vertical)
            // onto the cradle line before the axis rises.
            if (_definition.FlipHeadingSteerGain > 0.0 && horizontalOffset.Magnitude > 1.0)
            {
                var axisWorld = _ship.Orientation.Rotate(Vector3d.Up).Normalized;
                var heading = axisWorld - up * axisWorld.Dot(up);
                if (heading.Magnitude > System.Math.Sin(_definition.FlipHeadingSteerMinimumTiltDegrees * MathUtils.DEG_TO_RAD))
                {
                    var nose = heading.Normalized;
                    var toCradle = -horizontalOffset.Normalized;
                    // Against fixed arms the line that matters is the arm axis: the rails take up an
                    // offset along it, so steering the nose at the cradle point turns the pins off
                    // the arms.
                    if (_definition.FlipHeadingSteerAlongArms && _ship.CatchTargetRails.IsDefined)
                    {
                        var arms = _ship.CatchTargetRails.ArmAxisWorld - up * _ship.CatchTargetRails.ArmAxisWorld.Dot(up);
                        if (arms.MagnitudeSquared > 1e-12)
                            toCradle = arms.Normalized * (arms.Dot(toCradle) < 0.0 ? -1.0 : 1.0);
                    }
                    var across = toCradle - nose * toCradle.Dot(nose);
                    aim = (aim + across * _definition.FlipHeadingSteerGain).Normalized;
                }
            }
        }
        // Keep the braking close to retrograde while the air is fast: an upright, finless hull
        // turned across the relative wind takes a destabilising crossflow moment the Raptors
        // cannot hold (two engines, 50 m/s sideways: 29° to 141° of tilt in 7 s). Aiming the
        // thrust within a bounded angle of attack of the air-relative velocity keeps that
        // moment small; the position correction lives inside that cone.
        if (Phase == TowerCatchBurnPhase.Braking && _definition.MaximumBrakingAngleOfAttackDegrees > 0.0)
        {
            var air = _ship.GetAirRelativeVelocity(_body);
            if (air.Magnitude > _definition.BrakingAngleOfAttackSpeedMps)
            {
                var retrograde = -air.Normalized;
                double limit = _definition.MaximumBrakingAngleOfAttackDegrees * MathUtils.DEG_TO_RAD;
                double angle = System.Math.Acos(System.Math.Clamp(aim.Dot(retrograde), -1.0, 1.0));
                if (angle > limit)
                {
                    var turnAxis = retrograde.Cross(aim);
                    aim = turnAxis.MagnitudeSquared > 1e-12
                        ? Quaterniond.FromAxisAngle(turnAxis.Normalized, limit).Rotate(retrograde).Normalized
                        : retrograde;
                }
            }
        }
        // Ring Raptors sit off the axis, so the gimbals that hold attitude also turn the thrust
        // off the axis. Point the axis so the measured thrust, not the axis, lands on the aim.
        var bodyThrust = _ship.Parts.GetTotalThrust(pressure);
        if (Phase == TowerCatchBurnPhase.Braking && bodyThrust.MagnitudeSquared > 1.0)
        {
            var axisWorld = _ship.Orientation.Rotate(Vector3d.Up).Normalized;
            var offAxis = _ship.Orientation.Rotate(bodyThrust).Normalized - axisWorld;
            offAxis -= up * offAxis.Dot(up);
            double blend = System.Math.Min(1.0, interval / _definition.ThrustTrimTimeConstantS);
            _thrustTrim += (offAxis - _thrustTrim) * blend;
            aim = (aim - _thrustTrim).Normalized;
        }
        // Start steering at low pressure to allow for gimbal slew. Only the
        // attitude reference moves to this clock. Staging still uses ignition.
        double steeringTime = time - _definition.HeldSteeringStartS - _steeringDelayS;
        if (timing != null && Phase == TowerCatchBurnPhase.Flip)
            aim = timing.PitchAim(_ship, up, aim, steeringTime, floor);
        if (startHold && (_definition.HeldSteeringStartS == 0 || steeringTime < 0)) aim = _ignitionAxis;
        LastAimWorld = aim;
        LastHorizontalAccelerationCommand = horizontalAcceleration;
        _ship.SASEnabled = false;
        _ship.PilotRateEnvelopeEnabled = false;
        _ship.FlapCommandOverride = null;
        double flipDamping = _definition.FlipAttitudeDampingGain
            + (timing?.Damping(steeringTime, floor, _model.GimbalRateDegPerS) ?? 0);
        double gainScale = AttitudeGuidance.GimbalGainScale(_engines, _definition.ControlCalibrationGimbalRangeDeg);
        // The flip saturates pitch on the flaps; a torque-space flap allocation then gives up
        // roll first (its inertia is about 25 times smaller) and the roll limit-cycles at
        // ±40–50°/s. Solve the flaps in angular acceleration with roll first, as the glide does.
        if (_definition.BurnAllocationRollPriority > 0.0)
        {
            var inertia = _ship.GetMassProperties().InertiaBody;
            _ship.BodyFlapAllocationAxisWeights = inertia.M11 > 0.0 && inertia.M22 > 0.0 && inertia.M33 > 0.0
                ? new Vector3d(1.0, _definition.BurnAllocationRollPriority * inertia.M11 / inertia.M22, inertia.M11 / inertia.M33)
                : null;
        }
        if (Phase == TowerCatchBurnPhase.Flip && !startHold && _definition.FlipPlannedAuthorityFraction > 0.0)
            _ship.PitchYawRoll = AttitudeGuidance.ComputeTimeOptimalAxisPointingCommand(_ship.Orientation, Vector3d.Up,
                // The gimbals are asked for the command's share of their own envelope; the flaps,
                // fading as the axis rises, add theirs on top. Plan and scale on the gimbals.
                aim, _ship.AngularVelocity, _ship.Parts.GetDifferentialTVCAngularAccelerationEnvelope(pressure),
                _ship.Parts.GetDifferentialTVCAngularAccelerationEnvelope(pressure), _definition.FlipPlannedAuthorityFraction,
                _definition.FlipMaximumRateDegPerS * MathUtils.DEG_TO_RAD, _definition.FlipRateGainPerSecond,
                rollDampingGain: gainScale * _definition.FlipRollDampingGain);
        else
        _ship.PitchYawRoll = AttitudeGuidance.ComputeAxisPointingCommand(_ship.Orientation, Vector3d.Up,
            aim, _ship.AngularVelocity, gainScale * _definition.ProportionalAttitudeGain,
            gainScale * (Phase == TowerCatchBurnPhase.Flip ? flipDamping : _definition.AttitudeDampingGain),
            // An off-axis Raptor rolls the ship; a free roll turns its steady side force around
            // the vertical and the homing then orbits the cradle instead of closing on it.
            rollDampingGain: gainScale * (Phase == TowerCatchBurnPhase.Flip ? _definition.FlipRollDampingGain : _definition.RollDampingGain));
        // Upright and sliding sideways, the forward flaps on the ogive sit in a strong
        // crossflow far from the centre of mass: driven by the full, often saturated, attitude
        // command they disturb more than they help, and the gimbals lose the tilt the braking
        // needs. They follow a reduced share of it.
        if (Phase == TowerCatchBurnPhase.Braking && _definition.BrakingFlapCommandScale < 1.0)
            _ship.FlapCommandOverride = _ship.PitchYawRoll * _definition.BrakingFlapCommandScale;
        // In the flip the pitch demand saturates the flaps, and the allocator's pattern turns
        // asymmetric: the plates sit off the axis and move at a finite rate, so they put a lagging
        // roll moment on the axis with about 1/25 of the transverse inertia, which limit-cycled
        // at ±30°/s and stalled the flip (2026-12-15 sweep). Symmetric pairs keep the pitch
        // authority and leave roll to the gimbals.
        _ship.BodyFlapSymmetricPairs = Phase == TowerCatchBurnPhase.Flip && _definition.FlipFlapsSymmetric;
        if (Phase == TowerCatchBurnPhase.Braking && _ship.CatchTargetRails.IsDefined)
        {
            double rollError = PinRollErrorRad(_ship.Orientation, up, _ship.CatchTargetRails.ArmAxisWorld);
            RollErrorRad = rollError;
            // Roll only once the ship is nearly upright and close to the arms. Rolling a ship
            // tilted 25-36 degrees spins its tilt around the vertical and throws it sideways.
            double tilt = System.Math.Acos(System.Math.Clamp(
                _ship.Orientation.Rotate(Vector3d.Up).Normalized.Dot(up), -1.0, 1.0));
            if (tilt <= _definition.RollAlignmentMaximumTiltDegrees * MathUtils.DEG_TO_RAD
                && clearance <= _definition.RollAlignmentClearanceM
                && _engineCount >= _definition.RollAlignmentMinimumEngines)
            {
                var command = _ship.PitchYawRoll;
                double roll = System.Math.Clamp(_definition.RollAlignmentGain * rollError,
                    -_definition.RollAlignmentCommandLimit, _definition.RollAlignmentCommandLimit);
                _ship.PitchYawRoll = new Vector3d(command.X, command.Y,
                    System.Math.Clamp(command.Z + roll, -1.0, 1.0));
            }
        }
        if (Phase == TowerCatchBurnPhase.Flip)
        {
            // The Raptors brake through the flip as the axis rises: once it is within the
            // throttle-up tilt of the vertical, the throttle carries the profile's vertical need
            // through cos(tilt). Lower down they idle at their floor, where more thrust would
            // only throw the ship sideways.
            double flipThrottle = _engines.Definition.MinThrottle;
            if (timing != null)
                flipThrottle = System.Math.Max(flipThrottle, timing.MinimumFlipAccelerationMps2 * _ship.TotalMass / ratedFlip);
            double cosTilt = _ship.Orientation.Rotate(Vector3d.Up).Normalized.Dot(up);
            if (_definition.FlipThrottleUpTiltDegrees > 0.0
                && cosTilt >= System.Math.Cos(_definition.FlipThrottleUpTiltDegrees * MathUtils.DEG_TO_RAD))
                flipThrottle = System.Math.Max(flipThrottle, System.Math.Min(1.0,
                    verticalAcceleration * _ship.TotalMass / System.Math.Max(0.2, cosTilt)
                        / System.Math.Max(1, _engines.GetFullThrottleThrustMagnitude(pressure))));
            if (startHold) flipThrottle = _engines.Definition.MinThrottle;
            _ship.Throttle = _engines.ApplyThrottleFloor(flipThrottle);
            if (startHold) return;
            // The time-optimal flip ends once it has stopped turning near the braking aim; the
            // plain loop hands over 15° short of it, still turning.
            bool flipDone = _definition.FlipPlannedAuthorityFraction > 0.0
                ? _ship.Orientation.Rotate(Vector3d.Up).Dot(aim) >= System.Math.Cos(_definition.FlipEndErrorDegrees * MathUtils.DEG_TO_RAD)
                    && _ship.AngularVelocity.Magnitude <= _definition.FlipEndRateDegPerS * MathUtils.DEG_TO_RAD
                : _ship.Orientation.Rotate(Vector3d.Up).Dot(aim) >= System.Math.Cos(15 * MathUtils.DEG_TO_RAD);
            if (flipDone)
            {
                Phase = TowerCatchBurnPhase.Braking;
                // The wind-entry planner has less time to correct drift with
                // slow actuators, especially when the first cut is advanced.
                // Latch at handover so mass depletion cannot switch the filter.
                _disturbanceFilterS = _definition.DisturbanceFilterS(_body.Wind != null,
                    _model.GimbalRateDegPerS, blendFloor);
                LateralPlannerFor(_engineCount).Initialize(_lateralAcceleration);
                FlipCompletedS = ElapsedS(universe);
                FlipEndHorizontalOffset = horizontalOffset;
                FlipEndHorizontalVelocity = horizontalVelocity;
            }
            return;
        }
        // The throttle holds the vertical channel and the tilt carries the side force. Thrust
        // sized to the commanded total along a lagging axis would turn a tilt past the aim
        // into extra side acceleration; sized to the vertical need through the actual tilt it
        // equals the commanded total once the axis is on the aim.
        double axisUp = System.Math.Max(0.5, _ship.Orientation.Rotate(Vector3d.Up).Normalized.Dot(up));
        double rated = _engines.GetFullThrottleThrustMagnitude(pressure);
        if (timing != null)
        {
            double limit = timing.ThrustLimitMps2;
            if (time - FlipCompletedS < timing.BrakeRampEndS)
            {
                double progress = System.Math.Clamp((time - FlipCompletedS) / timing.BrakeRampS, 0, 1);
                limit = System.Math.Min(limit, System.Math.Max(timing.MinimumFlipAccelerationMps2, floor)
                    + progress * timing.BrakeRampMps2);
            }
            verticalAcceleration = System.Math.Min(verticalAcceleration, axisUp * limit);
        }
        _ship.Throttle = _engines.ApplyThrottleFloor(System.Math.Max(_engines.Definition.MinThrottle,
            verticalAcceleration * _ship.TotalMass / axisUp / System.Math.Max(1, rated)));
    }

    /// <summary>Lateral miss (m) of the braking end the retrograde predictor saw last.</summary>
    public double LastPredictedBrakingMissM { get; private set; }

    /// <summary>
    /// Horizontal offset from the cradle where a braking flown along the reversed velocity
    /// (turned by <paramref name="steerRad"/> toward <paramref name="steerDirection"/>) at a
    /// constant thrust acceleration comes to the handover speed or clearance: a point-mass
    /// prediction at 0.1 s steps, gravity uniform.
    /// </summary>
    private Vector3d PredictBrakingEnd(Vector3d horizontalOffset, Vector3d relativeVelocity, Vector3d up,
        double gravity, double thrustAcceleration, Vector3d steerDirection, double steerRad)
    {
        var r = horizontalOffset;
        var v = relativeVelocity;
        const double dt = 0.1;
        for (int i = 0; i < 600; i++)
        {
            if (v.Magnitude < _definition.RetrogradeHandoverSpeedMps || v.Dot(up) >= 0.0) break;
            var direction = -v.Normalized;
            if (steerRad > 0.0)
                direction = (direction * System.Math.Cos(steerRad) + steerDirection * System.Math.Sin(steerRad)).Normalized;
            var acceleration = direction * thrustAcceleration - up * gravity;
            v += acceleration * dt;
            var step = v * dt;
            r += step - up * step.Dot(up);
        }
        return r;
    }

    /// <summary>
    /// Roll about the vehicle axis that turns the pin direction (body ±Z) across the arms, so
    /// each fitting faces a rail. Either pin may take either arm, so the error folds to ±90°.
    /// </summary>
    public static double PinRollErrorRad(Quaterniond orientation, Vector3d upWorld, Vector3d armAxisWorld)
    {
        var axis = orientation.Rotate(Vector3d.Up).Normalized;
        var pins = orientation.Rotate(Vector3d.Forward);
        var across = upWorld.Normalized.Cross(armAxisWorld).Normalized;
        var pinsPlane = (pins - axis * pins.Dot(axis)).Normalized;
        var acrossPlane = (across - axis * across.Dot(axis)).Normalized;
        double angle = System.Math.Atan2(pinsPlane.Cross(acrossPlane).Dot(axis), pinsPlane.Dot(acrossPlane));
        if (angle > 0.5 * System.Math.PI) angle -= System.Math.PI;
        if (angle < -0.5 * System.Math.PI) angle += System.Math.PI;
        return angle;
    }

    /// <summary>
    /// Roll (rad, ±π) of the belly (body −X) away from the vertical plane through the vehicle
    /// axis, measured about the axis. Zero when the belly faces straight down: the flip then
    /// turns the ship about its pitch axis, where the body flaps add their authority to the
    /// gimbals. A rolled ship must flip partly in yaw on the gimbals alone.
    /// </summary>
    public static double BellyRollFromVerticalRad(Quaterniond orientation, Vector3d upWorld)
    {
        var axis = orientation.Rotate(Vector3d.Up).Normalized;
        var belly = orientation.Rotate(-Vector3d.Right).Normalized;
        var down = -upWorld.Normalized;
        var downPlane = down - axis * down.Dot(axis);
        if (downPlane.MagnitudeSquared < 1e-12) return 0.0;
        downPlane = downPlane.Normalized;
        return System.Math.Atan2(belly.Cross(downPlane).Dot(axis), belly.Dot(downPlane));
    }

    /// <summary>Angular rate across the vehicle axis (pitch and yaw) and about it (roll).</summary>
    public static (double Transverse, double Roll) SplitAngularRate(Vessel ship)
    {
        var axis = ship.Orientation.Rotate(Vector3d.Up).Normalized;
        double roll = ship.AngularVelocity.Dot(axis);
        return ((ship.AngularVelocity - axis * roll).Magnitude, roll);
    }

    // The plant follows the lit engines; the planner keeps its internal state across a change.
    private TowerCatchLateralPlanner LateralPlannerFor(int litEngines)
    {
        if (_lateralPlanner == null || _lateralPlannerEngines != litEngines)
        {
            var model = _definition.LateralPlant(litEngines);
            _lateralPlanner = _lateralPlanner == null
                ? new TowerCatchLateralPlanner(model, _definition.LateralPlanSmoothingS2)
                : _lateralPlanner.WithModel(model);
            _lateralPlannerEngines = litEngines;
        }
        return _lateralPlanner;
    }

    private void CutEngines()
    {
        _engines.SelectEngineCount(0);
        _ship.Throttle = 0.0;
        _ship.PitchYawRoll = Vector3d.Zero;
        _ship.FlapCommandOverride = null;
        _ship.BodyFlapSymmetricPairs = false;
    }

    private void RecordEngines(Universe universe, int count) =>
        _engineSteps.Add(new TowerCatchEngineStep(ElapsedS(universe), count));

    private void Block(string reason)
    {
        BlockReason = reason;
        Phase = TowerCatchBurnPhase.Blocked;
        CutEngines();
    }
}
