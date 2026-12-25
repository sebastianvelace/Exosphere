namespace Exosphere.Simulation.Flight;

using System.Text.Json.Serialization;
using Exosphere.Simulation.Math;

/// <summary>
/// Side guidance of the braking about the centre of percussion. A gimbal deflection that turns
/// the ship toward the cradle first pushes the centre of mass away from it (the right-half-plane
/// zero of thrust vector control). The point <c>d = I/(m·l)</c> above the centre of mass, with
/// <c>l</c> the lever of the gimbals, feels no such push: its side acceleration is the thrust
/// acceleration times the lean. <see cref="LeanTrajectoryPlanner"/> plans that point to rest over
/// the cradle inside the lean, deflection and slew the ship has, and the gimbals fly the plan.
/// </summary>
public sealed class TowerCatchTerminalSteering
{
    /// <summary>Time from ignition at which the ship should be at rest over the cradle (s).</summary>
    [JsonPropertyName("arrivalS")] public double ArrivalS { get; init; }
    /// <summary>Time the plan holds the ship at rest after the arrival (s).</summary>
    [JsonPropertyName("restS")] public double RestS { get; init; }
    /// <summary>Shortest horizon of the plan by lit engines, one first (s).</summary>
    [JsonPropertyName("minimumHorizonS")] public double[] MinimumHorizonS { get; init; } = [];
    /// <summary>Largest lean the plan may hold along the arms and across them (deg).</summary>
    [JsonPropertyName("maximumLeanDeg")] public double MaximumLeanDeg { get; init; }
    [JsonPropertyName("maximumCrossLeanDeg")] public double MaximumCrossLeanDeg { get; init; }
    /// <summary>Share of the gimbal authority and of its slew the plan may use on each axis.</summary>
    [JsonPropertyName("authorityFraction")] public double AuthorityFraction { get; init; }
    [JsonPropertyName("slewFraction")] public double SlewFraction { get; init; }
    /// <summary>Time between plans (s).</summary>
    [JsonPropertyName("planIntervalS")] public double PlanIntervalS { get; init; }
    /// <summary>Time constant of the side-force estimate (s).</summary>
    [JsonPropertyName("sideForceTimeConstantS")] public double SideForceTimeConstantS { get; init; }
    /// <summary>
    /// Acceptable errors at rest: position (m) and speed (m/s) along the arms and across them,
    /// lean (deg) and lean rate (deg/s). The rails take up an offset along the arms.
    /// </summary>
    [JsonPropertyName("arrivalPositionM")] public double[] ArrivalPositionM { get; init; } = [];
    [JsonPropertyName("arrivalSpeedMps")] public double[] ArrivalSpeedMps { get; init; } = [];
    [JsonPropertyName("arrivalLeanDeg")] public double ArrivalLeanDeg { get; init; }
    [JsonPropertyName("arrivalLeanRateDegPerS")] public double ArrivalLeanRateDegPerS { get; init; }
    /// <summary>Lean and share of the slew whose use for one second costs as much as one acceptable arrival error.</summary>
    [JsonPropertyName("runningLeanDeg")] public double RunningLeanDeg { get; init; }
    [JsonPropertyName("runningSlewFraction")] public double RunningSlewFraction { get; init; }

    internal void Validate(TowerCatchBurnDefinition d)
    {
        double[] positive = [ArrivalS, MaximumLeanDeg, MaximumCrossLeanDeg, AuthorityFraction, SlewFraction, PlanIntervalS,
            SideForceTimeConstantS, RestS, ArrivalLeanDeg, ArrivalLeanRateDegPerS,
            RunningLeanDeg, RunningSlewFraction, .. MinimumHorizonS, .. ArrivalPositionM, .. ArrivalSpeedMps];
        if (MinimumHorizonS.Length != 3 || ArrivalPositionM.Length != 2 || ArrivalSpeedMps.Length != 2
            || positive.Any(v => !double.IsFinite(v) || v <= 0.0)
            || AuthorityFraction > 1.0 || SlewFraction > 1.0 || MaximumLeanDeg >= 45.0 || MaximumCrossLeanDeg >= 45.0)
            throw new InvalidDataException($"Invalid terminal steering for {d.Id}.");
    }

    internal double HorizonS(double elapsedS, int litEngines) => System.Math.Max(ArrivalS + RestS - elapsedS,
        MinimumHorizonS[System.Math.Clamp(litEngines, 1, MinimumHorizonS.Length) - 1]);

    /// <summary>Time left before the ship should be at rest over the cradle (s).</summary>
    internal double TimeToRestS(double elapsedS) => System.Math.Max(0.0, ArrivalS - elapsedS);

    /// <param name="leanAuthority">Lean acceleration this axis gets at full deflection without rolling the ship (rad/s²).</param>
    /// <param name="lastEngineShare">What of it the last engine keeps when it carries the ship alone.</param>
    internal LeanLimits Limits(bool across, double leanAuthority, double gimbalRangeDeg, double gimbalRateDegPerS,
        double gimbalAccelerationDegPerS2, double lastSlew, double toLastEngineS, double lastEngineShare) =>
        new(System.Math.Tan((across ? MaximumCrossLeanDeg : MaximumLeanDeg) * MathUtils.DEG_TO_RAD),
            AuthorityFraction * leanAuthority,
            SlewFraction * leanAuthority * gimbalRateDegPerS / gimbalRangeDeg,
            toLastEngineS, lastEngineShare,
            gimbalAccelerationDegPerS2 > 0.0 ? SlewFraction * leanAuthority * gimbalAccelerationDegPerS2 / gimbalRangeDeg : double.PositiveInfinity,
            lastSlew);

    internal LeanWeights Weights(bool across, in LeanLimits limits)
    {
        double lean = ArrivalLeanDeg * MathUtils.DEG_TO_RAD, rate = ArrivalLeanRateDegPerS * MathUtils.DEG_TO_RAD;
        double slew = RunningSlewFraction * limits.AccelerationRate;
        return new(InverseSquare(ArrivalPositionM[across ? 1 : 0]), InverseSquare(ArrivalSpeedMps[across ? 1 : 0]), InverseSquare(lean), InverseSquare(rate),
            InverseSquare(limits.Acceleration), InverseSquare(RunningLeanDeg * MathUtils.DEG_TO_RAD),
            0.0, InverseSquare(slew));
    }

    private static double InverseSquare(double value) => 1.0 / (value * value);
}
