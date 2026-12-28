namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;

public enum CommercialAscentPhase { FirstStage, FirstStageCutoff, Separated, SecondStage, Orbit }

/// <summary>What the owner of the vessel has to carry out, or show, after a control step.</summary>
[Flags]
public enum CommercialAscentEvents
{
    None = 0,
    FirstStageCutoff = 1,
    StageSeparation = 2,
    SecondStageStart = 4,
    FairingRelease = 8,
    Orbit = 16,
}

/// <summary>
/// [G] on Falcon 9 and New Glenn, from liftoff to orbit in the published order: first-stage
/// cutoff on its landing reserve, separation, second-stage start, fairing release once the
/// free-molecular heating allows it, and one burn to cutoff. It commands throttle and attitude;
/// the splits are the caller's, because they create vessels.
/// </summary>
public sealed class CommercialAscentController
{
    /// <summary>Above this a vehicle without its first stage is a second stage under way.</summary>
    public const double SecondStageMinimumAltitudeM = 40_000.0;

    /// <summary>
    /// Share of the first stage's load burned last with the nose on the velocity: about seven
    /// seconds. The stages then part at no angle of attack, which their thrusters could not hold.
    /// </summary>
    public const double AlignmentPropellantFraction = 0.05;

    private readonly CommercialAscentDefinition _definition;
    private readonly double _targetAltitudeM, _minimumPeriapsisM;
    private double _phaseEpoch;

    public CommercialAscentController(CommercialAscentDefinition definition,
        double targetAltitudeM, double minimumPeriapsisM)
    {
        _definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _targetAltitudeM = targetAltitudeM;
        _minimumPeriapsisM = minimumPeriapsisM;
    }

    public CommercialAscentPhase Phase { get; private set; } = CommercialAscentPhase.FirstStage;

    /// <summary>True while a stage below is still attached.</summary>
    public static bool HasFirstStage(Vessel vessel) => vessel.Parts.Parts.Any(IsStagePending);

    /// <summary>True for a two-stage stack, or for its second stage already high enough.</summary>
    public static bool CanFly(Vessel vessel, CelestialBody body)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        int separations = vessel.Parts.Parts.Count(IsStagePending);
        return CommercialAscentProfile.Flies(vessel) && (separations == 1
            || separations == 0 && vessel.GetAltitude(body) > SecondStageMinimumAltitudeM);
    }

    /// <summary>A payload still under its fairing that the flow can no longer heat above the limit.</summary>
    public bool CanReleaseFairing(Vessel vessel, CelestialBody body) =>
        !HasFirstStage(vessel) && FairingSeparation.Find(vessel) != null
        && FairingSeparation.FreeMolecularHeating(vessel, body) < _definition.FairingHeatingLimitWPerM2;

    /// <summary>
    /// Where the nose belongs now, whoever holds the throttle: the pitch program and then the
    /// velocity on the first stage, the closed loop on the second. With the engines off only
    /// thrusters turn the vehicle, so the nose stays in the wind.
    /// </summary>
    public Vector3d ComputeAim(Vessel vessel, CelestialBody body, double epoch)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(body);
        var east = body.GetEastDirection(vessel.Position);
        bool firstStage = HasFirstStage(vessel);
        if (vessel.Throttle <= 0.0 || firstStage && FirstStagePropellantFraction(vessel)
            < _definition.FirstStageReserveFraction + AlignmentPropellantFraction)
            return vessel.GetAirRelativeVelocity(body).Normalized;
        if (!firstStage)
            return ClosedLoopInsertionGuidance.ComputeAim(vessel, body, _targetAltitudeM, east);

        var relative = vessel.Position - body.Position;
        var orbit = OrbitalElements.FromStateVector(relative, vessel.Velocity - body.Velocity,
            body.GM, body.Id, epoch);
        double elevation = AscentProgram.LoftedElevationDeg(vessel.GetAltitude(body),
            orbit.Apoapsis - body.Radius, _targetAltitudeM, _definition.GravityTurnHeightM);
        return AttitudeGuidance.AimFromElevation(relative.Normalized, east, elevation * MathUtils.DEG_TO_RAD);
    }

    public CommercialAscentEvents Step(Vessel vessel, CelestialBody body, double epoch)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(body);
        var events = AdvancePhase(vessel, body, epoch);
        if (Phase == CommercialAscentPhase.Orbit)
        {
            vessel.Throttle = 0.0;
            vessel.PitchYawRoll = Vector3d.Zero;
            return events;
        }
        vessel.Throttle = Phase switch
        {
            CommercialAscentPhase.FirstStage => System.Math.Min(LoadThrottle(vessel, body),
                AscentProgram.DynamicPressureThrottle(vessel.GetDynamicPressure(body))),
            CommercialAscentPhase.SecondStage => LoadThrottle(vessel, body),
            _ => 0.0,
        };
        vessel.PitchYawRoll = CommercialAscentProfile.ComputePointingCommand(
            vessel, body, ComputeAim(vessel, body, epoch));
        if (Phase == CommercialAscentPhase.SecondStage && CanReleaseFairing(vessel, body))
            events |= CommercialAscentEvents.FairingRelease;
        return events;
    }

    private CommercialAscentEvents AdvancePhase(Vessel vessel, CelestialBody body, double epoch)
    {
        if (Phase < CommercialAscentPhase.Separated && !HasFirstStage(vessel))
        {
            // Engaged, or staged by hand, with the first stage already gone.
            Phase = CommercialAscentPhase.SecondStage;
            return CommercialAscentEvents.SecondStageStart;
        }
        double elapsed = epoch - _phaseEpoch;
        switch (Phase)
        {
            case CommercialAscentPhase.FirstStage
                when FirstStagePropellantFraction(vessel) <= _definition.FirstStageReserveFraction:
                return Enter(CommercialAscentPhase.FirstStageCutoff, CommercialAscentEvents.FirstStageCutoff);
            case CommercialAscentPhase.FirstStageCutoff when elapsed >= _definition.SeparationDelaySeconds:
                return Enter(CommercialAscentPhase.Separated, CommercialAscentEvents.StageSeparation);
            case CommercialAscentPhase.Separated when elapsed >= _definition.SecondStageStartDelaySeconds:
                return Enter(CommercialAscentPhase.SecondStage, CommercialAscentEvents.SecondStageStart);
            case CommercialAscentPhase.SecondStage
                when ClosedLoopInsertionGuidance.IsInserted(vessel, body, _minimumPeriapsisM, epoch):
                return Enter(CommercialAscentPhase.Orbit, CommercialAscentEvents.Orbit);
            default:
                return CommercialAscentEvents.None;
        }

        CommercialAscentEvents Enter(CommercialAscentPhase phase, CommercialAscentEvents reached)
        {
            Phase = phase;
            _phaseEpoch = epoch;
            return reached;
        }
    }

    /// <summary>Full thrust, or what keeps the published axial load of the payload.</summary>
    private double LoadThrottle(Vessel vessel, CelestialBody body)
    {
        double fullThrust = vessel.GetMaximumThrust(body);
        return fullThrust <= 0.0 ? 1.0 : System.Math.Min(1.0,
            _definition.MaximumAxialLoadG * 9.80665 * vessel.TotalMass / fullThrust);
    }

    private static bool IsStagePending(Part part) =>
        part.Definition.Category == PartCategory.Decoupler && part.IsStagingActive;

    private static double FirstStagePropellantFraction(Vessel vessel)
    {
        double left = 0.0, load = 0.0;
        foreach (var part in vessel.Parts.CurrentStageParts())
        {
            left += part.LiquidFuel + part.Oxidizer;
            load += part.Definition.FuelCapacityLF + part.Definition.FuelCapacityOx;
        }
        return load > 0.0 ? left / load : 0.0;
    }
}
