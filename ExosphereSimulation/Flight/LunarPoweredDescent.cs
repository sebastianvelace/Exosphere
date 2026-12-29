namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;
using Exosphere.Simulation.Parts;

public enum LunarPoweredDescentStatus { DescentOrbitInsertion, Coasting, Aligning, Braking, Approach, Terminal, Landed, Blocked }

/// <summary>
/// Apollo 11's descent from lunar orbit to touchdown, on the profile and the guidance law of
/// NASA TN D-6846 (Bennett 1972). Descent orbit insertion (DOI) lowers the perilune to
/// <see cref="DescentOrbitPeriluneAltitudeM"/>: 15 s of trim at 10 % thrust, then 40 %. Powered
/// descent initiation (PDI) at that perilune is another trim, <see cref="TrimSeconds"/> long, and
/// the fixed throttle position. Quadratic guidance then flies two targets in sequence, relative to
/// a landing site on the ground, given or fixed at PDI: braking (P63) to high gate and approach (P64) to low
/// gate. At <see cref="LandingPhaseAltitudeM"/> the landing phase takes over as the crew did (P66):
/// a constant rate of descent to contact. The engine cannot run between 60 % and full thrust, so
/// braking demands more than it has until the demand falls into its range (throttle recovery), and
/// only the thrust direction steers until then. Only throttle and attitude commands are written.
/// </summary>
public sealed class LunarPoweredDescent
{
    private const double FootM = 0.3048;
    private const double NauticalMileM = 1_852.0;
    /// <summary>The descent engine's design thrust, 10,500 lbf: the 100 % of the report's figures.</summary>
    private const double DesignThrustN = 10_500.0 * 4.4482216152605;

    /// <summary>Descent-orbit perilune: 50,000 ft.</summary>
    public const double DescentOrbitPeriluneAltitudeM = 50_000.0 * FootM;
    /// <summary>Trim at minimum throttle while the gimbal finds the centre of mass, before 40 % thrust.</summary>
    public const double DescentOrbitInsertionTrimSeconds = 15.0;
    public const double DescentOrbitInsertionThrustN = 0.40 * DesignThrustN;
    /// <summary>Trim at minimum throttle after PDI, before the fixed throttle position.</summary>
    public const double TrimSeconds = 26.0;
    /// <summary>Guidance demand below which the engine leaves the fixed throttle position: 57 %.</summary>
    public const double ThrottleRecoveryThrustN = 0.57 * DesignThrustN;
    /// <summary>Time-to-go to the braking target at which the approach target replaces it (high gate).</summary>
    public const double HighGateTimeToGoSeconds = 60.0;
    /// <summary>Where the crew took over on rate-of-descent control (P66): 410 ft.</summary>
    public const double LandingPhaseAltitudeM = 410.0 * FootM;
    /// <summary>
    /// Rate of descent of the landing phase: 3 ft/s, the automatic descent's, and the mean of the
    /// 138 s that the flown one took from 410 ft.
    /// </summary>
    public const double LandingDescentRateMps = 3.0 * FootM;
    /// <summary>Ground distance from PDI to the landing site (published as about 260 n mi).</summary>
    public const double PoweredDescentRangeM = 256.9 * NauticalMileM;
    /// <summary>From PDI to contact: 756 s (TN D-6846 table I).</summary>
    public const double PoweredDescentSeconds = 756.0;
    /// <summary>The coast to the powered descent drifts free until this long before it (s).</summary>
    public const double PoweredDescentAttitudeLeadSeconds = 900.0;

    /// <summary>
    /// State the quadratic guidance reaches at zero time-to-go, in the vertical and downrange axes
    /// at the landing site. Each phase ends before that, where the profile's gate is.
    /// </summary>
    private readonly record struct GuidanceTarget(
        double AltitudeM, double DownrangeM,
        double ClimbRateMps, double DownrangeSpeedMps,
        double VerticalAccelerationMps2, double DownrangeAccelerationMps2,
        double DownrangeJerkMps3, double NominalSeconds);

    // Calibrated so the flown descent passes the events of TN D-6846 table I; see
    // data/provenance/apollo11_powered_descent_2026.json.
    private static readonly GuidanceTarget BrakingTarget = new(
        -464.5, -2_782.3, -48.59, 34.51, -0.14283, -1.8761, 2.7941e-3, 560.0);
    private static readonly GuidanceTarget ApproachTarget = new(
        32.97, 64.71, -1.680, 8.394, -0.08929, 0.35986, 0.015555, 170.0);

    private const double AlignmentToleranceRad = 10.0 * MathUtils.DEG_TO_RAD;
    private const double AlignmentLeadSeconds = 180.0;
    /// <summary>Time-to-go at which the approach target is as good as reached.</summary>
    private const double MinimumApproachTimeToGoSeconds = 10.0;
    private const double MaximumTerminalTilt = 0.3;
    /// <summary>
    /// The landing phase eases out the approach's remaining sink and forward speed over this time, so
    /// taking over never asks for more than the engine's throttleable range.
    /// </summary>
    private const double LandingRateTimeConstantSeconds = 3.0;

    private readonly double _maximumBurnSeconds;
    private double _burnSeconds;
    private bool _descentOrbitInserted;
    private double _insertionBurnSeconds;
    private bool _fixedThrottle = true;
    private readonly bool _siteGiven;
    private readonly double _insertionTime = double.NegativeInfinity;
    // Body-fixed ground points: the landing site and where the approach to it began.
    private (double Latitude, double Longitude) _site;
    private (double Latitude, double Longitude) _approachOrigin;

    public LunarPoweredDescentStatus Status { get; private set; } = LunarPoweredDescentStatus.DescentOrbitInsertion;
    public string? BlockReason { get; private set; }
    public double BurnSeconds => _burnSeconds;
    public double TimeToGoSeconds { get; private set; } = double.NaN;
    public double AltitudeM { get; private set; } = double.NaN;

    /// <summary>Surface speed (m/s) when the descent engine was cut at contact.</summary>
    public double TouchdownSpeedMps { get; private set; } = double.NaN;

    public bool IsFinished => Status is LunarPoweredDescentStatus.Landed or LunarPoweredDescentStatus.Blocked;

    public LunarPoweredDescent(double maximumBurnSeconds = 900.0)
    {
        if (!double.IsFinite(maximumBurnSeconds) || maximumBurnSeconds <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(maximumBurnSeconds));
        _maximumBurnSeconds = maximumBurnSeconds;
    }

    /// <summary>
    /// A descent to a given site: PDI comes <see cref="PoweredDescentRangeM"/> before it, and DOI
    /// waits for <paramref name="insertionTime"/> in its attitude.
    /// </summary>
    /// <param name="insertionTime">Epoch of the DOI, from <see cref="SecondsToDescentOrbitInsertion"/>.</param>
    public LunarPoweredDescent(double latitudeDeg, double longitudeDeg, double insertionTime,
        double maximumBurnSeconds = 900.0) : this(maximumBurnSeconds)
    {
        _siteGiven = true;
        _site = (latitudeDeg, longitudeDeg);
        _insertionTime = insertionTime;
    }

    /// <summary>
    /// The descent of a vessel that is in its descent orbit already: to the site if that orbit was
    /// aimed at it, otherwise to the ground ahead of its perilune.
    /// </summary>
    public static LunarPoweredDescent Resume(Vessel vessel, CelestialBody moon, double latitudeDeg,
        double longitudeDeg, double epoch)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(moon);
        var toSite = new LunarPoweredDescent(latitudeDeg, longitudeDeg, double.NegativeInfinity);
        var (relative, velocity) = (vessel.Position - moon.Position, vessel.Velocity - moon.Velocity);
        double early = PeriapsisCaptureBurn.TimeToPeriapsis(relative, velocity, moon.GM)
            - toSite.SecondsToPoweredDescent(relative, velocity, moon, epoch);
        return System.Math.Abs(early) <= AlignmentLeadSeconds ? toSite : new LunarPoweredDescent();
    }

    /// <summary>
    /// Coast (s) until the DOI whose perilune, half a revolution later, lies
    /// <see cref="PoweredDescentRangeM"/> before the site.
    /// </summary>
    public static double SecondsToDescentOrbitInsertion(Vessel vessel, CelestialBody moon,
        double latitudeDeg, double longitudeDeg, double epoch)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(moon);
        var position = vessel.CenterOfMass - moon.Position;
        var velocity = vessel.CenterOfMassVelocity - moon.Velocity;
        var orbit = OrbitalElements.FromStateVector(position, velocity, moon.GM, moon.Id, epoch);
        double motion = System.Math.Sqrt(moon.GM / System.Math.Pow(orbit.SemiMajorAxis, 3.0));
        var coast = CoastPrediction.From(moon, position, velocity, epoch);
        double wait = 0.0;
        for (int iteration = 0; iteration < 8; iteration++)
        {
            var (at, moving) = coast.RelativeTo(moon, epoch + wait);
            double axis = 0.5 * (at.Magnitude + moon.Radius + DescentOrbitPeriluneAltitudeM);
            double perilune = epoch + wait + System.Math.PI * System.Math.Sqrt(axis * axis * axis / moon.GM);
            var site = moon.GetSurfacePositionAtTime(latitudeDeg, longitudeDeg, perilune) - moon.Position;
            double early = AngleAhead(at, moving, site) - System.Math.PI - PoweredDescentRangeM / moon.Radius;
            // The first pass looks for the next opportunity; the others refine that one.
            early = iteration == 0 ? early < 0.0 ? early + 2.0 * System.Math.PI : early
                : System.Math.IEEERemainder(early, 2.0 * System.Math.PI);
            wait += early / motion;
            if (System.Math.Abs(early) < 1e-5) break;
        }
        return wait;
    }

    /// <summary>Angle (rad, 0 to 2π) from <paramref name="position"/> to a direction, along the motion.</summary>
    internal static double AngleAhead(Vector3d position, Vector3d velocity, Vector3d direction)
    {
        var up = position.Normalized;
        var ahead = position.Cross(velocity).Cross(position).Normalized;
        double angle = System.Math.Atan2(direction.Dot(ahead), direction.Dot(up));
        return angle < 0.0 ? angle + 2.0 * System.Math.PI : angle;
    }

    /// <summary>Call before each committed physics step.</summary>
    public void Advance(Vessel vessel, CelestialBody moon, double deltaSeconds, double epoch)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(moon);
        if (!double.IsFinite(deltaSeconds) || deltaSeconds <= 0.0 || !double.IsFinite(epoch))
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        if (IsFinished)
        {
            vessel.Throttle = 0.0;
            return;
        }
        if (vessel.IsDestroyed || vessel.StructuralControlLost)
        {
            Block(vessel, "vessel-unavailable");
            return;
        }

        var relative = vessel.Position - moon.Position;
        var up = relative.Normalized;
        var surfaceVelocity = vessel.GetSurfaceVelocity(moon);
        AltitudeM = vessel.GetAltitude(moon);
        if (vessel.IsSurfaceSettled
            || Status is LunarPoweredDescentStatus.Terminal && AltitudeM <= 0.05)
        {
            // Contact: the crew shut the descent engine down on the probe contact light.
            TouchdownSpeedMps = surfaceVelocity.Magnitude;
            vessel.Throttle = 0.0;
            vessel.PitchYawRoll = Vector3d.Zero;
            Status = LunarPoweredDescentStatus.Landed;
            return;
        }

        double maximumThrust = vessel.GetMaximumThrust(moon);
        if (!double.IsFinite(maximumThrust) || maximumThrust <= 0.0)
        {
            Block(vessel, "no-available-thrust");
            return;
        }
        var engine = vessel.Parts.ActiveEngineList.First();
        if (!_descentOrbitInserted
            && FlyDescentOrbitInsertion(vessel, engine, moon, relative, maximumThrust, deltaSeconds, epoch)) return;

        if (Status is LunarPoweredDescentStatus.Coasting or LunarPoweredDescentStatus.Aligning)
            FixApproach(moon, vessel.Position, up, surfaceVelocity, epoch);
        Vector3d thrustAcceleration = Vector3d.Zero;
        if (Status != LunarPoweredDescentStatus.Terminal)
        {
            var target = Status == LunarPoweredDescentStatus.Approach ? ApproachTarget : BrakingTarget;
            thrustAcceleration = QuadraticAcceleration(vessel, moon, surfaceVelocity, target, deltaSeconds, epoch);
            if (Status == LunarPoweredDescentStatus.Braking && TimeToGoSeconds <= HighGateTimeToGoSeconds)
            {
                Status = LunarPoweredDescentStatus.Approach;
                TimeToGoSeconds = double.NaN;
                thrustAcceleration = QuadraticAcceleration(vessel, moon, surfaceVelocity, ApproachTarget, deltaSeconds, epoch);
            }
            else if (Status == LunarPoweredDescentStatus.Approach
                && (AltitudeM <= LandingPhaseAltitudeM || TimeToGoSeconds <= MinimumApproachTimeToGoSeconds))
                Status = LunarPoweredDescentStatus.Terminal;
        }
        if (Status == LunarPoweredDescentStatus.Terminal)
            thrustAcceleration = TerminalAcceleration(up, surfaceVelocity, moon.GM / relative.MagnitudeSquared);
        var thrustDirection = thrustAcceleration.Normalized;
        vessel.SASEnabled = false;
        vessel.PitchYawRoll = AttitudeGuidance.ComputeAxisPointingCommand(
            vessel.Orientation, Vector3d.Up, thrustDirection, vessel.AngularVelocity,
            proportionalGain: 2.3,
            dampingGain: AttitudeGuidance.DampingGainFor(2.3, vessel.GetPitchYawAngularAuthority(moon)));
        double alignment = vessel.Orientation.Rotate(Vector3d.Up).Normalized.Dot(thrustDirection);

        if (Status is LunarPoweredDescentStatus.Coasting or LunarPoweredDescentStatus.Aligning)
        {
            double untilIgnition = SecondsToPoweredDescent(relative, vessel.Velocity - moon.Velocity, moon, epoch);
            vessel.Throttle = 0.0;
            if (untilIgnition > PoweredDescentAttitudeLeadSeconds) vessel.PitchYawRoll = Vector3d.Zero;
            if (double.IsFinite(untilIgnition) && untilIgnition > AlignmentLeadSeconds)
            {
                Status = LunarPoweredDescentStatus.Coasting;
                return;
            }
            Status = LunarPoweredDescentStatus.Aligning;
            // PDI once the descent engine points along the guidance vector.
            if (double.IsFinite(untilIgnition) && untilIgnition > System.Math.Max(deltaSeconds, 1.0)
                || alignment < System.Math.Cos(AlignmentToleranceRad))
                return;
            Status = LunarPoweredDescentStatus.Braking;
        }

        _burnSeconds += deltaSeconds;
        if (_burnSeconds > _maximumBurnSeconds)
        {
            Block(vessel, "burn-duration-envelope-exceeded");
            return;
        }
        vessel.Throttle = ThrottleFor(engine, thrustAcceleration.Magnitude * vessel.TotalMass, maximumThrust, alignment);
    }

    /// <summary>
    /// Engine setting for a demanded thrust: trim, then the fixed throttle position until the demand
    /// falls to <see cref="ThrottleRecoveryThrustN"/>, then the demand itself inside the engine's
    /// throttleable range. A demand above that range takes the engine back to full thrust.
    /// </summary>
    private double ThrottleFor(Part engine, double demandN, double maximumThrust, double alignment)
    {
        double minimum = engine.Definition.MinThrottle;
        double throttleable = engine.Definition.ResolvedEngineModel?.ThrottleableMaximum ?? 1.0;
        if (Status == LunarPoweredDescentStatus.Braking && _burnSeconds <= TrimSeconds) return minimum;
        _fixedThrottle = _fixedThrottle
            ? demandN >= ThrottleRecoveryThrustN
            : demandN > throttleable * maximumThrust;
        if (_fixedThrottle) return 1.0;
        // Thrust off-axis is wasted: scale the demand by the pointing cosine.
        return System.Math.Clamp(demandN / maximumThrust * System.Math.Max(0.0, alignment), minimum, throttleable);
    }

    /// <summary>
    /// Retrograde DOI burn until the perilune reaches the descent-orbit altitude; true while
    /// it still owns the vehicle.
    /// </summary>
    private bool FlyDescentOrbitInsertion(Vessel vessel, Part engine, CelestialBody moon, Vector3d relative,
        double maximumThrust, double deltaSeconds, double epoch)
    {
        var velocity = vessel.Velocity - moon.Velocity;
        var retrograde = -velocity.Normalized;
        // Cut early by what the engine still gives while it shuts down.
        double tail = 0.5 * vessel.Throttle * vessel.Throttle * engine.Definition.EngineShutdownSeconds
            * maximumThrust / vessel.TotalMass;
        var orbit = OrbitalElements.FromStateVector(relative, velocity + retrograde * tail, moon.GM, moon.Id, epoch);
        // A descent resumed after DOI finds the perilune already there, give or take the cutoff.
        double tolerance = _insertionBurnSeconds > 0.0 ? 0.0 : 500.0;
        if (orbit.Periapsis - moon.Radius <= DescentOrbitPeriluneAltitudeM + tolerance)
        {
            _descentOrbitInserted = true;
            vessel.Throttle = 0.0;
            Status = LunarPoweredDescentStatus.Coasting;
            return false;
        }
        Status = LunarPoweredDescentStatus.DescentOrbitInsertion;
        vessel.SASEnabled = false;
        vessel.PitchYawRoll = AttitudeGuidance.ComputeAxisPointingCommand(
            vessel.Orientation, Vector3d.Up, retrograde, vessel.AngularVelocity,
            proportionalGain: 2.3,
            dampingGain: AttitudeGuidance.DampingGainFor(2.3, vessel.GetPitchYawAngularAuthority(moon)));
        bool aligned = epoch >= _insertionTime && vessel.Orientation.Rotate(Vector3d.Up).Normalized.Dot(retrograde)
            >= System.Math.Cos(AlignmentToleranceRad);
        if (aligned) _insertionBurnSeconds += deltaSeconds;
        vessel.Throttle = !aligned ? 0.0
            : _insertionBurnSeconds <= DescentOrbitInsertionTrimSeconds ? engine.Definition.MinThrottle
            : DescentOrbitInsertionThrustN / maximumThrust;
        return true;
    }

    /// <summary>Time to PDI (s): at the perilune or, with a site, <see cref="PoweredDescentRangeM"/> before it.</summary>
    public double SecondsToPoweredDescent(Vector3d relative, Vector3d velocity, CelestialBody moon, double epoch)
    {
        ArgumentNullException.ThrowIfNull(moon);
        if (!_siteGiven) return PeriapsisCaptureBurn.TimeToPeriapsis(relative, velocity, moon.GM);
        var site = moon.GetSurfacePositionAtTime(_site.Latitude, _site.Longitude, epoch) - moon.Position;
        return (AngleAhead(relative, velocity, site) - PoweredDescentRangeM / moon.Radius)
            * relative.MagnitudeSquared / relative.Cross(velocity).Magnitude;
    }

    /// <summary>
    /// Where the approach begins and, without a given site, a site
    /// <see cref="PoweredDescentRangeM"/> ahead of the vehicle.
    /// </summary>
    private void FixApproach(CelestialBody moon, Vector3d position, Vector3d up, Vector3d surfaceVelocity, double epoch)
    {
        moon.GetGeodeticCoordinatesAtTime(position, epoch, out _approachOrigin.Latitude, out _approachOrigin.Longitude, out _);
        if (_siteGiven) return;
        var ahead = (surfaceVelocity - up * surfaceVelocity.Dot(up)).Normalized;
        double angle = PoweredDescentRangeM / moon.Radius;
        var site = moon.Position + (up * System.Math.Cos(angle) + ahead * System.Math.Sin(angle)) * moon.Radius;
        moon.GetGeodeticCoordinatesAtTime(site, epoch, out _site.Latitude, out _site.Longitude, out _);
    }

    /// <summary>
    /// Thrust acceleration of the Apollo quadratic guidance law (MSC Internal Note 68-FM-78, TN D-6846):
    /// the acceleration is a quadratic in time that meets the target's position, velocity and
    /// acceleration, and its downrange jerk, at zero time-to-go. The jerk makes the time-to-go T the
    /// root of a cubic in the downrange axis; then
    /// a = a_t + 12 (r_t − r)/T² − 6 (v_t + v)/T, of which the engine gives all but gravity.
    /// </summary>
    private Vector3d QuadraticAcceleration(Vessel vessel, CelestialBody moon, Vector3d surfaceVelocity,
        in GuidanceTarget target, double deltaSeconds, double epoch)
    {
        var site = moon.GetSurfacePositionAtTime(_site.Latitude, _site.Longitude, epoch);
        var up = (site - moon.Position).Normalized;
        var downrange = site - moon.GetSurfacePositionAtTime(_approachOrigin.Latitude, _approachOrigin.Longitude, epoch);
        downrange = (downrange - up * downrange.Dot(up)).Normalized;
        var offset = vessel.Position - site;

        TimeToGoSeconds = TimeToGo(
            target.DownrangeM - offset.Dot(downrange), surfaceVelocity.Dot(downrange), target,
            double.IsFinite(TimeToGoSeconds) ? TimeToGoSeconds - deltaSeconds : target.NominalSeconds);
        var position = up * target.AltitudeM + downrange * target.DownrangeM;
        var velocity = up * target.ClimbRateMps + downrange * target.DownrangeSpeedMps;
        var acceleration = up * target.VerticalAccelerationMps2 + downrange * target.DownrangeAccelerationMps2;
        return acceleration
            + (position - offset) * (12.0 / (TimeToGoSeconds * TimeToGoSeconds))
            - (velocity + surfaceVelocity) * (6.0 / TimeToGoSeconds)
            - moon.GetGravityAt(vessel.Position);
    }

    /// <summary>
    /// Newton's root of j T³ + 6 a T² + (18 v_t + 6 v) T + 24 (r_t − r) = 0 for T = −(time-to-go), from the
    /// running estimate, which stands when the iteration leaves the descent's branch.
    /// </summary>
    private static double TimeToGo(double distance, double speed, in GuidanceTarget target, double estimate)
    {
        double j = target.DownrangeJerkMps3, a = target.DownrangeAccelerationMps2;
        double b = 18.0 * target.DownrangeSpeedMps + 6.0 * speed;
        double t = -estimate;
        for (int i = 0; i < 20; i++)
        {
            double step = (((j * t + 6.0 * a) * t + b) * t + 24.0 * distance) / ((3.0 * j * t + 12.0 * a) * t + b);
            t -= step;
            if (System.Math.Abs(step) < 1e-6) break;
        }
        return double.IsFinite(t) && t < 0.0 ? -t : System.Math.Max(1.0, estimate);
    }

    /// <summary>
    /// Landing phase: <see cref="LandingDescentRateMps"/> down while the residual horizontal speed
    /// is nulled, tilt-limited so the vertical channel always keeps authority.
    /// </summary>
    private Vector3d TerminalAcceleration(Vector3d up, Vector3d surfaceVelocity, double gravity)
    {
        TimeToGoSeconds = 0.0;
        double verticalSpeed = surfaceVelocity.Dot(up);
        double vertical = System.Math.Max(0.1 * gravity, gravity + (-LandingDescentRateMps - verticalSpeed) / LandingRateTimeConstantSeconds);
        var horizontal = -(surfaceVelocity - up * verticalSpeed) / LandingRateTimeConstantSeconds;
        double limit = MaximumTerminalTilt * vertical;
        if (horizontal.Magnitude > limit) horizontal = horizontal.Normalized * limit;
        return up * vertical + horizontal;
    }

    private void Block(Vessel vessel, string reason)
    {
        vessel.Throttle = 0.0;
        vessel.PitchYawRoll = Vector3d.Zero;
        Status = LunarPoweredDescentStatus.Blocked;
        BlockReason = reason;
    }
}
