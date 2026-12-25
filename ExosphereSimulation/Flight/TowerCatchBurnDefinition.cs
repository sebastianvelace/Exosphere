namespace Exosphere.Simulation.Flight;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Profile of the single landing burn that ends in a tower catch. The burn flips the ship
/// out of the belly flop on three Raptors, brakes on a constant-deceleration segment, and
/// eases onto the pins on a gentler terminal segment. The heights are pin clearance above
/// the cradle, not altitude above the ground.
/// </summary>
public sealed class TowerCatchBurnDefinition
{
    /// <summary>Braking side guidance about the centre of percussion. Null keeps the identified-plant planner.</summary>
    [JsonPropertyName("terminalSteering")] public TowerCatchTerminalSteering? TerminalSteering { get; set; }
    [JsonPropertyName("driftGuidance")] public TowerCatchDriftGuidance? DriftGuidance { get; set; }
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("assumptions")] public string Assumptions { get; set; } = "";
    /// <summary>Ground distance short of the tower to ignite with no horizontal glide (m).</summary>
    [JsonPropertyName("ignitionLeadM")] public double IgnitionLeadM { get; set; }
    /// <summary>Extra lead per m/s of horizontal glide toward the tower at ignition (s).</summary>
    [JsonPropertyName("ignitionLeadPerGlideSeconds")] public double IgnitionLeadPerGlideSeconds { get; set; }
    /// <summary>Glide speed above which the lead stops growing (m/s); faster flight is still far out.</summary>
    [JsonPropertyName("ignitionLeadMaximumGlideMps")] public double IgnitionLeadMaximumGlideMps { get; set; }
    /// <summary>Altitude below which the belly flop steers its glide toward the ignition point (m).</summary>
    [JsonPropertyName("terminalGlideAltitudeM")] public double TerminalGlideAltitudeM { get; set; }
    /// <summary>Largest glide speed the steering asks for (m/s).</summary>
    [JsonPropertyName("glideMaximumClosingSpeedMps")] public double GlideMaximumClosingSpeedMps { get; set; }
    /// <summary>Closing speed per metre to the ignition point the glide aims for (1/s).</summary>
    [JsonPropertyName("glideClosingGainPerSecond")] public double GlideClosingGainPerSecond { get; set; }
    /// <summary>Turn rate the glide predictor plans with; below the measured ~0.1 rad/s (rad/s).</summary>
    [JsonPropertyName("glidePlanningTurnRateRadPerS")] public double GlidePlanningTurnRateRadPerS { get; set; }
    /// <summary>Horizontal acceleration the belly-flop lift gives when turned fully sideways (m/s²).</summary>
    [JsonPropertyName("glideLiftAccelerationMps2")] public double GlideLiftAccelerationMps2 { get; set; }
    /// <summary>
    /// Seconds before ignition over which the belly-flop lift turns onto the line to the tower.
    /// In the near-vertical fall the nose leans toward the lift, so a glide still turning at
    /// ignition lights with the nose, and the flip throw along it, off the tower line.
    /// </summary>
    [JsonPropertyName("glideFinalAlignmentSeconds")] public double GlideFinalAlignmentSeconds { get; set; }
    /// <summary>Gain from glide velocity error to commanded horizontal acceleration (1/s).</summary>
    [JsonPropertyName("glideVelocityGainPerSecond")] public double GlideVelocityGainPerSecond { get; set; }
    /// <summary>Time the flip and spool take before the braking profile holds (s).</summary>
    [JsonPropertyName("flipLeadSeconds")] public double FlipLeadSeconds { get; set; }
    /// <summary>
    /// Seconds the lit Raptors hold at a low chamber pressure before they ramp and the ship
    /// pitches up (s). Flights 11-15 pitch up 3.0-3.75 s after the first engine lights, with
    /// under 1 m/s of speed rise. Zero lights straight into the ramp and the flip.
    /// </summary>
    [JsonPropertyName("ignitionHoldSeconds")] public double IgnitionHoldSeconds { get; set; }
    /// <summary>Begin steering this long after the ignition command, while the engines
    /// are still held. Zero preserves the wait until pressure release.</summary>
    [JsonPropertyName("heldSteeringStartS")] public double HeldSteeringStartS { get; set; }
    /// <summary>Pre-ignition nose-up trim to limit horizontal drift during startup.</summary>
    [JsonPropertyName("heldTrimDeg")] public double HeldTrimDeg { get; set; }
    [JsonPropertyName("heldTrimStartM")] public double HeldTrimStartM { get; set; }
    [JsonPropertyName("heldTrimDepthM")] public double HeldTrimDepthM { get; set; }
    /// <summary>Lowest angle of attack the trim leaves for the held start (deg). Zero keeps the plain trim.</summary>
    [JsonPropertyName("heldMinimumAngleDeg")] public double HeldMinimumAngleDeg { get; set; }
    /// <summary>Delay of the held pitch start per degree the nose has already risen since ignition (s/deg); it starts sooner after a drop.</summary>
    [JsonPropertyName("heldTiltTimingSPerDeg")] public double HeldTiltTimingSPerDeg { get; set; }
    /// <summary>
    /// Mount ids in the order the step-downs keep them lit, last to shut down first; empty keeps the
    /// cluster order. The last engine leans the ship so that its thrust passes through the centre of
    /// mass: off the axis on the line of the catch pins it holds one pin above the other.
    /// </summary>
    [JsonPropertyName("engineSelectionOrder")] public string[] EngineSelectionOrder { get; set; } = [];
    /// <summary>Largest share of the gimbal range the burn spends on roll, 0–1; one leaves it uncapped.</summary>
    [JsonPropertyName("gimbalRollShare")] public double GimbalRollShare { get; set; } = 1.0;
    /// <summary>Throttle fraction of the start hold, below the running floor.</summary>
    [JsonPropertyName("ignitionHoldThrottle")] public double IgnitionHoldThrottle { get; set; }
    /// <summary>
    /// Tilt from the vertical below which the held engines go to mainstage (deg). The pitch-up
    /// starts on the held engines; on Flight 15 the long plumes appear about half way through
    /// the rotation. Zero releases the hold with the pitch-up.
    /// </summary>
    [JsonPropertyName("ignitionHoldReleaseTiltDegrees")] public double IgnitionHoldReleaseTiltDegrees { get; set; }
    /// <summary>Angle of attack the physical catch glide settles to below the descent's terminal speed (deg).</summary>
    [JsonPropertyName("glideTerminalAngleOfAttackDegrees")] public double GlideTerminalAngleOfAttackDegrees { get; set; } = 83.0;
    /// <summary>Speed below which the physical catch glide points its nose along the line to the cradle (m/s).</summary>
    [JsonPropertyName("glideTerminalHeadingSpeedMps")] public double GlideTerminalHeadingSpeedMps { get; set; } = 700.0;
    /// <summary>Altitude below which the physical glide lines its nose up with the approach axis for the flip (m).</summary>
    [JsonPropertyName("glideFinalAlignmentAltitudeM")] public double GlideFinalAlignmentAltitudeM { get; set; } = 4000.0;
    /// <summary>Drift speed along the nose per degree of angle of attack off the zero-drift angle (m/s per degree, identified).</summary>
    [JsonPropertyName("glideDriftPerDegreeMps")] public double GlideDriftPerDegreeMps { get; set; } = 2.4;
    /// <summary>Angle of attack at which the terminal belly flop sinks without drifting (deg, identified).</summary>
    [JsonPropertyName("glideZeroDriftAngleDegrees")] public double GlideZeroDriftAngleDegrees { get; set; } = 89.0;
    /// <summary>Trimmable angle-of-attack range of the terminal belly flop at catch mass (deg).</summary>
    [JsonPropertyName("glideMinimumAngleOfAttackDegrees")] public double GlideMinimumAngleOfAttackDegrees { get; set; } = 80.0;
    [JsonPropertyName("glideMaximumAngleOfAttackDegrees")] public double GlideMaximumAngleOfAttackDegrees { get; set; } = 102.0;
    /// <summary>Horizontal distance below which the glide takes its approach axis from the nose instead of the cradle (m).</summary>
    [JsonPropertyName("glideAxisMinimumDistanceM")] public double GlideAxisMinimumDistanceM { get; set; } = 200.0;
    /// <summary>Slew rate of the physical glide's attitude reference in the terminal glide (rad/s).</summary>
    [JsonPropertyName("glideReferenceSlewRateRadPerSecond")] public double GlideReferenceSlewRateRadPerSecond { get; set; } = 0.15;
    /// <summary>Half-angle of the cone about the approach axis the glide may turn its nose through (deg).</summary>
    [JsonPropertyName("glideNoseConeDegrees")] public double GlideNoseConeDegrees { get; set; } = 30.0;
    /// <summary>Largest heading rate the physical glide asks of its nose (deg/s).</summary>
    [JsonPropertyName("glideHeadingRateDegPerS")] public double GlideHeadingRateDegPerS { get; set; } = 6.0;
    /// <summary>Largest lead of the physical glide's attitude reference over the ship (deg).</summary>
    [JsonPropertyName("glideMaximumReferenceLeadDegrees")] public double GlideMaximumReferenceLeadDegrees { get; set; } = 20.0;
    /// <summary>Along-nose acceleration per degree below 90° on the belly flop (m/s² per degree).</summary>
    [JsonPropertyName("glideLiftPerDegreeMps2")] public double GlideLiftPerDegreeMps2 { get; set; } = 0.175;
    /// <summary>Altitude at which the terminal glide guidance aims to reach the ignition point at rest (m).</summary>
    /// <summary>
    /// Altitude below which the single burn may light (0 = any). The ignition rule compares the
    /// descent with the braking profile, which a steep hypersonic entry also meets: without
    /// this arming the physical glide lit the burn at 38 km and 700 m/s. The flown burn lights
    /// out of the subsonic belly flop.
    /// </summary>
    [JsonPropertyName("ignitionArmAltitudeM")] public double IgnitionArmAltitudeM { get; set; }
    [JsonPropertyName("glideAimAltitudeM")] public double GlideAimAltitudeM { get; set; } = 2000.0;
    /// <summary>Shortest time to go the terminal glide guidance uses (s).</summary>
    [JsonPropertyName("glideMinimumTimeToGoS")] public double GlideMinimumTimeToGoS { get; set; } = 6.0;
    /// <summary>Largest horizontal acceleration the terminal glide guidance asks for (m/s²).</summary>
    [JsonPropertyName("glideMaximumAccelerationMps2")] public double GlideMaximumAccelerationMps2 { get; set; } = 1.5;
    /// <summary>When true the glide's approach axis follows the bearing to the cradle down to the final alignment altitude.</summary>
    [JsonPropertyName("glideRadialApproach")] public bool GlideRadialApproach { get; set; } = true;
    /// <summary>
    /// Approach the cradle along the catch arms: the glide's approach axis is the arm axis
    /// (on the ship's side of the tower) instead of the bearing to the cradle, so the ship
    /// ignites on the arm line with its nose toward the tower and flips in the arms' plane,
    /// where its pins (the flip pitch axis) already face the rails. Flight 15 returned from
    /// the west along the east-west arms.
    /// </summary>
    [JsonPropertyName("glideApproachAlongArms")] public bool GlideApproachAlongArms { get; set; }
    /// <summary>Rate at which the approach axis may turn toward the bearing inside the axis minimum distance (deg/s).</summary>
    [JsonPropertyName("glideAxisTurnRateDegPerS")] public double GlideAxisTurnRateDegPerS { get; set; } = 2.0;
    /// <summary>Weight of arriving at rest in the terminal glide guidance: 0 = position only (zero-effort miss), 1 = position and rest.</summary>
    [JsonPropertyName("glideArrivalVelocityWeight")] public double GlideArrivalVelocityWeight { get; set; } = 0.0;
    /// <summary>Speed below which the physical glide flies the terminal attitude loop (m/s).</summary>
    [JsonPropertyName("glideTerminalAttitudeSpeedMps")] public double GlideTerminalAttitudeSpeedMps { get; set; } = 200.0;
    /// <summary>Terminal attitude loop natural frequencies (rad/s): heading (body X), roll (body Y), angle of attack (body Z).</summary>
    [JsonPropertyName("glideHeadingFrequencyRadPerS")] public double GlideHeadingFrequencyRadPerS { get; set; } = 0.15;
    [JsonPropertyName("glideRollFrequencyRadPerS")] public double GlideRollFrequencyRadPerS { get; set; } = 1.5;
    [JsonPropertyName("glideAngleFrequencyRadPerS")] public double GlideAngleFrequencyRadPerS { get; set; } = 1.0;
    /// <summary>Terminal attitude loop damping ratios: heading, roll, angle of attack.</summary>
    [JsonPropertyName("glideHeadingDampingRatio")] public double GlideHeadingDampingRatio { get; set; } = 1.0;
    [JsonPropertyName("glideRollDampingRatio")] public double GlideRollDampingRatio { get; set; } = 1.0;
    [JsonPropertyName("glideAngleDampingRatio")] public double GlideAngleDampingRatio { get; set; } = 0.9;
    /// <summary>Acceleration and rate limits of the terminal heading reference (deg/s², deg/s).</summary>
    [JsonPropertyName("glideHeadingAccelerationDegPerS2")] public double GlideHeadingAccelerationDegPerS2 { get; set; } = 0.5;
    [JsonPropertyName("glideHeadingRateLimitDegPerS")] public double GlideHeadingReferenceRateDegPerS { get; set; } = 4.0;
    /// <summary>
    /// Shaped roll reference of the terminal loop (0 = step): the belly takes over rolled by
    /// whatever bank the entry guidance flew, and a step to zero saturates the flaps. Inside the
    /// identified roll margin (about ±0.8 rad/s² at 12 km), as the angle uses about 30 % of its.
    /// </summary>
    [JsonPropertyName("glideRollAccelerationDegPerS2")] public double GlideRollAccelerationDegPerS2 { get; set; } = 12.0;
    [JsonPropertyName("glideRollRateLimitDegPerS")] public double GlideRollReferenceRateDegPerS { get; set; } = 15.0;
    /// <summary>
    /// Largest heading command of the terminal loop, as a fraction of the heading authority.
    /// Heading is the weakest axis (about ±0.04 rad/s² at 12 km): a heading demand at full
    /// authority drives the flaps to their stops and the roll and angle channels lose theirs.
    /// </summary>
    [JsonPropertyName("glideHeadingCommandLimit")] public double GlideHeadingCommandLimit { get; set; } = 0.5;
    /// <summary>Acceleration and rate limits of the terminal angle-of-attack reference (deg/s², deg/s).</summary>
    [JsonPropertyName("glideAngleAccelerationDegPerS2")] public double GlideAngleAccelerationDegPerS2 { get; set; } = 1.5;
    [JsonPropertyName("glideAngleRateDegPerS")] public double GlideAngleRateDegPerS { get; set; } = 3.0;
    /// <summary>Integral gain (1/s) and limit (deg) on the terminal angle-of-attack tracking error.</summary>
    [JsonPropertyName("glideAngleTrackingIntegralGainPerSecond")] public double GlideAngleTrackingIntegralGainPerSecond { get; set; } = 0.4;
    [JsonPropertyName("glideAngleTrackingIntegralLimitDegrees")] public double GlideAngleTrackingIntegralLimitDegrees { get; set; } = 6.0;
    /// <summary>Reference rate (deg/s) below which the tracking integral runs.</summary>
    [JsonPropertyName("glideAngleIntegralHoldRateDegPerS")] public double GlideAngleIntegralHoldRateDegPerS { get; set; } = 0.1;
    /// <summary>Weight of roll over the other axes in the terminal flap allocation (angular-acceleration space).</summary>
    [JsonPropertyName("glideAllocationRollPriority")] public double GlideAllocationRollPriority { get; set; } = 5.0;
    [JsonPropertyName("brakingDecelerationMps2")] public double BrakingDecelerationMps2 { get; set; }
    /// <summary>
    /// Side acceleration the braking can rely on when it times the descent to the lateral
    /// manoeuvre (m/s²). Zero leaves the descent on its own profile.
    /// </summary>
    [JsonPropertyName("lateralAuthorityMps2")] public double LateralAuthorityMps2 { get; set; }
    /// <summary>Factor on the bang-bang lateral time for the plant's lag and reversal.</summary>
    [JsonPropertyName("lateralTimeMargin")] public double LateralTimeMargin { get; set; } = 1.5;
    [JsonPropertyName("terminalProfileClearanceM")] public double TerminalProfileClearanceM { get; set; }
    [JsonPropertyName("terminalDecelerationMps2")] public double TerminalDecelerationMps2 { get; set; }
    /// <summary>Descent speed the profile reaches at pin contact (m/s).</summary>
    [JsonPropertyName("contactDescentSpeedMps")] public double ContactDescentSpeedMps { get; set; }
    /// <summary>Pin clearance the burn holds until the ship is centred over the cradle (m).</summary>
    [JsonPropertyName("alignmentHoldClearanceM")] public double AlignmentHoldClearanceM { get; set; }
    /// <summary>Horizontal miss below which the ship may descend past the hold clearance (m).</summary>
    [JsonPropertyName("alignedMissM")] public double AlignedMissM { get; set; }
    /// <summary>Rail slack (m) at which the ship counts as centred enough to descend onto the arms.</summary>
    [JsonPropertyName("railDescentSlackM")] public double RailDescentSlackM { get; set; } = 0.5;
    /// <summary>Gain from clearance error to descent speed while holding (1/s).</summary>
    [JsonPropertyName("holdClearanceGainPerSecond")] public double HoldClearanceGainPerSecond { get; set; }
    /// <summary>Tilt the flip may aim past vertical; the rotation carries on past its target (deg).</summary>
    [JsonPropertyName("flipMaximumTiltDegrees")] public double FlipMaximumTiltDegrees { get; set; }
    [JsonPropertyName("maximumTiltDegrees")] public double MaximumTiltDegrees { get; set; }
    /// <summary>
    /// Identified side-acceleration response per lit engine count (one, two, three), each
    /// <c>[K, T_z, T, ζ]</c> of <see cref="LateralPlantModel"/>: steps through the burn's own
    /// actuation path on the 215 t full-physics bench, fitted to <c>K(1 − T_z s)/(T²s² + 2ζTs + 1)</c>.
    /// </summary>
    [JsonPropertyName("lateralPlantByEngines")] public double[][] LateralPlantByEngines { get; set; } = [];
    /// <summary>
    /// Shortest horizon of the side-acceleration plan, per second of the plant's reversal time
    /// <c>T_z</c>: a plan shorter than a few reversal times drives the tilt against its own
    /// initial reversal and oscillates.
    /// </summary>
    [JsonPropertyName("lateralMinimumHorizonPerZeroTime")] public double LateralMinimumHorizonPerZeroTime { get; set; }

    public double LateralMinimumHorizonS(int litEngines) => LateralMinimumHorizonPerZeroTime * LateralPlant(litEngines).ZeroTimeS;
    /// <summary>
    /// Above the terminal gate, brake the closing speed toward the cradle with at least the
    /// constant deceleration that stops it there, <c>margin·v²/(2d)</c>, and damp the speed
    /// across the line at <see cref="LateralStoppingCrossGainPerSecond"/>. Unlike the plan,
    /// which trusts the identified side-channel gain, this demand grows whenever the ship falls
    /// behind it. Flight 15 brakes its flip throw this way, holding a 25–30° retrograde lean
    /// on three Raptors for about 4 s. Zero leaves the plan alone.
    /// </summary>
    [JsonPropertyName("lateralStoppingMargin")] public double LateralStoppingMargin { get; set; }
    /// <summary>Damping (1/s) of the side speed across the ship–cradle line under the stopping law.</summary>
    [JsonPropertyName("lateralStoppingCrossGainPerSecond")] public double LateralStoppingCrossGainPerSecond { get; set; } = 0.5;
    /// <summary>
    /// Shut the Raptors down one at a time (3→2→1), as every flown landing burn does, instead of
    /// letting the selection skip a step when the demand falls below two engines' floor.
    /// </summary>
    [JsonPropertyName("engineStepDownOneAtATime")] public bool EngineStepDownOneAtATime { get; set; }
    /// <summary>Weight of command changes against command size in the side-acceleration plan (s²).</summary>
    [JsonPropertyName("lateralPlanSmoothingS2")] public double LateralPlanSmoothingS2 { get; set; }
    /// <summary>
    /// Time constant (s) of the learned off-axis thrust trim: how fast the aim absorbs the
    /// measured sideways component of the engines' thrust (gimbal centring, engine offset).
    /// </summary>
    [JsonPropertyName("thrustTrimTimeConstantS")] public double ThrustTrimTimeConstantS { get; set; } = 1.0;
    /// <summary>
    /// Time constant (s) of the side-disturbance estimate the braking plan cancels. Zero folds
    /// unmodelled side force into the plant state instead.
    /// </summary>
    [JsonPropertyName("lateralDisturbanceTimeConstantS")] public double LateralDisturbanceTimeConstantS { get; set; }
    /// <summary>Wind-entry residual filter for actuators below the timed burn's
    /// nominal slew rate. Zero leaves the original observer unchanged.</summary>
    [JsonPropertyName("slowSlewDisturbanceTimeConstantS")] public double SlowSlewDisturbanceTimeConstantS { get; set; }

    /// <summary>Faster wind correction when slow slew advances the first engine cut.</summary>
    [JsonPropertyName("earlyStageDisturbanceTimeConstantS")] public double EarlyStageDisturbanceTimeConstantS { get; set; }

    internal double DisturbanceFilterS(bool wind, double slewDegPerS, double floorBlend)
    {
        if (!wind || SlowSlewDisturbanceTimeConstantS <= 0 || DriftGuidance?.TimedBurn is not { } timing
            || slewDegPerS >= timing.NominalSlewDegPerS) return LateralDisturbanceTimeConstantS;

        bool advanced = timing.TwoEngineTime(floorBlend, slewDegPerS)
            < timing.TwoEngineTime(floorBlend, timing.NominalSlewDegPerS);
        return advanced && EarlyStageDisturbanceTimeConstantS > 0
            ? EarlyStageDisturbanceTimeConstantS : SlowSlewDisturbanceTimeConstantS;
    }

    /// <summary>
    /// When set, the terminal glide closes its across-axis miss by the final alignment altitude,
    /// where the nose locks on the approach axis and the across authority ends.
    /// </summary>
    [JsonPropertyName("glideAcrossClosesAtFinalAlignment")] public bool GlideAcrossClosesAtFinalAlignment { get; set; }
    /// <summary>When set, the flaps move in symmetric pairs during the flip (pitch only, no roll differential).</summary>
    [JsonPropertyName("flipFlapsSymmetric")] public bool FlipFlapsSymmetric { get; set; }
    /// <summary>
    /// Gain of the horizontal aim component across the nose heading toward the cradle line
    /// during the flip, while the axis is tilted more than
    /// <see cref="FlipHeadingSteerMinimumTiltDegrees"/>. Zero leaves the flip aim alone.
    /// </summary>
    [JsonPropertyName("flipHeadingSteerGain")] public double FlipHeadingSteerGain { get; set; }
    /// <summary>When true the flip heading steer turns the nose onto the arm axis instead of the cradle point.</summary>
    [JsonPropertyName("flipHeadingSteerAlongArms")] public bool FlipHeadingSteerAlongArms { get; set; }
    [JsonPropertyName("flipHeadingSteerMinimumTiltDegrees")] public double FlipHeadingSteerMinimumTiltDegrees { get; set; } = 20.0;

    public LateralPlantModel LateralPlant(int litEngines)
    {
        var p = LateralPlantByEngines[System.Math.Clamp(litEngines, 1, LateralPlantByEngines.Length) - 1];
        return new LateralPlantModel(p[0], p[1], p[2], p[3]);
    }
    /// <summary>
    /// Share of the remaining engines' rated thrust that must still arrest the current descent
    /// within the remaining clearance before one more engine may shut down.
    /// </summary>
    [JsonPropertyName("arrestThrottleHeadroom")] public double ArrestThrottleHeadroom { get; set; }
    [JsonPropertyName("verticalDampingPerSecond")] public double VerticalDampingPerSecond { get; set; }
    [JsonPropertyName("proportionalAttitudeGain")] public double ProportionalAttitudeGain { get; set; }
    /// <summary>
    /// Gimbal range (deg) the burn's control was calibrated with: the attitude gains are
    /// rescaled from it to the engines' actual range (<see cref="AttitudeGuidance.GimbalGainScale"/>),
    /// and the engine-count authority margin, calibrated against the observed engine steps, is
    /// evaluated on it. Zero: the engines' own range, no rescaling.
    /// </summary>
    [JsonPropertyName("controlCalibrationGimbalRangeDeg")] public double ControlCalibrationGimbalRangeDeg { get; set; }
    [JsonPropertyName("attitudeDampingGain")] public double AttitudeDampingGain { get; set; }
    [JsonPropertyName("rollDampingGain")] public double RollDampingGain { get; set; }
    /// <summary>Roll command per radian of pin misalignment with the arms.</summary>
    [JsonPropertyName("rollAlignmentGain")] public double RollAlignmentGain { get; set; }
    /// <summary>Tilt from vertical above which the fittings are not rolled toward the arms (deg).</summary>
    /// <summary>
    /// Pin roll error (deg) above which the ship holds at the hold clearance instead of
    /// settling: the fittings must face the arms before they go between them. Zero disables.
    /// </summary>
    [JsonPropertyName("rollAlignedToleranceDegrees")] public double RollAlignedToleranceDegrees { get; set; }
    /// <summary>
    /// Roll damping during the flip. The forward flaps on the ogive excite the belly flop's
    /// roll/sideslip mode as the ship pitches up; left undamped it can spin the ship up to
    /// 1 rad/s and stall the flip. Zero leaves roll free.
    /// </summary>
    [JsonPropertyName("flipRollDampingGain")] public double FlipRollDampingGain { get; set; }
    /// <summary>Share of the attitude command the body flaps follow during the braking (1 = all of it).</summary>
    [JsonPropertyName("brakingFlapCommandScale")] public double BrakingFlapCommandScale { get; set; } = 1.0;
    [JsonPropertyName("rollAlignmentMaximumTiltDegrees")] public double RollAlignmentMaximumTiltDegrees { get; set; }
    /// <summary>Pin clearance below which the fittings are rolled toward the arms (m).</summary>
    [JsonPropertyName("rollAlignmentClearanceM")] public double RollAlignmentClearanceM { get; set; }
    /// <summary>Largest roll command the alignment may add.</summary>
    [JsonPropertyName("rollAlignmentCommandLimit")] public double RollAlignmentCommandLimit { get; set; }
    /// <summary>
    /// Fewest lit engines that may roll the ship onto the arms (0 = any). Three Raptors at 120°
    /// roll it by differential gimbal with no net side force; the two left after a shutdown sit
    /// on one side of the axis, so their roll couple carries a side force whose moment about the
    /// centre of mass (lever about 20 m, against 0.55 m for roll) swamps the pitch channel: a
    /// saturated roll command on two engines tilted the ship from 4° to 27° in 3 s.
    /// </summary>
    [JsonPropertyName("rollAlignmentMinimumEngines")] public int RollAlignmentMinimumEngines { get; set; }
    /// <summary>
    /// When true the third engine stays lit until the fittings face the arms (inside the roll
    /// tolerance), so the roll is made on three engines. Flight 15 kept three Raptors for
    /// about 10 s.
    /// </summary>
    [JsonPropertyName("threeEngineHoldUntilRollAligned")] public bool ThreeEngineHoldUntilRollAligned { get; set; }
    [JsonPropertyName("flipAttitudeDampingGain")] public double FlipAttitudeDampingGain { get; set; }
    /// <summary>Horizontal speed above which the second engine stays lit (m/s).</summary>
    /// <summary>
    /// Time-optimal flip: share of the measured attitude authority the rotation plans its
    /// deceleration on (zero: the plain pointing loop), its rate cap (deg/s) and its rate gain (1/s).
    /// </summary>
    [JsonPropertyName("flipPlannedAuthorityFraction")] public double FlipPlannedAuthorityFraction { get; set; }
    [JsonPropertyName("flipMaximumRateDegPerS")] public double FlipMaximumRateDegPerS { get; set; } = 30.0;
    [JsonPropertyName("flipRateGainPerSecond")] public double FlipRateGainPerSecond { get; set; } = 3.0;
    /// <summary>Time-optimal flip hand-over: axis within this angle of the braking aim (deg) and turning slower than this rate (deg/s).</summary>
    /// <summary>Tilt from the vertical (deg) below which the flip throttles up to the profile's vertical need. Zero: floor throughout.</summary>
    [JsonPropertyName("flipThrottleUpTiltDegrees")] public double FlipThrottleUpTiltDegrees { get; set; }
    /// <summary>Weight of roll in the burn's flap allocation (angular-acceleration space); zero keeps the torque solve.</summary>
    [JsonPropertyName("burnAllocationRollPriority")] public double BurnAllocationRollPriority { get; set; }
    /// <summary>When true the flip aims at the vertical, with no homing until the braking.</summary>
    [JsonPropertyName("flipAimsVertical")] public bool FlipAimsVertical { get; set; }
    /// <summary>When true the flip turns onto the retrograde air-relative direction (within the braking tilt limit).</summary>
    [JsonPropertyName("flipAimsRetrograde")] public bool FlipAimsRetrograde { get; set; }
    [JsonPropertyName("flipEndErrorDegrees")] public double FlipEndErrorDegrees { get; set; } = 6.0;
    [JsonPropertyName("flipEndRateDegPerS")] public double FlipEndRateDegPerS { get; set; } = 4.0;
    /// <summary>
    /// Largest angle (deg) between the braking thrust and the retrograde air-relative velocity
    /// while the airspeed exceeds <see cref="BrakingAngleOfAttackSpeedMps"/>. Zero: no limit.
    /// </summary>
    [JsonPropertyName("maximumBrakingAngleOfAttackDegrees")] public double MaximumBrakingAngleOfAttackDegrees { get; set; }
    [JsonPropertyName("brakingAngleOfAttackSpeedMps")] public double BrakingAngleOfAttackSpeedMps { get; set; } = 30.0;
    /// <summary>Horizontal speed (m/s) above which the burn keeps its third engine while descending. Zero: no hold.</summary>
    [JsonPropertyName("twoEngineMaximumLateralSpeedMps")] public double TwoEngineMaximumLateralSpeedMps { get; set; }
    /// <summary>
    /// Keep the third engine while the closing speed toward the cradle needs a side braking
    /// v²/2d above this fraction of what two Raptors can give (the vertical need times the tan
    /// of the braking tilt limit). Flight 15 went to two engines once the throw was nearly
    /// spent; two at their floor give about 5.8 m/s² of side acceleration, three about 8.5.
    /// Zero: no hold.
    /// </summary>
    [JsonPropertyName("twoEngineLateralStoppingFraction")] public double TwoEngineLateralStoppingFraction { get; set; }
    /// <summary>
    /// Braking side guidance as an approach-velocity schedule: velocity gain (1/s; zero keeps the
    /// planner), the share of the tilt-cone side acceleration the stopping curve plans on, the
    /// position gain of its linear zone (1/s) and its speed cap (m/s).
    /// </summary>
    [JsonPropertyName("lateralScheduleGainPerSecond")] public double LateralScheduleGainPerSecond { get; set; }
    [JsonPropertyName("lateralScheduleAuthorityFraction")] public double LateralScheduleAuthorityFraction { get; set; } = 0.5;
    [JsonPropertyName("lateralSchedulePositionGainPerSecond")] public double LateralSchedulePositionGainPerSecond { get; set; } = 0.3;
    [JsonPropertyName("lateralScheduleMaximumSpeedMps")] public double LateralScheduleMaximumSpeedMps { get; set; } = 60.0;
    /// <summary>
    /// Retrograde predictor-corrector braking: largest turn of the thrust off the reversed
    /// velocity (deg; zero keeps the planner), and the speed (m/s) and clearance (m) below which
    /// the terminal hold and settle take over.
    /// </summary>
    [JsonPropertyName("retrogradeSteeringMaximumDegrees")] public double RetrogradeSteeringMaximumDegrees { get; set; }
    [JsonPropertyName("retrogradeHandoverSpeedMps")] public double RetrogradeHandoverSpeedMps { get; set; } = 12.0;
    [JsonPropertyName("retrogradeHandoverClearanceM")] public double RetrogradeHandoverClearanceM { get; set; } = 40.0;
    /// <summary>When true the two-engine hold applies even where two engines at their floor out-thrust the weight (the ship hovers while it translates).</summary>
    [JsonPropertyName("twoEngineHoldAllowsHover")] public bool TwoEngineHoldAllowsHover { get; set; }
    /// <summary>Pin clearance (m) above which the burn keeps two engines while descending; zero: no limit.</summary>
    [JsonPropertyName("singleEngineMaximumClearanceM")] public double SingleEngineMaximumClearanceM { get; set; }
    /// <summary>Tilt cap (deg) on one engine; zero keeps the braking tilt limit.</summary>
    [JsonPropertyName("singleEngineMaximumTiltDegrees")] public double SingleEngineMaximumTiltDegrees { get; set; }
    [JsonPropertyName("singleEngineMaximumLateralSpeedMps")] public double SingleEngineMaximumLateralSpeedMps { get; set; }
    /// <summary>Horizontal miss above which the second engine stays lit (m).</summary>
    [JsonPropertyName("singleEngineMaximumMissM")] public double SingleEngineMaximumMissM { get; set; }
    [JsonPropertyName("throttleHeadroom")] public double ThrottleHeadroom { get; set; }
    [JsonPropertyName("controlAuthorityMargin")] public double ControlAuthorityMargin { get; set; }
    /// <summary>Pin clearance below which a ship still far from the tower abandons the catch (m).</summary>
    [JsonPropertyName("missedApproachClearanceM")] public double MissedApproachClearanceM { get; set; }
    /// <summary>Horizontal miss that counts as far from the tower for that decision (m).</summary>
    [JsonPropertyName("missedApproachRadiusM")] public double MissedApproachRadiusM { get; set; }
    [JsonPropertyName("maximumBurnSeconds")] public double MaximumBurnSeconds { get; set; }

    /// <summary>Descent speed (m/s, positive down) the profile asks for at a pin clearance.</summary>
    public double TargetDescentSpeedMps(double clearanceM)
    {
        double h = System.Math.Max(0.0, clearanceM);
        return System.Math.Sqrt(ContactDescentSpeedMps * ContactDescentSpeedMps
            + 2.0 * TerminalDecelerationMps2 * System.Math.Min(h, TerminalProfileClearanceM)
            + 2.0 * BrakingDecelerationMps2 * System.Math.Max(0.0, h - TerminalProfileClearanceM));
    }

    /// <summary>
    /// Descent speed for the current horizontal miss. The ship may not sink below an approach
    /// slope over the remaining miss while it is still translating toward the arms, and below
    /// the hold clearance it may only keep descending once centred: the near-hover on one
    /// engine seen just before the arms closed. Otherwise the profile applies.
    /// </summary>
    public double TargetDescentSpeedMps(double clearanceM, double horizontalMissM)
    {
        double profile = TargetDescentSpeedMps(clearanceM);
        double holdClearance = horizontalMissM > AlignedMissM ? AlignmentHoldClearanceM : 0.0;
        if (holdClearance <= 0.0) return profile;
        double hold = HoldClearanceGainPerSecond * (clearanceM - holdClearance);
        return System.Math.Min(profile, hold);
    }

    /// <summary>Deceleration (m/s², upward) the profile asks for at a clearance.</summary>
    public double TargetDecelerationMps2(double clearanceM) =>
        clearanceM > TerminalProfileClearanceM ? BrakingDecelerationMps2 : TerminalDecelerationMps2;

    /// <summary>
    /// The single burn must start once the descent, carried through the flip, meets the
    /// profile: igniting later leaves more speed than the braking segment can remove; igniting
    /// earlier spends propellant hovering. There is no second ignition to fall back on.
    /// </summary>
    public bool ShouldIgnite(double clearanceM, double descentSpeedMps) =>
        descentSpeedMps > 0.0
        && descentSpeedMps >= TargetDescentSpeedMps(clearanceM - descentSpeedMps * FlipLeadSeconds);

    /// <summary>
    /// How far short of the tower, along the approach, the burn should light. The flip throws
    /// the ship along its nose, which leads the belly-flop glide, and the braking that follows
    /// carries it further; igniting this far short brings it toward rest over the cradle.
    /// </summary>
    public double IgnitionLeadDistanceM(double glideTowardTowerMps) =>
        IgnitionLeadM + IgnitionLeadPerGlideSeconds
            * System.Math.Clamp(glideTowardTowerMps, 0.0, IgnitionLeadMaximumGlideMps);

    /// <summary>
    /// Pin clearance at which <see cref="ShouldIgnite"/> fires for a descent speed: the
    /// profile inverted for the speed, plus the drop during the flip lead.
    /// </summary>
    public double IgnitionClearanceM(double descentSpeedMps)
    {
        double v = System.Math.Max(0.0, descentSpeedMps);
        double c2 = ContactDescentSpeedMps * ContactDescentSpeedMps;
        double atTerminal = c2 + 2.0 * TerminalDecelerationMps2 * TerminalProfileClearanceM;
        double h = v * v <= atTerminal
            ? System.Math.Max(0.0, (v * v - c2) / (2.0 * TerminalDecelerationMps2))
            : TerminalProfileClearanceM + (v * v - atTerminal) / (2.0 * BrakingDecelerationMps2);
        return h + v * FlipLeadSeconds;
    }

    public bool ShouldIgniteForShip(Vessel ship, double clearanceM, double descentSpeedMps)
    {
        // A higher minimum acceleration removes more speed during the flip.
        // Start that burn lower while keeping the measured clearance unchanged.
        if (DriftGuidance?.TimedBurn is { } timing)
            clearanceM += timing.IgnitionSensitivityS2 * System.Math.Max(0,
                TowerCatchBurn.FlipFloorMps2(ship) - timing.IgnitionFloorMps2);
        return ShouldIgnite(clearanceM, descentSpeedMps);
    }

    public void Validate()
    {
        DriftGuidance?.Validate(this);
        TerminalSteering?.Validate(this);
        double[] positive = [TerminalGlideAltitudeM, GlideMaximumClosingSpeedMps,
            GlideVelocityGainPerSecond, GlideClosingGainPerSecond, GlidePlanningTurnRateRadPerS, GlideLiftAccelerationMps2, GlideFinalAlignmentSeconds, IgnitionLeadM, IgnitionLeadPerGlideSeconds,
            IgnitionLeadMaximumGlideMps, FlipLeadSeconds, BrakingDecelerationMps2, TerminalProfileClearanceM,
            TerminalDecelerationMps2, ContactDescentSpeedMps, AlignmentHoldClearanceM, AlignedMissM,
            HoldClearanceGainPerSecond, FlipMaximumTiltDegrees, MaximumTiltDegrees, ArrestThrottleHeadroom,
            VerticalDampingPerSecond, ProportionalAttitudeGain, AttitudeDampingGain, RollDampingGain, RollAlignmentGain, RollAlignmentMaximumTiltDegrees, RollAlignmentClearanceM, RollAlignmentCommandLimit,
            FlipAttitudeDampingGain, LateralMinimumHorizonPerZeroTime, LateralPlanSmoothingS2, SingleEngineMaximumLateralSpeedMps, SingleEngineMaximumMissM, ThrottleHeadroom, ControlAuthorityMargin, MissedApproachClearanceM, MissedApproachRadiusM, MaximumBurnSeconds];
        if (string.IsNullOrWhiteSpace(Id) || Status != "engineering-estimate"
            || string.IsNullOrWhiteSpace(Assumptions) || positive.Any(v => !double.IsFinite(v) || v <= 0.0)
            || BrakingFlapCommandScale < 0.0 || BrakingFlapCommandScale > 1.0 || !double.IsFinite(BrakingFlapCommandScale)
            || FlipRollDampingGain < 0.0 || !double.IsFinite(FlipRollDampingGain)
            || !double.IsFinite(HeldSteeringStartS) || HeldSteeringStartS < 0 || HeldSteeringStartS > IgnitionHoldSeconds
            || !double.IsFinite(HeldTiltTimingSPerDeg) || HeldTiltTimingSPerDeg < 0
            || !double.IsFinite(GimbalRollShare) || GimbalRollShare < 0 || GimbalRollShare > 1
            || !double.IsFinite(HeldMinimumAngleDeg) || HeldMinimumAngleDeg < 0 || HeldMinimumAngleDeg >= 180
            || !double.IsFinite(HeldTrimDeg) || HeldTrimDeg < 0 || HeldTrimDeg >= 90
            || !double.IsFinite(HeldTrimStartM) || !double.IsFinite(HeldTrimDepthM)
            || (HeldTrimDeg > 0 && (HeldTrimStartM <= HeldTrimDepthM || HeldTrimDepthM <= 0 || IgnitionHoldSeconds <= 0))
            || IgnitionHoldSeconds < 0.0 || !double.IsFinite(IgnitionHoldSeconds)
            || IgnitionHoldThrottle < 0.0 || IgnitionHoldThrottle > 1.0 || !double.IsFinite(IgnitionHoldThrottle)
            || !(FlipHeadingSteerGain >= 0.0) || !double.IsFinite(FlipHeadingSteerGain) || !(FlipHeadingSteerMinimumTiltDegrees >= 0.0)
            || !(ThrustTrimTimeConstantS > 0.0) || !double.IsFinite(ThrustTrimTimeConstantS)
            || !double.IsFinite(EarlyStageDisturbanceTimeConstantS) || EarlyStageDisturbanceTimeConstantS < 0
            || (EarlyStageDisturbanceTimeConstantS > 0 && SlowSlewDisturbanceTimeConstantS <= 0)
            || !double.IsFinite(SlowSlewDisturbanceTimeConstantS) || SlowSlewDisturbanceTimeConstantS < 0
            || (SlowSlewDisturbanceTimeConstantS > 0 && (DriftGuidance?.TimedBurn == null || DriftGuidance.WindEntry == null || LateralDisturbanceTimeConstantS <= 0))
            || !(LateralDisturbanceTimeConstantS >= 0.0) || !double.IsFinite(LateralDisturbanceTimeConstantS)
            || IgnitionHoldReleaseTiltDegrees < 0.0 || IgnitionHoldReleaseTiltDegrees >= 90.0 || !double.IsFinite(IgnitionHoldReleaseTiltDegrees)
            || RollAlignedToleranceDegrees < 0.0 || RollAlignedToleranceDegrees >= 90.0
            || GlideTerminalAngleOfAttackDegrees <= 0.0 || GlideTerminalAngleOfAttackDegrees > 90.0
            || GlideLiftPerDegreeMps2 <= 0.0 || GlideDriftPerDegreeMps <= 0.0
            || LateralAuthorityMps2 < 0.0 || LateralTimeMargin < 1.0
            || GlideMinimumAngleOfAttackDegrees >= GlideZeroDriftAngleDegrees || GlideMaximumAngleOfAttackDegrees <= GlideZeroDriftAngleDegrees
            || GlideArrivalVelocityWeight < 0.0 || GlideArrivalVelocityWeight > 1.0 || GlideAxisMinimumDistanceM < 0.0
            || GlideTerminalHeadingSpeedMps < 0.0 || !double.IsFinite(GlideTerminalHeadingSpeedMps)
            || GlideMaximumReferenceLeadDegrees < 0.0 || GlideHeadingRateDegPerS <= 0.0 || GlideFinalAlignmentAltitudeM < 0.0
            || new[] { GlideTerminalAttitudeSpeedMps, GlideHeadingFrequencyRadPerS, GlideRollFrequencyRadPerS,
                GlideAngleFrequencyRadPerS, GlideHeadingDampingRatio, GlideRollDampingRatio, GlideAngleDampingRatio,
                GlideHeadingAccelerationDegPerS2, GlideHeadingReferenceRateDegPerS, GlideAngleAccelerationDegPerS2, GlideMinimumTimeToGoS, GlideMaximumAccelerationMps2, GlideAngleRateDegPerS,
                GlideAngleIntegralHoldRateDegPerS, GlideAllocationRollPriority, GlideRollReferenceRateDegPerS, GlideHeadingCommandLimit }.Any(v => !double.IsFinite(v) || v <= 0.0)
            || !double.IsFinite(GlideRollAccelerationDegPerS2) || GlideRollAccelerationDegPerS2 < 0.0 || GlideHeadingCommandLimit > 1.0
            || GlideAngleTrackingIntegralGainPerSecond < 0.0 || GlideAngleTrackingIntegralLimitDegrees < 0.0
            || MaximumTiltDegrees >= 45.0 || ThrottleHeadroom > 1.0 || ArrestThrottleHeadroom > 1.0
            || ContactDescentSpeedMps > TowerCatchCutoff.MaxVerticalSpeedMps
            || AlignmentHoldClearanceM >= TerminalProfileClearanceM
            || LateralPlantByEngines.Length == 0 || LateralPlantByEngines.Any(p => p.Length != 4
                || !new LateralPlantModel(p[0], p[1], p[2], p[3]).IsValid))
            throw new InvalidDataException($"Invalid tower catch burn estimate '{Id}'.");
    }

    public static TowerCatchBurnDefinition LoadFromJson(string path)
    {
        var definition = JsonSerializer.Deserialize<TowerCatchBurnDefinition>(File.ReadAllText(path))
            ?? throw new InvalidDataException($"Empty tower catch burn estimate: {path}");
        definition.Validate();
        return definition;
    }
}
