namespace Exosphere.Simulation.Flight;

using System.Text.Json.Serialization;
using Exosphere.Simulation.Math;

/// <summary>Fixed-arm entry footprint and drift model calibrated for the
/// Flight 15 approach with the Brownsville sounding.</summary>
public sealed record TowerCatchWindEntry(
    [property: JsonPropertyName("referenceAlongM")] double ReferenceAlongM,
    [property: JsonPropertyName("referenceAcrossM")] double ReferenceAcrossM,
    [property: JsonPropertyName("referenceMassKg")] double ReferenceMassKg,
    [property: JsonPropertyName("bankSlopeMPerDeg")] double BankSlopeMPerDeg,
    [property: JsonPropertyName("bankLimitDeg")] double BankLimitDeg,
    [property: JsonPropertyName("rangeMassSlopeMPerKg")] double RangeMassSlopeMPerKg,
    [property: JsonPropertyName("rangeBankSlopeMPerDeg")] double RangeBankSlopeMPerDeg,
    [property: JsonPropertyName("rangeBankQuadraticMPerDeg2")] double RangeBankQuadraticMPerDeg2,
    [property: JsonPropertyName("referenceBankDeg")] double ReferenceBankDeg,
    [property: JsonPropertyName("longRangeStartM")] double LongRangeStartM,
    [property: JsonPropertyName("longRangeSlopeMPerDeg")] double LongRangeSlopeMPerDeg,
    [property: JsonPropertyName("longRangeBankLimitDeg")] double LongRangeBankLimitDeg,
    [property: JsonPropertyName("referenceAngleOffsetDeg")] double ReferenceAngleOffsetDeg,
    [property: JsonPropertyName("rangeAngleSlopeMPerDeg")] double RangeAngleSlopeMPerDeg,
    [property: JsonPropertyName("minimumAngleOffsetDeg")] double MinimumAngleOffsetDeg,
    [property: JsonPropertyName("controlAltitudeM")] double ControlAltitudeM,
    [property: JsonPropertyName("releaseSpeedMps")] double ReleaseSpeedMps,
    [property: JsonPropertyName("transitionDepthM")] double TransitionDepthM,
    [property: JsonPropertyName("initialAngleDeg")] double InitialAngleDeg,
    [property: JsonPropertyName("slewRateRadPerS")] double SlewRateRadPerS,
    [property: JsonPropertyName("headingFrequencyRadPerS")] double HeadingFrequencyRadPerS,
    [property: JsonPropertyName("rollFrequencyRadPerS")] double RollFrequencyRadPerS,
    [property: JsonPropertyName("pitchFrequencyRadPerS")] double PitchFrequencyRadPerS,
    [property: JsonPropertyName("ignitionAltitudeM")] double IgnitionAltitudeM,
    [property: JsonPropertyName("nominalSinkMps")] double NominalSinkMps,
    [property: JsonPropertyName("sinkGradientPerS")] double SinkGradientPerS,
    [property: JsonPropertyName("throwBlendAltitudeM")] double ThrowBlendAltitudeM,
    [property: JsonPropertyName("throwBlendDepthM")] double ThrowBlendDepthM,
    [property: JsonPropertyName("throwFloorMps2")] double ThrowFloorMps2,
    [property: JsonPropertyName("throwSensitivityS2")] double ThrowSensitivityS2,
    [property: JsonPropertyName("bankTaperDeg")] double BankTaperDeg,
    [property: JsonPropertyName("minimumBankFraction")] double MinimumBankFraction,
    [property: JsonPropertyName("extendedRangeM")] double ExtendedRangeM,
    [property: JsonPropertyName("extendedSlopeMPerDeg")] double ExtendedSlopeMPerDeg,
    [property: JsonPropertyName("extendedBankDeg")] double ExtendedBankDeg,
    [property: JsonPropertyName("extendedTaperDeg")] double ExtendedTaperDeg,
    [property: JsonPropertyName("armBiasM")] double ArmBiasM,
    [property: JsonPropertyName("taperStartM")] double TaperStartM,
    [property: JsonPropertyName("taperSpanM")] double TaperSpanM,
    [property: JsonPropertyName("reverseAcrossM")] double ReverseAcrossM,
    [property: JsonPropertyName("reverseLeadM")] double ReverseLeadM,
    [property: JsonPropertyName("reverseBlendAltitudeM")] double ReverseBlendAltitudeM,
    [property: JsonPropertyName("reverseBlendDepthM")] double ReverseBlendDepthM)
{
    [JsonPropertyName("windStart")] public TowerCatchWindStart? WindStart { get; init; }
    /// <summary>Closed-loop entry guidance; absent, the entry flies the trim computed once at the interface.</summary>
    [JsonPropertyName("prediction")] public TowerCatchEntryPrediction? Prediction { get; init; }
    /// <summary>Extra ignition distance on the near side of the arms (m, negative is closer), blended as <c>reverseLeadM</c>.</summary>
    [JsonPropertyName("forwardLeadM")] public double ForwardLeadM { get; init; }

    /// <summary>
    /// The entry guidance that flies in this atmosphere. One with a prediction also flies in still
    /// air, as a wind of zero; the fitted one without it only holds in the winds it was fitted to.
    /// </summary>
    internal static TowerCatchWindEntry? For(TowerCatchBurnDefinition definition, CelestialBody body) =>
        definition.DriftGuidance?.WindEntry is { } entry && (body.Wind != null || entry.Prediction != null) ? entry : null;

    internal static Vector3d WindAt(CelestialBody body, Vector3d position) =>
        body.Wind?.WindAt(body, position) ?? Vector3d.Zero;

    internal void Validate(TowerCatchBurnDefinition d)
    {
        WindStart?.Validate(d);
        Prediction?.Validate(d);
        double[] positive = [
            ReferenceAcrossM, ReferenceMassKg, BankSlopeMPerDeg, BankLimitDeg, RangeMassSlopeMPerKg,
            RangeBankQuadraticMPerDeg2, ReferenceBankDeg, LongRangeStartM, LongRangeSlopeMPerDeg,
            LongRangeBankLimitDeg, RangeAngleSlopeMPerDeg, ControlAltitudeM, ReleaseSpeedMps, TransitionDepthM,
            InitialAngleDeg, SlewRateRadPerS, HeadingFrequencyRadPerS, RollFrequencyRadPerS,
            PitchFrequencyRadPerS, IgnitionAltitudeM, NominalSinkMps, SinkGradientPerS, ThrowBlendAltitudeM,
            ThrowBlendDepthM, ThrowFloorMps2, ThrowSensitivityS2, BankTaperDeg, MinimumBankFraction,
            ExtendedRangeM, ExtendedSlopeMPerDeg, ExtendedBankDeg, ExtendedTaperDeg, ArmBiasM, TaperStartM,
            TaperSpanM, ReverseAcrossM, ReverseLeadM, ReverseBlendAltitudeM, ReverseBlendDepthM];
        double[] negative = [ReferenceAlongM, RangeBankSlopeMPerDeg, ReferenceAngleOffsetDeg, MinimumAngleOffsetDeg];
        if (positive.Any(v => !double.IsFinite(v) || v <= 0)
            || negative.Any(v => !double.IsFinite(v) || v >= 0)
            || MinimumBankFraction > 1 || MinimumAngleOffsetDeg > ReferenceAngleOffsetDeg
            || ReleaseSpeedMps <= d.GlideTerminalAttitudeSpeedMps || ControlAltitudeM <= TransitionDepthM
            || ExtendedRangeM <= LongRangeStartM)
            throw new InvalidDataException($"Invalid windEntry calibration for {d.Id}.");
    }

    // Local linearization of the entry footprint about the chapter seed. Bank changes
    // crossrange and, through the down component of lift, the remaining range as well.
    internal (double BankDeg, double AngleOffsetDeg) EntryTrim(Vessel ship, Vector3d up, Vector3d cradle)
    {
        var arms = ship.CatchTargetRails.ArmAxisWorld.Normalized;
        var r = ship.Position - cradle;
        double along = r.Dot(arms) - ReferenceAlongM;
        double across = r.Dot(up.Cross(arms).Normalized) - ReferenceAcrossM;
        double bank = System.Math.Clamp(-across / BankSlopeMPerDeg, -BankLimitDeg, BankLimitDeg);
        double range = along + (ship.TotalMass - ReferenceMassKg) * RangeMassSlopeMPerKg
            + RangeBankSlopeMPerDeg * bank + RangeBankQuadraticMPerDeg2 * bank * bank;
        double taper = System.Math.Clamp((range - TaperStartM) / TaperSpanM, 0, 1);
        double turn = System.Math.Clamp((range - LongRangeStartM) / LongRangeSlopeMPerDeg, 0, LongRangeBankLimitDeg)
            * System.Math.Clamp(1 - bank / BankTaperDeg * taper, MinimumBankFraction, 1);
        turn += System.Math.Clamp((range - ExtendedRangeM) / ExtendedSlopeMPerDeg, 0, ExtendedBankDeg)
            * System.Math.Clamp(-bank / ExtendedTaperDeg, 0, 1);
        return (ReferenceBankDeg + bank + turn, System.Math.Clamp(
            ReferenceAngleOffsetDeg - range / RangeAngleSlopeMPerDeg, MinimumAngleOffsetDeg, 0));
    }

    // Midpoint quadrature of signed wind transport to the reference altitude, dt = dh / estimated sink.
    internal Vector3d Drift(Vessel ship, CelestialBody body, Vector3d up, double altitude)
    {
        const int slices = 20;
        var drift = Vector3d.Zero;
        double depth = altitude - IgnitionAltitudeM;
        for (int i = 0; i < slices; i++)
        {
            double h = depth * (i + 0.5) / slices;
            var wind = WindAt(body, ship.Position - up * h);
            drift += wind * (depth / slices / (NominalSinkMps + SinkGradientPerS * (altitude - h)));
        }
        return drift;
    }

    /// <summary>
    /// Horizontal displacement (m) and final velocity (m/s) of a hull that coasts from <paramref name="altitude"/> to the
    /// ignition altitude without lift: its drag relaxes the ground velocity toward the wind with
    /// the time constant V/g, dv/dt = (w − v) g/V. A steady lift held below
    /// <paramref name="liftBelowM"/> acts as the extra wind <paramref name="liftDrift"/>.
    /// </summary>
    public (Vector3d Moved, Vector3d Velocity) Coast(System.Func<double, Vector3d> wind, double altitude, Vector3d velocity, double gravity,
        Vector3d liftDrift = default, double liftBelowM = 0.0)
    {
        const int slices = 40;
        var moved = Vector3d.Zero;
        double depth = altitude - IgnitionAltitudeM;
        if (depth <= 0.0) return (moved, velocity);
        for (int i = 0; i < slices; i++)
        {
            double at = altitude - depth * (i + 0.5) / slices;
            double sink = NominalSinkMps + SinkGradientPerS * (at - IgnitionAltitudeM);
            double time = depth / slices / sink, lag = sink / gravity;
            double kept = System.Math.Exp(-time / lag);
            var air = at < liftBelowM ? wind(at) + liftDrift : wind(at);
            // Exact over a slice of constant wind.
            moved += air * time + (velocity - air) * (lag * (1.0 - kept));
            velocity = air + (velocity - air) * kept;
        }
        return (moved, velocity);
    }

    /// <summary>
    /// Displacement (m, world) from here to the ignition altitude, corrected for what the ship's drift
    /// there does to the burn, and the outward lift drift (m/s) flown below
    /// <see cref="TowerCatchEntryPrediction.OutwardLiftAltitudeM"/> to get it. The entry and the glide
    /// steer on the same plan. <paramref name="layer"/> is the mean wind below the ignition altitude.
    /// </summary>
    internal (Vector3d Offset, Vector3d LiftDrift) PlanCoast(System.Func<double, Vector3d> wind, double altitude, Vector3d velocity,
        double gravity, Vector3d axis, Vector3d across, Vector3d layer)
    {
        var plan = Prediction!;
        var (moved, drifting) = Coast(wind, altitude, velocity, gravity);
        // The held start and the flip throw the ship at the tower before the engines carry its
        // weight, so it gains speed unless it lights drifting away from the tower or into a
        // headwind. Plan the lift that gives it the missing drift.
        var away = -axis;
        var liftDrift = Vector3d.Zero;
        double missing = plan.OutwardDriftMps - plan.OutwardDriftPerHeadwind * layer.Dot(away) - drifting.Dot(away);
        if (missing > 0.0)
        {
            var unit = Coast(wind, altitude, velocity, gravity, away, plan.OutwardLiftAltitudeM);
            double gained = (unit.Velocity - drifting).Dot(away);
            double lift = gained > 0.0 ? System.Math.Min(missing / gained, plan.MaximumLiftDriftMps) : 0.0;
            moved += (unit.Moved - moved) * lift;
            drifting += (unit.Velocity - drifting) * lift;
            liftDrift = away * lift;
        }
        // The flip leaves the ship at much the same speed whatever it drifted at before, so a ship
        // drifting away from the tower covers less ground in it and lights closer.
        moved += axis * (drifting.Dot(axis) * plan.AlongDriftS);
        // Across the arms the burn keeps the drift and relaxes toward the surface-layer wind while
        // it stops: light upwind of the arms.
        double crossDrift = drifting.Dot(across);
        moved += across * (crossDrift * plan.CrossDriftS + (layer.Dot(across) - crossDrift) * plan.CrossWindS);
        return (moved, liftDrift);
    }
}

/// <summary>Optional held-start calibration for projected fixed-arm approaches.
/// The positive cross direction is up × arm. The reverse approach faces against the arm.</summary>
public sealed record TowerCatchWindStart(
    [property: JsonPropertyName("driftOnsetMps")] double DriftOnsetMps,
    [property: JsonPropertyName("driftSpanMps")] double DriftSpanMps,
    [property: JsonPropertyName("additionalThrottle")] double AdditionalThrottle,
    [property: JsonPropertyName("steeringDelayS")] double SteeringDelayS,
    [property: JsonPropertyName("crossPreviewS")] double CrossPreviewS,
    [property: JsonPropertyName("crossLeadS")] double CrossLeadS,
    [property: JsonPropertyName("trimDegPerMps")] double TrimDegPerMps,
    [property: JsonPropertyName("maxTrimReductionDeg")] double MaxTrimReductionDeg)
{
    internal void Validate(TowerCatchBurnDefinition d)
    {
        double[] values = [DriftOnsetMps, DriftSpanMps, AdditionalThrottle, SteeringDelayS,
            CrossPreviewS, CrossLeadS, TrimDegPerMps, MaxTrimReductionDeg];
        if (values.Any(v => !double.IsFinite(v) || v <= 0)
            || d.HeldSteeringStartS <= 0 || d.HeldSteeringStartS + SteeringDelayS > d.IgnitionHoldSeconds
            || d.IgnitionHoldThrottle + AdditionalThrottle > 1 || MaxTrimReductionDeg > d.HeldTrimDeg)
            throw new InvalidDataException($"Invalid windStart calibration for {d.Id}.");
    }

    internal double HoldBlend(double outwardMps) =>
        System.Math.Clamp((outwardMps - DriftOnsetMps) / DriftSpanMps, 0, 1);
}
