namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;

public enum ManeuverBurnPhase { Coasting, Aligning, Burning, Stopping, Complete }

/// <summary>
/// Flies a planned impulsive maneuver as a finite burn: turns to the attitude ahead of time, lights
/// the engine so that half of the velocity change falls on each side of the node, and cuts it when
/// the velocity the vehicle has gained, plus what the engine still gives while it stops, reaches the
/// plan. The gain is measured as an accelerometer does (velocity change less gravity). It decides on
/// the simulation's control clock and may ask for a shorter interval, as flight computers time a
/// cutoff between two passes of their guidance, so the burn does not depend on frames or warp.
/// Only throttle and attitude commands are written.
/// </summary>
public sealed class ManeuverBurn
{
    private const double AlignmentCosine = 0.998, SettledRateRadPerS = 0.03;
    /// <summary>
    /// Rate of the turn to the burn attitude. A turn on thrusters pays its rate twice in propellant:
    /// flat out, a fuelled Falcon 9 second stage empties its nitrogen before it stops.
    /// </summary>
    private const double TurnRateRadPerS = 0.5 * MathUtils.DEG_TO_RAD;
    private const double PlannedAuthorityFraction = 0.5, TurnRateGainPerS = 0.5, BurnRateGainPerS = 1.0, RollDampingGain = 25.0;
    /// <summary>Time before ignition by which the vehicle should be settled in the burn attitude.</summary>
    private const double SettledLeadSeconds = 60.0;
    private static readonly double GimbalOnlyCosine = System.Math.Cos(30.0 * MathUtils.DEG_TO_RAD);
    /// <summary>Before ignition by less than this, the node no longer moves with the orbit estimate.</summary>
    private const double FrozenNodeSeconds = 10.0;

    private double _nodeEpoch;
    private Vector3d _deltaV;
    /// <summary>Epoch by which the turn started should have ended.</summary>
    private double _pointedBy;
    private readonly bool _closedByOwner;
    private Vector3d _gained;
    private Vector3d _lastVelocity, _lastGravity;
    private double _lastEpoch = double.NaN;

    public ManeuverBurnPhase Phase { get; private set; } = ManeuverBurnPhase.Coasting;
    /// <summary>Epoch at which the engine should reach thrust; NaN until planned.</summary>
    public double IgnitionEpoch { get; private set; } = double.NaN;
    /// <summary>Epoch from which the vehicle turns to the burn attitude; NaN until planned.</summary>
    public double AlignmentEpoch { get; private set; } = double.NaN;
    /// <summary>Epoch of the engine command; NaN before it.</summary>
    public double CommandEpoch { get; private set; } = double.NaN;
    public double DurationSeconds { get; private set; }
    /// <summary>Seconds to the next decision this burn needs, at most one control period.</summary>
    public double NextIntervalSeconds { get; private set; } = Universe.DeterministicControlPeriodSeconds;

    public double PlannedDeltaVMps => _deltaV.Magnitude;
    public double GainedDeltaVMps => _gained.Dot(_deltaV.Normalized);

    /// <param name="nodeEpoch">Epoch of the impulsive maneuver.</param>
    /// <param name="deltaV">Velocity change of the plan, inertial (m/s).</param>
    /// <param name="closedByOwner">
    /// The owner ends the burn on a result of its own (<see cref="CutOff"/>), such as a periapsis;
    /// the burn itself then only stops at one and a half times the plan.
    /// </param>
    public ManeuverBurn(double nodeEpoch, Vector3d deltaV, bool closedByOwner = false)
    {
        if (!double.IsFinite(nodeEpoch) || !double.IsFinite(deltaV.Magnitude) || deltaV.Magnitude <= 0.0)
            throw new ArgumentException("A maneuver needs an epoch and a velocity change.");
        _closedByOwner = closedByOwner;
        _nodeEpoch = nodeEpoch;
        _deltaV = deltaV;
    }

    /// <summary>
    /// A better estimate of the node while the vehicle coasts to it. The last seconds keep the
    /// estimate they have: a node about to pass would otherwise jump to the next revolution.
    /// </summary>
    public void Retarget(double nodeEpoch, Vector3d deltaV, double epoch)
    {
        if (Phase > ManeuverBurnPhase.Aligning
            || IgnitionEpoch - epoch < FrozenNodeSeconds
            || !double.IsFinite(nodeEpoch) || !(deltaV.Magnitude > 0.0)) return;
        _nodeEpoch = nodeEpoch;
        _deltaV = deltaV;
    }

    /// <summary>Whether the burn owns throttle and attitude at <paramref name="epoch"/>, and so needs the control clock.</summary>
    public bool Controls(double epoch) =>
        Phase is ManeuverBurnPhase.Aligning or ManeuverBurnPhase.Burning or ManeuverBurnPhase.Stopping
        || Phase == ManeuverBurnPhase.Coasting && epoch >= AlignmentEpoch;

    /// <summary>Times the ignition and the turn to the burn attitude from the vehicle as it is now.</summary>
    public void Plan(Vessel vessel, CelestialBody body)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(body);
        if (Phase > ManeuverBurnPhase.Aligning) return;
        (DurationSeconds, double centre) = Impulse(vessel, body, PlannedDeltaVMps);
        IgnitionEpoch = _nodeEpoch - centre;
        double angle = System.Math.Acos(System.Math.Clamp(
            vessel.Orientation.Rotate(Vector3d.Up).Normalized.Dot(_deltaV.Normalized), -1.0, 1.0));
        double authority = vessel.GetPitchYawAngularAuthority(body);
        AlignmentEpoch = IgnitionEpoch - SettledLeadSeconds - angle / TurnRateRadPerS
            - (authority > 0.0 ? TurnRateRadPerS / (PlannedAuthorityFraction * authority) : 0.0);
    }

    /// <summary>
    /// Duration of a full-thrust burn of <paramref name="deltaV"/> and the time from its start at
    /// which it is centred: ∫a·t dt / Δv, past the half because the vehicle gets lighter.
    /// </summary>
    public static (double DurationSeconds, double CentreSeconds) Impulse(Vessel vessel, CelestialBody body, double deltaV)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(body);
        double pressure = body.GetAtmosphericPressure(vessel.Position), thrust = 0.0, flow = 0.0;
        foreach (var engine in vessel.Parts.ActiveEngines)
        {
            var full = engine.GetFullThrottlePerformance(pressure);
            thrust += full.ThrustN;
            flow += full.MassFlowKgS;
        }
        if (thrust <= 0.0 || flow <= 0.0) return (0.0, 0.0);
        double mass = vessel.TranslationalMassKg, exhaust = thrust / flow;
        double duration = mass / flow * (1.0 - System.Math.Exp(-deltaV / exhaust));
        return (duration, mass / flow - exhaust * duration / deltaV);
    }

    /// <summary>One guidance pass at <paramref name="epoch"/>, before the forces of the interval act.</summary>
    public void Advance(Vessel vessel, CelestialBody body, IReadOnlyList<CelestialBody> bodies, double epoch)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(body);
        NextIntervalSeconds = Universe.DeterministicControlPeriodSeconds;
        if (!Controls(epoch)) return;
        if (Phase == ManeuverBurnPhase.Stopping)
        {
            // The chambers are still emptying: the last of the plan is delivered here.
            MeasureGain(vessel, bodies, epoch);
            if (vessel.ComputeThrust(body).Magnitude <= 0.0) Phase = ManeuverBurnPhase.Complete;
            return;
        }
        var direction = _deltaV.Normalized;
        vessel.SASEnabled = false;
        var authority = vessel.GetAttitudeAuthorityBody(body);
        vessel.PitchYawRoll = AttitudeGuidance.ComputeTimeOptimalAxisPointingCommand(vessel.Orientation, Vector3d.Up,
            direction, vessel.AngularVelocity, authority, authority, PlannedAuthorityFraction, TurnRateRadPerS,
            Phase == ManeuverBurnPhase.Burning ? BurnRateGainPerS : TurnRateGainPerS, RollDampingGain);

        if (Phase < ManeuverBurnPhase.Burning)
        {
            if (Phase == ManeuverBurnPhase.Coasting)
                _pointedBy = System.Math.Max(IgnitionEpoch, epoch + IgnitionEpoch - AlignmentEpoch);
            Phase = ManeuverBurnPhase.Aligning;
            vessel.Throttle = 0.0;
            Plan(vessel, body);
            double wait = IgnitionEpoch - StartSeconds(vessel) - epoch;
            NextIntervalSeconds = System.Math.Clamp(wait, ShortestIntervalSeconds, NextIntervalSeconds);
            if (wait > ShortestIntervalSeconds) return;
            double pointing = vessel.Orientation.Rotate(Vector3d.Up).Normalized.Dot(direction);
            // A stack without thrusters only turns on its gimbals: it lights near the attitude and steers under thrust.
            bool gimbalOnly = vessel.GetPitchYawAngularAuthority(body) <= 0.0;
            if (pointing < (gimbalOnly ? GimbalOnlyCosine : AlignmentCosine)
                || !gimbalOnly && vessel.AngularVelocity.Magnitude > SettledRateRadPerS) return;
            Phase = ManeuverBurnPhase.Burning;
            CommandEpoch = epoch;
        }

        MeasureGain(vessel, bodies, epoch);
        double mass = vessel.TranslationalMassKg;
        double thrust = vessel.ComputeThrust(body).Dot(direction);
        double left = PlannedDeltaVMps * (_closedByOwner ? 1.5 : 1.0) - GainedDeltaVMps - StoppingImpulse(vessel, body) / mass;
        if (left <= 0.0 || vessel.IsDestroyed || vessel.StructuralControlLost || IsOutOfPropellant(vessel))
        {
            CutOff(vessel);
            return;
        }
        vessel.Throttle = 1.0;
        if (thrust > 0.0)
            NextIntervalSeconds = System.Math.Clamp(left * mass / thrust, ShortestIntervalSeconds, NextIntervalSeconds);
    }

    /// <summary>
    /// True when the vehicle could not point in time and the whole planned burn has gone by: lighting
    /// now would fly a different orbit, so the owner should drop the plan.
    /// </summary>
    public bool Missed(double epoch) =>
        Phase == ManeuverBurnPhase.Aligning && epoch > _pointedBy + System.Math.Max(DurationSeconds, SettledLeadSeconds);

    /// <summary>Epoch of the node the burn is centred on.</summary>
    public double NodeEpoch => _nodeEpoch;

    /// <summary>Commands the engines off; the burn ends once they are.</summary>
    public void CutOff(Vessel vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        vessel.Throttle = 0.0;
        vessel.PitchYawRoll = Vector3d.Zero;
        if (Phase == ManeuverBurnPhase.Burning) Phase = ManeuverBurnPhase.Stopping;
    }

    private const double ShortestIntervalSeconds = 1e-3;

    private void MeasureGain(Vessel vessel, IReadOnlyList<CelestialBody> bodies, double epoch)
    {
        var velocity = vessel.CenterOfMassVelocity;
        var gravity = vessel.ComputeGravityAt(vessel.CenterOfMass, bodies);
        if (!double.IsNaN(_lastEpoch))
            _gained += velocity - _lastVelocity - (gravity + _lastGravity) * (0.5 * (epoch - _lastEpoch));
        (_lastVelocity, _lastGravity, _lastEpoch) = (velocity, gravity, epoch);
    }

    /// <summary>From the command to the middle of the thrust rise, for the slowest engine.</summary>
    private static double StartSeconds(Vessel vessel) => vessel.Parts.ActiveEngines
        .Select(engine => engine.Definition)
        .Select(engine => engine.EngineChillSeconds + engine.EngineSpinPrimeSeconds + engine.EngineIgnitionSeconds
            + 0.5 * ChamberLag * engine.EngineStartupSeconds)
        .DefaultIfEmpty().Max();

    /// <summary>
    /// Impulse (N·s) the running engines still give after the cutoff command, while their chambers
    /// empty. Each step of the simulation flies the level its chambers reach at its end.
    /// </summary>
    private static double StoppingImpulse(Vessel vessel, CelestialBody body)
    {
        double pressure = body.GetAtmosphericPressure(vessel.Position), impulse = 0.0;
        foreach (var engine in vessel.Parts.ActiveEngines)
        {
            double full = engine.GetFullThrottleThrustMagnitude(pressure);
            double level = full > 0.0 ? engine.GetThrustMagnitude(pressure) / full : 0.0;
            impulse += 0.5 * full * level * System.Math.Max(0.0, level * ChamberLag * engine.Definition.EngineShutdownSeconds
                - Universe.DeterministicControlPeriodSeconds);
        }
        return impulse;
    }

    /// <summary>The chamber pressure of <see cref="Part"/> follows its throttle in 1.25 times the throttle's own time.</summary>
    private const double ChamberLag = 1.25;

    private static bool IsOutOfPropellant(Vessel vessel) =>
        vessel.Parts.ActiveEngines.Any() && vessel.Parts.ActiveEngines.All(engine => engine.FuelDepleted);
}
