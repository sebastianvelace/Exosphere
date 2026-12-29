namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;

/// <summary>What the owner of the vessels has to carry out, or show, after a control step.</summary>
[Flags]
public enum MercurySpacecraftEvents
{
    None = 0,
    Retrofire = 1,
    RetrofireComplete = 2,
    RetroPackJettison = 4,
    ParachutesArmed = 8,
}

/// <summary>Times and choices of one Mercury flight, in seconds after liftoff.</summary>
/// <param name="CoastPitchDegrees">Nose-down angle held between the turnaround and the retro attitude.</param>
/// <param name="RetroAttitudeSeconds">When the spacecraft takes its retro attitude.</param>
/// <param name="RetrofireSeconds">Ignition of the first retro motor.</param>
/// <param name="KeepsRetroPack">True for Friendship 7, which entered with its pack on.</param>
/// <param name="ParachuteAltitudeM">Height at which the drogue is armed.</param>
public sealed record MercuryFlightPlan(double CoastPitchDegrees, double RetroAttitudeSeconds, double RetrofireSeconds,
    bool KeepsRetroPack, double ParachuteAltitudeM);

/// <summary>
/// A Mercury spacecraft from separation to its parachutes: turnaround with the blunt end forward, 34
/// degree retro attitude, three retro motors five seconds apart, retro pack off, heat shield into the
/// air. It commands attitude and motors; the pack's jettison is the caller's, because it creates a vessel.
/// </summary>
public sealed class MercurySpacecraftSequence(MercuryFlightPlan plan)
{
    /// <summary>The automatic system damped the separation rates for this long before the turnaround.</summary>
    public const double TurnaroundDelaySeconds = 5.0;

    public const double RetroPitchDegrees = 34.0;
    public const double RetroMotorIntervalSeconds = 5.0;
    public const double RetroMotorBurnSeconds = 10.0;
    public const int RetroMotorCount = 3;
    public const double RetrofireDurationSeconds = (RetroMotorCount - 1) * RetroMotorIntervalSeconds + RetroMotorBurnSeconds;

    /// <summary>The pack left one minute after the first motor lit.</summary>
    public const double RetroPackJettisonDelaySeconds = 60.0;

    /// <summary>Dead band of the coast. Estimate: the orbit mode of the automatic system held a few degrees.</summary>
    public const double CoastDeadBandDegrees = 5.0;
    private const double PointingGain = 1.0;
    private const double CoastRestRateRadPerS = 2e-4;
    private const double CoastModeEndSeconds = 120.0;

    private bool _resting;
    private double _separationElapsed = double.NaN;
    private bool _retrofired;
    private bool _retroComplete;
    private bool _packReleased;
    private bool _parachutesArmed;

    public bool IsRetrofireComplete => _retroComplete;

    /// <summary>Takes a spacecraft that is already on its way at <paramref name="elapsed"/>.</summary>
    public void Resume(Vessel vessel, double elapsed)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        _separationElapsed = elapsed - TurnaroundDelaySeconds;
        _retrofired = elapsed >= plan.RetrofireSeconds;
        _retroComplete = elapsed >= plan.RetrofireSeconds + RetrofireDurationSeconds;
        _packReleased = plan.KeepsRetroPack || RetroPack(vessel) == null;
        _parachutesArmed = vessel.HasDeployedParachute;
    }

    public MercurySpacecraftEvents Step(Vessel vessel, CelestialBody earth, double elapsed)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(earth);
        if (double.IsNaN(_separationElapsed)) _separationElapsed = elapsed;
        if (_parachutesArmed) return MercurySpacecraftEvents.None;

        vessel.PitchYawRoll = elapsed < _separationElapsed + TurnaroundDelaySeconds
            ? Vector3d.Zero : HoldAttitude(vessel, earth, ComputeAim(vessel, earth, elapsed), plan.RetrofireSeconds - elapsed);

        var events = FireRetros(vessel, elapsed);
        if (!_packReleased && !plan.KeepsRetroPack && elapsed >= plan.RetrofireSeconds + RetroPackJettisonDelaySeconds)
        {
            _packReleased = true;
            events |= MercurySpacecraftEvents.RetroPackJettison;
        }
        var up = earth.GetGeodeticUp(vessel.Position);
        if (_retroComplete && vessel.GetSurfaceVelocity(earth).Dot(up) < 0.0
            && vessel.GetAltitude(earth) <= plan.ParachuteAltitudeM && vessel.DeployParachutes(earth) > 0)
        {
            _parachutesArmed = true;
            vessel.PitchYawRoll = Vector3d.Zero;
            events |= MercurySpacecraftEvents.ParachutesArmed;
        }
        return events;
    }

    /// <summary>
    /// Holds an attitude. On a long coast the jets rest inside a dead band: once the capsule turns with its
    /// orbit it stays near the attitude by itself, and the 25 kg of peroxide have to last until the entry.
    /// </summary>
    private Vector3d HoldAttitude(Vessel vessel, CelestialBody earth, Vector3d aim, double untilRetrofire)
    {
        double damping = AttitudeGuidance.DampingGainFor(PointingGain,
            System.Math.Max(1e-3, vessel.GetPitchYawAngularAuthority(earth)));
        var command = AttitudeGuidance.ComputeAxisPointingCommand(vessel.Orientation, Vector3d.Up, aim,
            vessel.AngularVelocity, PointingGain, damping, rollDampingGain: damping);
        if (untilRetrofire < CoastModeEndSeconds) return command;
        var radius = vessel.Position - earth.Position;
        var orbitRate = radius.Cross(vessel.Velocity - earth.Velocity) / radius.MagnitudeSquared;
        double cosine = vessel.Orientation.Rotate(Vector3d.Up).Normalized.Dot(aim);
        _resting = _resting ? cosine > System.Math.Cos(CoastDeadBandDegrees * MathUtils.DEG_TO_RAD)
            : (vessel.AngularVelocity - orbitRate).Magnitude < CoastRestRateRadPerS;
        return _resting ? Vector3d.Zero : command;
    }

    /// <summary>Direction of the small end: backwards and down until the retros are out, then into the wake.</summary>
    public Vector3d ComputeAim(Vessel vessel, CelestialBody earth, double elapsed)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(earth);
        var velocity = vessel.GetSurfaceVelocity(earth);
        if (elapsed >= plan.RetrofireSeconds + (plan.KeepsRetroPack ? RetrofireDurationSeconds : RetroPackJettisonDelaySeconds))
            return -velocity.Normalized;
        var up = earth.GetGeodeticUp(vessel.Position);
        double pitch = elapsed >= plan.RetroAttitudeSeconds ? RetroPitchDegrees : plan.CoastPitchDegrees;
        return AttitudeGuidance.AimFromElevation(up, -(velocity - up * velocity.Dot(up)).Normalized, -pitch * MathUtils.DEG_TO_RAD);
    }

    /// <summary>Retro motors burning this long after the first ignition: 1, 2, 2, 1.</summary>
    public static int LitRetroMotors(double sinceRetrofire)
    {
        int lit = 0;
        for (int motor = 0; motor < RetroMotorCount; motor++)
        {
            double burning = sinceRetrofire - motor * RetroMotorIntervalSeconds;
            if (burning >= 0.0 && burning < RetroMotorBurnSeconds) lit++;
        }
        return lit;
    }

    private MercurySpacecraftEvents FireRetros(Vessel vessel, double elapsed)
    {
        if (_retroComplete || elapsed < plan.RetrofireSeconds) return MercurySpacecraftEvents.None;
        double burning = elapsed - plan.RetrofireSeconds;
        if (burning < RetrofireDurationSeconds)
        {
            RetroPack(vessel)?.SelectEngineCount(LitRetroMotors(burning));
            vessel.Throttle = 1.0;
            if (_retrofired) return MercurySpacecraftEvents.None;
            _retrofired = true;
            return MercurySpacecraftEvents.Retrofire;
        }
        vessel.Throttle = 0.0;
        _retroComplete = true;
        return MercurySpacecraftEvents.RetrofireComplete;
    }

    private static Part? RetroPack(Vessel vessel) =>
        vessel.Parts.Parts.FirstOrDefault(part => part.Definition.HasVehicleRole("retro_pack"));
}
