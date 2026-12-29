namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;
using Exosphere.Simulation.Parts;

/// <summary>Where the chase of Gemini VIII stands.</summary>
public enum GeminiChasePhase { PhaseAdjust, Coelliptic, TerminalPhase, Correction, Closing, StationKeeping, FinalApproach }

/// <summary>
/// The rendezvous of Gemini VIII as it was flown: a phase adjustment near the second apogee, a coelliptic
/// orbit 28 km under the Agena and 320 km behind it, a terminal phase of 130 degrees with one
/// correction, braking, and a formation flight before the docking. It commands attitude and OAMS
/// translation; warp and the capture belong to the caller.
/// </summary>
public sealed class GeminiRendezvous(double liftoffEpoch)
{
    /// <summary>Manoeuvre times of the flight, in seconds after liftoff.</summary>
    public const double PhaseAdjustSeconds = 8_305.0;
    public const double CoellipticSeconds = 13_690.0;

    /// <summary>The terminal phase began at 5:14:56 on the flight; the search takes the cheapest epoch around it.</summary>
    public const double TerminalPhaseSearchSeconds = 17_600.0;
    private const double TerminalPhaseSearchSpanSeconds = 3_600.0;

    public const double HeightUnderTargetM = 28_000.0;

    /// <summary>
    /// Distance behind the Agena at the coelliptic manoeuvre. The plan said 275 km; the terminal phase of the
    /// flight came eleven minutes after the planned one, which this distance reproduces. Calibrated.
    /// </summary>
    public const double TrailingDistanceM = 320_000.0;

    /// <summary>Angle by which the spacecraft trailed its target at insertion.</summary>
    public const double InsertionTrailDegrees = 16.9;

    /// <summary>Arc of the ascent among the stars, from the pad to insertion.</summary>
    private const double InsertionArcDegrees = 9.0;

    private const double StandoffM = 500.0;
    private const double HalfBurnSeconds = 32.0;
    private const double VelocityToleranceMps = 0.05;
    private const double ReplanSeconds = 900.0;

    /// <summary>Formation flight ends in time for the last 30 m to be closed at the flown minute.</summary>
    private const double FinalApproachSeconds =
        Gemini8FlightProfile.DockingSeconds - ProximityApproach.WaypointDistanceM / ProximityApproach.FinalClosingSpeedMps;

    private double _phasingSemiMajorAxis = double.NaN;
    private RendezvousInterceptPlan? _intercept;
    private bool _replanned;
    private TranslationLambertBurn? _burn;
    private ProximityApproach? _proximity;
    private double _lastEpoch = double.NaN;
    private bool _ignited;

    public GeminiChasePhase Phase { get; private set; } = GeminiChasePhase.PhaseAdjust;

    /// <summary>True while the thrusters are at work: the caller then runs at the pace of the control clock.</summary>
    public bool IsManeuvering { get; private set; }

    /// <summary>Time left until the next manoeuvre; zero during one and in the formation.</summary>
    public double SecondsToNextAction { get; private set; }

    /// <summary>Speed that the last manoeuvre had to give when it began.</summary>
    public double LastDeltaVMps { get; private set; }

    /// <summary>Set when a burn stopped before its target.</summary>
    public string? BlockReason { get; private set; }

    /// <summary>True in the formation flight, once the waypoint ahead of the docking cone is reached.</summary>
    public bool IsHolding => _proximity is { IsInFormation: true };

    /// <summary>True at the distance and speed where the docking cone can capture.</summary>
    public bool IsReadyToCapture => _proximity is { IsOnFinalApproach: true, PortDistanceM: <= 0.65 };

    /// <summary>
    /// The Agena when Gemini leaves the pad, 101 minutes after its own launch: on a circular orbit of the
    /// planned inclination through the pad, ahead by what leaves the spacecraft
    /// <see cref="InsertionTrailDegrees"/> behind at insertion. Position and velocity from the Earth's centre.
    /// </summary>
    public static (Vector3d Position, Vector3d Velocity) TargetAtLiftoff(CelestialBody earth, Vector3d padRadial, Vector3d heading)
    {
        ArgumentNullException.ThrowIfNull(earth);
        double radius = earth.Radius + Gemini8FlightProfile.HistoricalTargetOrbitM;
        double speed = System.Math.Sqrt(earth.GM / radius);
        double ahead = (InsertionArcDegrees + InsertionTrailDegrees) * MathUtils.DEG_TO_RAD
            - speed / radius * Gemini8FlightProfile.StageTwoCutoffSeconds;
        var up = padRadial.Normalized;
        var along = FlownAscentController.OrbitPlane(earth, up, heading, Gemini8FlightProfile.TargetInclinationDeg).Cross(up).Normalized;
        return ((up * System.Math.Cos(ahead) + along * System.Math.Sin(ahead)) * radius,
            (along * System.Math.Cos(ahead) - up * System.Math.Sin(ahead)) * speed);
    }

    /// <summary>Takes a chase whose first manoeuvres are behind it.</summary>
    public static GeminiRendezvous Resume(double liftoffEpoch, double epoch) => new(liftoffEpoch)
    {
        Phase = epoch - liftoffEpoch < PhaseAdjustSeconds + 120.0 ? GeminiChasePhase.PhaseAdjust
            : epoch - liftoffEpoch < CoellipticSeconds + 120.0 ? GeminiChasePhase.Coelliptic
            : GeminiChasePhase.TerminalPhase,
    };

    /// <summary>Flies one control step. True when a phase has just ended.</summary>
    public bool Step(Vessel gemini, Part geminiPort, Vessel agena, Part agenaPort, CelestialBody earth, double epoch)
    {
        ArgumentNullException.ThrowIfNull(gemini);
        ArgumentNullException.ThrowIfNull(agena);
        ArgumentNullException.ThrowIfNull(earth);
        double seconds = epoch - _lastEpoch;
        _lastEpoch = epoch;
        if (!(seconds > 1e-9)) seconds = Universe.DeterministicControlPeriodSeconds;
        var phase = Phase;
        IsManeuvering = false;
        SecondsToNextAction = 0.0;
        switch (Phase)
        {
            case GeminiChasePhase.PhaseAdjust or GeminiChasePhase.Coelliptic:
                FlyPhasing(gemini, agena, earth, epoch);
                break;
            case GeminiChasePhase.TerminalPhase or GeminiChasePhase.Correction:
                FlyIntercept(gemini, agena, earth, seconds, epoch);
                break;
            case GeminiChasePhase.Closing:
                if ((gemini.Position - agena.Position).Magnitude
                    <= ProximityApproach.HandoverRangeM(gemini, _intercept?.BrakingDeltaV.Magnitude ?? 10.0))
                {
                    _proximity = new ProximityApproach();
                    Phase = GeminiChasePhase.StationKeeping;
                }
                else SecondsToNextAction = System.Math.Max(1.0, (_intercept?.ArrivalTime ?? epoch) - epoch);
                break;
            default:
                TakeControl(gemini);
                TakeControl(agena);
                _proximity ??= new ProximityApproach();
                _proximity.Advance(gemini, geminiPort, agena, agenaPort, earth,
                    stationKeeping: epoch - liftoffEpoch < FinalApproachSeconds);
                if (_proximity.IsOnFinalApproach) Phase = GeminiChasePhase.FinalApproach;
                break;
        }
        return Phase != phase;
    }

    private void FlyPhasing(Vessel gemini, Vessel agena, CelestialBody earth, double epoch)
    {
        double time = liftoffEpoch + (Phase == GeminiChasePhase.PhaseAdjust ? PhaseAdjustSeconds : CoellipticSeconds);
        SecondsToNextAction = System.Math.Max(0.0, time - HalfBurnSeconds - epoch);
        if (SecondsToNextAction > 0.0) return;
        TakeControl(gemini);
        var position = gemini.CenterOfMass - earth.Position;
        var velocity = gemini.CenterOfMassVelocity - earth.Velocity;
        var (targetPosition, targetVelocity) = (agena.CenterOfMass - earth.Position, agena.CenterOfMassVelocity - earth.Velocity);
        var normal = targetPosition.Cross(targetVelocity).Normalized;
        double semiMajorAxis;
        double climb = 0.0;
        if (Phase == GeminiChasePhase.PhaseAdjust)
        {
            if (double.IsNaN(_phasingSemiMajorAxis))
                _phasingSemiMajorAxis = SolvePhasing(earth, position, velocity, targetPosition, targetVelocity, normal, epoch,
                    liftoffEpoch + CoellipticSeconds);
            semiMajorAxis = _phasingSemiMajorAxis;
            climb = velocity.Dot(position.Normalized);
        }
        else
            semiMajorAxis = OrbitalElements.FromStateVector(targetPosition, targetVelocity, earth.GM, earth.Id, epoch)
                .SemiMajorAxis - HeightUnderTargetM;
        var toGain = VelocityOn(position, normal, semiMajorAxis, climb, earth.GM) - velocity;
        Ignite(toGain.Magnitude);
        if (toGain.Magnitude > VelocityToleranceMps && !gemini.RcsPropellantDepleted)
        {
            TranslationLambertBurn.BurnToward(gemini, earth, toGain);
            return;
        }
        if (gemini.RcsPropellantDepleted) BlockReason = "rcs-propellant-depleted";
        Rest(gemini);
        Phase = Phase == GeminiChasePhase.PhaseAdjust ? GeminiChasePhase.Coelliptic : GeminiChasePhase.TerminalPhase;
    }

    private void FlyIntercept(Vessel gemini, Vessel agena, CelestialBody earth, double seconds, double epoch)
    {
        if (_intercept == null)
            _intercept = Plan(gemini, agena, earth, epoch, System.Math.Max(epoch + 600.0, liftoffEpoch + TerminalPhaseSearchSeconds),
                TerminalPhaseSearchSpanSeconds);
        if (_burn == null)
        {
            // Two-body plans age: the terminal phase is planned again from the flown states 15 minutes before it.
            double ignition = Phase == GeminiChasePhase.TerminalPhase
                ? _intercept.BurnTime - RendezvousPlanner.HalfBurnSeconds(gemini, _intercept.InitiationDeltaV.Magnitude)
                : 0.5 * (_intercept.BurnTime + _intercept.ArrivalTime);
            SecondsToNextAction = System.Math.Max(0.0, ignition - epoch);
            if (Phase == GeminiChasePhase.TerminalPhase && !_replanned && SecondsToNextAction <= ReplanSeconds)
            {
                _intercept = Plan(gemini, agena, earth, epoch, epoch + 300.0, 1_800.0);
                _replanned = true;
                return;
            }
            if (SecondsToNextAction > 0.0) return;
            var aim = RendezvousPlanner.AimPosition(Osculating(agena, earth, epoch), earth.GM, _intercept.ArrivalTime, StandoffM);
            _burn = new TranslationLambertBurn(aim, _intercept.ArrivalTime, epoch,
                (gemini.Position - earth.Position).Cross(gemini.Velocity - earth.Velocity));
        }
        TakeControl(gemini);
        _burn.Advance(gemini, earth, seconds, epoch);
        Ignite(_burn.RemainingDeltaVMps);
        if (!_burn.IsFinished) return;
        BlockReason = _burn.BlockReason;
        _burn = null;
        Rest(gemini);
        Phase = Phase == GeminiChasePhase.TerminalPhase ? GeminiChasePhase.Correction : GeminiChasePhase.Closing;
    }

    /// <summary>
    /// Orbit size that puts the spacecraft at its trailing distance when the coelliptic manoeuvre is due, from
    /// coasts with the forces of the simulation.
    /// </summary>
    private static double SolvePhasing(CelestialBody earth, Vector3d position, Vector3d velocity, Vector3d targetPosition,
        Vector3d targetVelocity, Vector3d normal, double epoch, double arrival)
    {
        var target = CoastPrediction.From(earth, targetPosition, targetVelocity, epoch)
            .RelativeTo(earth, arrival).Position;
        double climb = velocity.Dot(position.Normalized);
        double low = position.Magnitude - 60_000.0, high = targetPosition.Magnitude + 40_000.0;
        for (int i = 0; i < 24; i++)
        {
            double middle = 0.5 * (low + high);
            var chaser = CoastPrediction.From(earth, position,
                VelocityOn(position, normal, middle, climb, earth.GM), epoch).RelativeTo(earth, arrival).Position;
            double trail = System.Math.Atan2(chaser.Cross(target).Dot(normal), chaser.Dot(target)) * target.Magnitude;
            // A larger orbit is slower: it ends farther behind.
            if (trail < TrailingDistanceM) low = middle; else high = middle;
        }
        return 0.5 * (low + high);
    }

    /// <summary>Velocity at a place for an orbit of the given size in the plane of the target.</summary>
    private static Vector3d VelocityOn(Vector3d position, Vector3d normal, double semiMajorAxis, double climb, double gm)
    {
        var up = position.Normalized;
        double speedSquared = gm * (2.0 / position.Magnitude - 1.0 / semiMajorAxis);
        return up * climb + normal.Cross(up).Normalized * System.Math.Sqrt(System.Math.Max(0.0, speedSquared - climb * climb));
    }

    private static RendezvousInterceptPlan Plan(Vessel gemini, Vessel agena, CelestialBody earth, double epoch, double earliest,
        double span) =>
        RendezvousPlanner.PlanIntercept(earth.GM, Osculating(gemini, earth, epoch), Osculating(agena, earth, epoch), earliest, span,
            StandoffM);

    private void Ignite(double deltaVMps)
    {
        IsManeuvering = true;
        if (_ignited) return;
        _ignited = true;
        LastDeltaVMps = deltaVMps;
    }

    private static void TakeControl(Vessel vessel)
    {
        vessel.IsOnRails = false;
        vessel.OrbitalState = null;
    }

    private void Rest(Vessel vessel)
    {
        _ignited = false;
        vessel.TranslationCommand = Vector3d.Zero;
        vessel.PitchYawRoll = Vector3d.Zero;
    }

    private static OrbitalElements Osculating(Vessel vessel, CelestialBody earth, double epoch) =>
        OrbitalElements.FromStateVector(vessel.Position - earth.Position, vessel.Velocity - earth.Velocity, earth.GM, earth.Id, epoch);
}
