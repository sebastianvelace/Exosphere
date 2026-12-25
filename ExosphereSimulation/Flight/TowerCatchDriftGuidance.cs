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
        Vector3d across, Vector3d up, Vector3d nose, double altitude, double tau, Vector3d plannedDrift = default)
    {
        // Integrating dv/dt = -v/tau gives v*tau remaining displacement. Keep the
        // extra flip throw separate from the long-range entry footprint target.
        var residual = offset + axis * ExtraLeadM + velocity * tau;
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
        var reference = Quaterniond.FromAxisAngle(up, heading).Rotate(axis);
        var actual = (nose - up * nose.Dot(up)).Normalized;
        double projection = actual.Dot(across);
        double drift = System.Math.Clamp(-residual.Dot(actual) * ClosingGainPerS, -MaxTailSpeedMps, MaxNoseSpeedMps);
        // Prioritize the direction that will lose authority when the nose aligns.
        // With an entry prediction the cross drift is also stopped tail first: the nose needs some
        // 20 s to come back to the arms, and what it carries across meanwhile cannot be undone later.
        bool brakes = WindEntry?.Prediction != null;
        if (altitude < TrackingAltitudeM && (cross > 0 || brakes) && projection < -MinimumProjection)
            drift = System.Math.Clamp(-cross * CrossGainPerS / projection, brakes ? -MaxTailSpeedMps : 0, MaxNoseSpeedMps);
        // The part of the drift the coast prediction already counts on.
        drift += plannedDrift.Dot(actual);
        double angle = altitude > TrackingAltitudeM ? d.GlideTerminalAngleOfAttackDegrees
            : d.GlideZeroDriftAngleDegrees - drift / (tau * d.GlideLiftPerDegreeMps2);
        angle = System.Math.Clamp(angle, d.GlideMinimumAngleOfAttackDegrees, d.GlideMaximumAngleOfAttackDegrees);
        var lift = actual * ((d.GlideZeroDriftAngleDegrees - angle) * d.GlideLiftPerDegreeMps2);
        return (reference, angle - d.GlideTerminalAngleOfAttackDegrees, lift - velocity / tau);
    }
}
