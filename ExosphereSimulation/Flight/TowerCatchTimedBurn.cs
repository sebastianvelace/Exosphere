namespace Exosphere.Simulation.Flight;

using System.Text.Json.Serialization;
using Exosphere.Simulation.Math;

/// <summary>Flight 15 feedback and staging targets. The target time shapes
/// the descent. The pin pair and contact predictor authorize actual shutdown.</summary>
public sealed record TowerCatchTimedBurn(
    [property: JsonPropertyName("cutoffTargetS")] double CutoffTargetS,
    [property: JsonPropertyName("twoEngineTargetS")] double TwoEngineTargetS,
    [property: JsonPropertyName("twoEngineEarliestS")] double TwoEngineEarliestS,
    [property: JsonPropertyName("singleEngineTargetS")] double SingleEngineTargetS,
    [property: JsonPropertyName("minimumFlipAccelerationMps2")] double MinimumFlipAccelerationMps2,
    [property: JsonPropertyName("ignitionFloorMps2")] double IgnitionFloorMps2,
    [property: JsonPropertyName("ignitionSensitivityS2")] double IgnitionSensitivityS2,
    [property: JsonPropertyName("dampingFloorMps2")] double DampingFloorMps2,
    [property: JsonPropertyName("extraDampingPerMps2")] double ExtraDampingPerMps2,
    [property: JsonPropertyName("nominalSlewDegPerS")] double NominalSlewDegPerS,
    [property: JsonPropertyName("slowSlewDampingPerDegPerS")] double SlowSlewDampingPerDegPerS,
    [property: JsonPropertyName("dampingEndS")] double DampingEndS,
    [property: JsonPropertyName("dampingFadeS")] double DampingFadeS,
    [property: JsonPropertyName("tiltTrackingStartS")] double TiltTrackingStartS,
    [property: JsonPropertyName("tiltPreviewS")] double TiltPreviewS,
    [property: JsonPropertyName("uprightTargetS")] double UprightTargetS,
    [property: JsonPropertyName("uprightDelayS")] double UprightDelayS,
    [property: JsonPropertyName("uprightBlendMps2")] double UprightBlendMps2,
    [property: JsonPropertyName("tiltRateDegPerS")] double TiltRateDegPerS,
    [property: JsonPropertyName("tiltQuadraticDegPerS2")] double TiltQuadraticDegPerS2,
    [property: JsonPropertyName("tiltGain")] double TiltGain,
    [property: JsonPropertyName("correctionLimitRad")] double CorrectionLimitRad,
    [property: JsonPropertyName("trackingEndS")] double TrackingEndS,
    [property: JsonPropertyName("trackingFadeS")] double TrackingFadeS,
    [property: JsonPropertyName("stagingFloorMps2")] double StagingFloorMps2,
    [property: JsonPropertyName("stagingBlendMps2")] double StagingBlendMps2,
    [property: JsonPropertyName("alongLeadM")] double AlongLeadM,
    [property: JsonPropertyName("additionalLeadM")] double AdditionalLeadM,
    [property: JsonPropertyName("leadFadeEndS")] double LeadFadeEndS,
    [property: JsonPropertyName("leadFadeDurationS")] double LeadFadeDurationS,
    [property: JsonPropertyName("crossLeadM")] double CrossLeadM,
    [property: JsonPropertyName("reverseCrossLeadM")] double ReverseCrossLeadM,
    [property: JsonPropertyName("thrustLimitMps2")] double ThrustLimitMps2,
    [property: JsonPropertyName("stagingSlewDegPerS")] double StagingSlewDegPerS,
    [property: JsonPropertyName("stagingSlewBlendDegPerS")] double StagingSlewBlendDegPerS,
    [property: JsonPropertyName("slowSlewAdvanceS")] double SlowSlewAdvanceS,
    [property: JsonPropertyName("biasTimeConstantS")] double BiasTimeConstantS,
    [property: JsonPropertyName("minimumTimeToGoS")] double MinimumTimeToGoS,
    [property: JsonPropertyName("terminalTimeS")] double TerminalTimeS,
    [property: JsonPropertyName("terminalGainPerS")] double TerminalGainPerS,
    [property: JsonPropertyName("terminalMaxSinkMps")] double TerminalMaxSinkMps,
    [property: JsonPropertyName("terminalMinSinkMps")] double TerminalMinSinkMps,
    [property: JsonPropertyName("terminalSinkGainPerS")] double TerminalSinkGainPerS,
    [property: JsonPropertyName("minAccelerationMps2")] double MinAccelerationMps2,
    [property: JsonPropertyName("maxAccelerationMps2")] double MaxAccelerationMps2,
    [property: JsonPropertyName("brakeRampS")] double BrakeRampS,
    [property: JsonPropertyName("brakeRampMps2")] double BrakeRampMps2,
    [property: JsonPropertyName("brakeRampEndS")] double BrakeRampEndS,
    [property: JsonPropertyName("uprightTiltDeg")] double UprightTiltDeg)
{
    /// <summary>Flip thrust matched to the distance left to the cradle. Null keeps one thrust.</summary>
    [JsonPropertyName("flipThrow")] public TowerCatchFlipThrow? FlipThrow { get; init; }

    internal void Validate(TowerCatchBurnDefinition d)
    {
        double[] positive = [
            CutoffTargetS, TwoEngineTargetS, TwoEngineEarliestS, SingleEngineTargetS,
            MinimumFlipAccelerationMps2, IgnitionFloorMps2, IgnitionSensitivityS2, DampingFloorMps2,
            ExtraDampingPerMps2, NominalSlewDegPerS, SlowSlewDampingPerDegPerS, DampingEndS, DampingFadeS,
            TiltTrackingStartS, TiltPreviewS, UprightTargetS, UprightDelayS, UprightBlendMps2, TiltRateDegPerS,
            TiltQuadraticDegPerS2, TiltGain, CorrectionLimitRad, TrackingEndS, TrackingFadeS, StagingFloorMps2,
            StagingBlendMps2, AlongLeadM, AdditionalLeadM, LeadFadeEndS, LeadFadeDurationS, CrossLeadM,
            ReverseCrossLeadM, ThrustLimitMps2, StagingSlewDegPerS, StagingSlewBlendDegPerS, SlowSlewAdvanceS,
            BiasTimeConstantS, MinimumTimeToGoS, TerminalTimeS, TerminalGainPerS, TerminalMaxSinkMps,
            TerminalMinSinkMps, TerminalSinkGainPerS, MaxAccelerationMps2, BrakeRampS, BrakeRampMps2,
            BrakeRampEndS, UprightTiltDeg];
        if (positive.Any(v => !double.IsFinite(v) || v <= 0)
            || !double.IsFinite(MinAccelerationMps2) || MinAccelerationMps2 >= 0
            || TwoEngineEarliestS - SlowSlewAdvanceS <= UprightTargetS + UprightDelayS
            || ThrustLimitMps2 < MinimumFlipAccelerationMps2
            || TwoEngineEarliestS > TwoEngineTargetS || TwoEngineTargetS >= SingleEngineTargetS
            || SingleEngineTargetS >= CutoffTargetS || TiltTrackingStartS >= TrackingEndS
            || TrackingEndS >= UprightTargetS || TerminalMinSinkMps >= TerminalMaxSinkMps
            || MinimumTimeToGoS >= TerminalTimeS || BrakeRampS > BrakeRampEndS)
            throw new InvalidDataException($"Invalid timedBurn calibration for {d.Id}.");
        FlipThrow?.Validate(d);
    }

    internal double Blend(double floor) => System.Math.Clamp((floor - StagingFloorMps2) / StagingBlendMps2, 0, 1);

    internal double TwoEngineTime(double blend, double slew)
    {
        double slow = System.Math.Clamp((StagingSlewDegPerS - slew) / StagingSlewBlendDegPerS, 0, 1);
        return TwoEngineTargetS - (TwoEngineTargetS - TwoEngineEarliestS + SlowSlewAdvanceS * slow) * blend;
    }

    internal double Damping(double time, double floor, double slew) =>
        (ExtraDampingPerMps2 * System.Math.Max(0, floor - DampingFloorMps2)
            + System.Math.Max(0, NominalSlewDegPerS - slew) * SlowSlewDampingPerDegPerS)
        * System.Math.Clamp((DampingEndS - time) / DampingFadeS, 0, 1);

    // The angular velocity already in the body carries the flip forward during
    // the actuator lag. Correct only the projected error, then fade to homing.
    internal Vector3d PitchAim(Vessel ship, Vector3d up, Vector3d aim, double time, double floor)
    {
        if (time <= TiltTrackingStartS || time >= TrackingEndS) return aim;
        var nose = ship.Orientation.Rotate(Vector3d.Up);
        var side = nose.Cross(up).Normalized;
        double tilt = System.Math.Acos(System.Math.Clamp(nose.Dot(up), -1, 1));
        double rate = ship.AngularVelocity.Dot(side);
        double delay = UprightDelayS * System.Math.Clamp((floor - IgnitionFloorMps2) / UprightBlendMps2, 0, 1);
        double left = UprightTargetS + delay - time - TiltPreviewS;
        double desired = (UprightTiltDeg + TiltRateDegPerS * left + TiltQuadraticDegPerS2 * left * left) * MathUtils.DEG_TO_RAD;
        double correction = System.Math.Clamp((tilt - TiltPreviewS * rate - desired) * TiltGain,
            -CorrectionLimitRad, CorrectionLimitRad);
        correction *= System.Math.Clamp((TrackingEndS - time) / TrackingFadeS, 0, 1);
        return Quaterniond.FromAxisAngle(side, correction).Rotate(aim);
    }

    internal Vector3d Lead(Vector3d axis, Vector3d up, Vector3d arms, double blend, double time)
    {
        double along = AlongLeadM + AdditionalLeadM * blend * System.Math.Clamp((LeadFadeEndS - time) / LeadFadeDurationS, 0, 1);
        return axis * along - up.Cross(axis) * (axis.Dot(arms) < 0 ? -ReverseCrossLeadM : CrossLeadM);
    }

    /// <summary>Time until the last engine flies alone: not before its target, nor above its highest clearance (0: any).</summary>
    internal double TimeToSingleEngineS(double time, double clearance, double down, double maximumClearance)
    {
        double scheduled = System.Math.Max(0.0, SingleEngineTargetS - time);
        double remaining = CutoffTargetS - time;
        if (maximumClearance <= 0.0 || clearance <= maximumClearance) return scheduled;
        if (remaining <= TerminalTimeS) return System.Math.Max(scheduled, (clearance - maximumClearance) / System.Math.Max(0.5, down));
        // Height over the cubic of Braking, r seconds before the cutoff: a r² + b r³.
        double a = (3.0 * clearance - down * remaining) / (remaining * remaining);
        double b = (down * remaining - 2.0 * clearance) / (remaining * remaining * remaining);
        double low = 0.0, high = remaining;
        for (int i = 0; i < 30; i++)
        {
            double r = 0.5 * (low + high);
            if (a * r * r + b * r * r * r < maximumClearance) low = r; else high = r;
        }
        return System.Math.Max(scheduled, remaining - low);
    }

    // Cubic clearance trajectory to zero height and velocity. A bounded sink
    // controller takes over before the time-to-go denominator becomes singular.
    internal double Braking(double time, double down, double clearance, double bias)
    {
        double remaining = System.Math.Max(MinimumTimeToGoS, CutoffTargetS - time);
        double planned;
        if (remaining < TerminalTimeS)
        {
            // Where the sink follows the height it slows at gain × speed. Without that
            // deceleration the ship trails the schedule and reaches the pins too fast to release.
            double sink = TerminalSinkGainPerS * clearance;
            double slowing = sink > TerminalMinSinkMps && sink < TerminalMaxSinkMps ? TerminalSinkGainPerS * down : 0.0;
            planned = TerminalGainPerS * (down - System.Math.Clamp(sink, TerminalMinSinkMps, TerminalMaxSinkMps)) + slowing;
        }
        else planned = 4 * down / remaining - 6 * clearance / (remaining * remaining);
        return System.Math.Clamp(planned - bias, MinAccelerationMps2, MaxAccelerationMps2);
    }
}

/// <summary>
/// The flip throws the ship at the tower: the thrust of the pitch-over sets the speed it brakes
/// from. When the start hold ends, the distance left and the speed already gained tell how far short
/// or long a fixed thrust would leave it; the flip thrust takes up the difference. The engines cannot
/// go below their floor, so a ship that arrives close keeps the floor.
/// </summary>
public sealed record TowerCatchFlipThrow(
    [property: JsonPropertyName("referenceM")] double ReferenceM,
    [property: JsonPropertyName("closingS")] double ClosingS,
    [property: JsonPropertyName("gainPerS2")] double GainPerS2,
    [property: JsonPropertyName("limitMps2")] double LimitMps2)
{
    internal void Validate(TowerCatchBurnDefinition d)
    {
        double[] positive = [ReferenceM, ClosingS, GainPerS2, LimitMps2];
        if (positive.Any(v => !double.IsFinite(v) || v <= 0))
            throw new InvalidDataException($"Invalid flipThrow calibration for {d.Id}.");
    }

    /// <summary>
    /// Change of the flip thrust (m/s²) for a centre of mass <paramref name="distance"/> metres short
    /// of the cradle along the arms and closing at <paramref name="speed"/>.
    /// </summary>
    public double AccelerationMps2(double distance, double speed) =>
        System.Math.Clamp((distance - ClosingS * speed - ReferenceM) * GainPerS2, -LimitMps2, LimitMps2);
}
