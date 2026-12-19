namespace Exosphere.Simulation.Flight;

using System.Text.Json.Serialization;
using Exosphere.Simulation.Math;

/// <summary>Fixed-arm guidance for the Flight 15 entry corridor. The atmosphere supplies
/// the forces. Only the belly-first attitude reference is commanded.</summary>
public sealed class TowerCatchDriftGuidance
{
    [JsonPropertyName("acquisitionHeadingDeg")] public double AcquisitionHeadingDeg { get; init; }
    [JsonPropertyName("trackingAltitudeM")] public double TrackingAltitudeM { get; init; }
    [JsonPropertyName("turnBlendM")] public double TurnBlendM { get; init; }
    [JsonPropertyName("crossLeadM")] public double CrossLeadM { get; init; }
    [JsonPropertyName("extraLeadM")] public double ExtraLeadM { get; init; }
    [JsonPropertyName("closingGainPerS")] public double ClosingGainPerS { get; init; }
    [JsonPropertyName("crossGainPerS")] public double CrossGainPerS { get; init; }
    [JsonPropertyName("minimumProjection")] public double MinimumProjection { get; init; }
    [JsonPropertyName("maxTailSpeedMps")] public double MaxTailSpeedMps { get; init; }
    [JsonPropertyName("maxNoseSpeedMps")] public double MaxNoseSpeedMps { get; init; }
    [JsonPropertyName("fineHeadingAltitudeM")] public double FineHeadingAltitudeM { get; init; }
    [JsonPropertyName("fineHeadingFrequencyRadPerS")] public double FineHeadingFrequencyRadPerS { get; init; }

    /// <summary>
    /// Experimental. Ground drift along the approach axis wanted at ignition (m/s, negative =
    /// away from the cradle). Zero keeps the position-only target.
    /// </summary>
    [JsonPropertyName("ignitionDriftMps")] public double IgnitionDriftMps { get; init; }

    [JsonPropertyName("windEntry")] public TowerCatchWindEntry? WindEntry { get; init; }
    [JsonPropertyName("timedBurn")] public TowerCatchTimedBurn? TimedBurn { get; init; }

    internal void Validate(TowerCatchBurnDefinition d)
    {
        WindEntry?.Validate(d);
        TimedBurn?.Validate(d);
        double[] positive = [AcquisitionHeadingDeg, TrackingAltitudeM, TurnBlendM, CrossLeadM,
            ExtraLeadM, ClosingGainPerS, CrossGainPerS, MinimumProjection, MaxTailSpeedMps,
            MaxNoseSpeedMps, FineHeadingAltitudeM, FineHeadingFrequencyRadPerS];
        if (positive.Any(v => !double.IsFinite(v) || v <= 0) || MinimumProjection >= 1
            || AcquisitionHeadingDeg > d.GlideNoseConeDegrees || d.GlideNoseConeDegrees > 180
            || !d.GlideApproachAlongArms || FineHeadingAltitudeM >= d.GlideFinalAlignmentAltitudeM
            || d.GlideFinalAlignmentAltitudeM >= TrackingAltitudeM)
            throw new InvalidDataException($"Invalid fixed-arm drift guidance for {d.Id}.");
    }

    internal (Vector3d Heading, double AngleOffset, Vector3d Acceleration) Steer(
        TowerCatchBurnDefinition d, Vector3d offset, Vector3d velocity, Vector3d axis,
        Vector3d across, Vector3d up, Vector3d nose, double altitude, double tau, double ignitionTimeS = 0.0)
    {
        // Integrating dv/dt = -v/tau gives v*tau remaining displacement. Keep the
        // extra flip throw separate from the long-range entry footprint target.
        // With an ignition drift, the velocity relaxes toward it and the ship then
        // moves at that drift until ignition.
        var reference = axis * IgnitionDriftMps;
        double settle = ignitionTimeS > 0.0 ? tau * (1.0 - System.Math.Exp(-ignitionTimeS / tau)) : tau;
        var residual = IgnitionDriftMps == 0.0
            ? offset + axis * ExtraLeadM + velocity * tau
            : offset + axis * ExtraLeadM + reference * ignitionTimeS + (velocity - reference) * settle;
        double cross = residual.Dot(across) + CrossLeadM;
        double heading = -AcquisitionHeadingDeg * MathUtils.DEG_TO_RAD;
        if (altitude < d.GlideFinalAlignmentAltitudeM) heading = 0.0;
        else if (altitude < TrackingAltitudeM)
        {
            // Unwind toward the rails as crossrange closes. The attitude loop
            // already bounds heading rate and acceleration.
            double bearing = System.Math.Atan2(-System.Math.Max(cross, 0), -residual.Dot(axis));
            heading = System.Math.Max(-d.GlideNoseConeDegrees * MathUtils.DEG_TO_RAD, bearing)
                * System.Math.Clamp(cross / TurnBlendM, 0, 1);
        }
        var headingReference = Quaterniond.FromAxisAngle(up, heading).Rotate(axis);
        var actual = (nose - up * nose.Dot(up)).Normalized;
        double projection = actual.Dot(across);
        double drift = System.Math.Clamp(-residual.Dot(actual) * ClosingGainPerS + reference.Dot(actual),
            -MaxTailSpeedMps, MaxNoseSpeedMps);
        // Prioritize the direction that will lose authority when the nose aligns.
        if (altitude < TrackingAltitudeM && cross > 0 && projection < -MinimumProjection)
            drift = System.Math.Clamp(-cross * CrossGainPerS / projection, 0, MaxNoseSpeedMps);
        double angle = altitude > TrackingAltitudeM ? d.GlideTerminalAngleOfAttackDegrees
            : d.GlideZeroDriftAngleDegrees - drift / (tau * d.GlideLiftPerDegreeMps2);
        angle = System.Math.Clamp(angle, d.GlideMinimumAngleOfAttackDegrees, d.GlideMaximumAngleOfAttackDegrees);
        var lift = actual * ((d.GlideZeroDriftAngleDegrees - angle) * d.GlideLiftPerDegreeMps2);
        return (headingReference, angle - d.GlideTerminalAngleOfAttackDegrees, lift - velocity / tau);
    }
}
