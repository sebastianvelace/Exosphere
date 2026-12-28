namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;

public enum SaturnVAscentPhase { FirstStage, SecondStage, ThirdStage, Orbit }

/// <summary>What the owner of the vessel has to carry out, or show, after a control step.</summary>
[Flags]
public enum SaturnVAscentEvents
{
    None = 0,
    Liftoff = 1,
    FirstStageSeparation = 2,
    EscapeTowerJettison = 4,
    SecondStageSeparation = 8,
    Orbit = 16,
}

/// <summary>
/// The Saturn V from ignition to its parking orbit, for whoever flies it: the mission director, [G] in
/// free flight and the tests. The S-IC pitches over and follows a gravity turn; the S-II and the S-IVB
/// steer in closed loop, in a given orbital plane or along a heading. It commands engines and attitude;
/// the splits are the caller's, because they create vessels.
/// </summary>
public sealed class SaturnVAscentController
{
    /// <summary>
    /// Above this share of its load an S-II is not at the end of its burn, whatever the clock says: it
    /// happens to a crew that hands over late. The flown cutoffs left 1 to 2 %.
    /// </summary>
    public const double SiiCutoffMaximumPropellantFraction = 0.1;

    private readonly SaturnVAscentSchedule _schedule;
    private readonly double _minimumPeriapsisM;
    private readonly Vector3d? _planeNormal;
    private double _ignitionEpoch = double.NaN;
    private double _sicCutoffElapsed = double.NaN;
    private double _siiStartElapsed = double.NegativeInfinity;
    private double _pitchOverDelay;
    private bool _towerReleased;

    /// <param name="planeNormal">Plane of the parking orbit; null flies along the heading of each step.</param>
    public SaturnVAscentController(SaturnVAscentSchedule schedule, double minimumPeriapsisM, Vector3d? planeNormal = null)
    {
        _schedule = schedule ?? throw new ArgumentNullException(nameof(schedule));
        _minimumPeriapsisM = minimumPeriapsisM;
        _planeNormal = planeNormal;
    }

    public SaturnVAscentPhase Phase { get; private set; } = SaturnVAscentPhase.FirstStage;

    /// <summary>Range zero of the event times; NaN until the arms let go.</summary>
    public double RangeZeroEpoch { get; private set; } = double.NaN;

    /// <summary>Takes a stack that is already flying, at the stage it still carries.</summary>
    public static SaturnVAscentController Resume(SaturnVAscentSchedule schedule, double minimumPeriapsisM,
        Vector3d? planeNormal, Vessel vessel, CelestialBody earth, double rangeZeroEpoch, double epoch)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(earth);
        var controller = new SaturnVAscentController(schedule, minimumPeriapsisM, planeNormal)
        {
            RangeZeroEpoch = rangeZeroEpoch,
            Phase = Has(vessel, "sic_engine_cluster") ? SaturnVAscentPhase.FirstStage
                : Has(vessel, "sii_engine_cluster") ? SaturnVAscentPhase.SecondStage : SaturnVAscentPhase.ThirdStage,
            _towerReleased = !Has(vessel, "launch_escape_system"),
            _siiStartElapsed = epoch - rangeZeroEpoch,
        };
        // A stack that was flown straight up has no turn to follow yet: the pitch-over starts now.
        var air = vessel.GetAirRelativeVelocity(earth);
        double elapsed = epoch - rangeZeroEpoch;
        bool vertical = air.Magnitude < 10.0
            || air.Normalized.Dot(earth.GetGeodeticUp(vessel.Position)) > System.Math.Sin(88.0 * MathUtils.DEG_TO_RAD);
        if (vertical) controller._pitchOverDelay = System.Math.Max(0.0, elapsed - SaturnVAscentSchedule.PitchOverStartSeconds);
        return controller;
    }

    /// <summary>True for a Saturn V that still has a stage to burn on the way to orbit.</summary>
    public static bool CanFly(Vessel vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        return Has(vessel, "sivb_tank") && (Has(vessel, "sii_engine_cluster") || Has(vessel, "sic_engine_cluster"));
    }

    /// <summary>Commands engines and attitude for one step and reports what is due.</summary>
    /// <param name="heading">Horizontal downrange direction, used without an orbital plane.</param>
    public SaturnVAscentEvents Step(Vessel vessel, CelestialBody earth, double epoch, Vector3d heading)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(earth);
        if (Phase == SaturnVAscentPhase.Orbit) return SaturnVAscentEvents.None;
        if (vessel.IsGroundHeld)
        {
            vessel.Throttle = 1.0;
            if (double.IsNaN(_ignitionEpoch)) _ignitionEpoch = epoch;
            if (!_schedule.IsHoldDownReleaseDue(epoch - _ignitionEpoch, vessel.GetThrustToWeightRatio(earth), vessel.Throttle))
                return SaturnVAscentEvents.None;
            vessel.ReleaseGroundHold();
            RangeZeroEpoch = epoch - _schedule.HoldDownReleaseRangeTimeSeconds;
            return SaturnVAscentEvents.Liftoff;
        }

        double elapsed = epoch - RangeZeroEpoch;
        vessel.PitchYawRoll = AttitudeGuidance.ComputeAxisPointingCommand(vessel.Orientation, Vector3d.Up,
            ComputeAim(vessel, earth, epoch, heading), vessel.AngularVelocity, proportionalGain: 2.3,
            dampingGain: Apollo8FlightProfile.AscentDampingGain(vessel.GetPitchYawAngularAuthority(earth)));
        return Phase switch
        {
            SaturnVAscentPhase.FirstStage => FlyFirstStage(vessel, elapsed),
            SaturnVAscentPhase.SecondStage => FlySecondStage(vessel, earth, elapsed),
            _ => FlyThirdStage(vessel, earth, epoch),
        };
    }

    /// <summary>Where the nose should point now, also for a crew that keeps the throttle and the staging.</summary>
    public Vector3d ComputeAim(Vessel vessel, CelestialBody earth, double epoch, Vector3d heading)
    {
        var downrange = _planeNormal is { } plane
            ? plane.Cross(earth.GetGeodeticUp(vessel.Position)).Normalized : heading;
        double elapsed = double.IsNaN(RangeZeroEpoch) ? 0.0 : epoch - RangeZeroEpoch;
        return Has(vessel, "sic_engine_cluster")
            ? GravityTurnGuidance.ComputeAim(vessel, earth, downrange, elapsed - _pitchOverDelay,
                _schedule.PitchOverDegrees, Apollo8FlightProfile.PitchOverEndSeconds)
            : ClosedLoopInsertionGuidance.ComputeAim(vessel, earth,
                Apollo8FlightProfile.ParkingOrbitAltitudeM, downrange, _planeNormal);
    }

    private SaturnVAscentEvents FlyFirstStage(Vessel vessel, double elapsed)
    {
        foreach (var part in vessel.Parts.Parts)
            if (part.Definition.HasVehicleRole("sic_engine_cluster"))
                part.SelectEngineCount(elapsed >= _schedule.SicCenterEngineCutoffSeconds ? 4 : 5);
        if (double.IsNaN(_sicCutoffElapsed) && _schedule.IsSicCutoff(vessel, elapsed)) _sicCutoffElapsed = elapsed;
        vessel.Throttle = double.IsNaN(_sicCutoffElapsed) ? 1.0 : 0.0;
        _schedule.FireUllageMotorsWhenDue(vessel, elapsed - _sicCutoffElapsed);
        if (!(elapsed >= _sicCutoffElapsed + _schedule.SicSeparationDelaySeconds)) return SaturnVAscentEvents.None;
        Phase = SaturnVAscentPhase.SecondStage;
        _siiStartElapsed = elapsed + SaturnVAscentSchedule.SiiStartDelaySeconds;
        return SaturnVAscentEvents.FirstStageSeparation;
    }

    private SaturnVAscentEvents FlySecondStage(Vessel vessel, CelestialBody earth, double elapsed)
    {
        _schedule.OperateSiiEngines(vessel, elapsed);
        bool loaded = SiiPropellantFraction(vessel) > SiiCutoffMaximumPropellantFraction;
        vessel.Throttle = elapsed >= _siiStartElapsed && (loaded || elapsed < _schedule.SiiCutoffSeconds) ? 1.0 : 0.0;
        var events = SaturnVAscentEvents.None;
        if (!_towerReleased && elapsed >= _schedule.EscapeTowerJettisonSeconds)
        {
            _towerReleased = true;
            events |= SaturnVAscentEvents.EscapeTowerJettison;
        }
        bool burning = elapsed < _siiStartElapsed + 10.0 || vessel.ComputeThrust(earth).Magnitude >= 1.0;
        if (!_schedule.IsSiiSeparationDue(vessel, earth, elapsed) || loaded && burning) return events;
        Phase = SaturnVAscentPhase.ThirdStage;
        vessel.Throttle = 1.0;
        return events | SaturnVAscentEvents.SecondStageSeparation;
    }

    private SaturnVAscentEvents FlyThirdStage(Vessel vessel, CelestialBody earth, double epoch)
    {
        // Cut off once the flown orbit clears the atmosphere, not at the historical clock.
        vessel.Throttle = 1.0;
        if (!ClosedLoopInsertionGuidance.IsInserted(vessel, earth, _minimumPeriapsisM, epoch)) return SaturnVAscentEvents.None;
        vessel.Throttle = 0.0;
        vessel.PitchYawRoll = Vector3d.Zero;
        Phase = SaturnVAscentPhase.Orbit;
        return SaturnVAscentEvents.Orbit;
    }

    private static double SiiPropellantFraction(Vessel vessel)
    {
        double held = 0.0, capacity = 0.0;
        foreach (var part in vessel.Parts.Parts)
        {
            if (!part.Definition.HasVehicleRole("sii_tank")) continue;
            held += part.LiquidFuel + part.Oxidizer;
            capacity += part.Definition.FuelCapacityLF + part.Definition.FuelCapacityOx;
        }
        return capacity > 0.0 ? held / capacity : 0.0;
    }

    private static bool Has(Vessel vessel, string role) => vessel.Parts.Parts.Any(part => part.Definition.HasVehicleRole(role));
}
