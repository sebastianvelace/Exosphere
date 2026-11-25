namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;

/// <summary>
/// Pure attitude-error controller. It never mutates orientation: it converts a desired
/// quaternion into semantic pitch/yaw/roll actuator commands in [-1,1].
/// </summary>
public static class AttitudeGuidance
{
    /// <summary>
    /// Points one body-fixed axis at a world-space target without commanding roll about that
    /// axis. This is the correct controller for engine-axis alignment: roll is unobservable to
    /// thrust and must not contaminate the pitch/yaw error.
    /// </summary>
    public static Vector3d ComputeAxisPointingCommand(
        Quaterniond current,
        Vector3d localAxis,
        Vector3d targetWorld,
        Vector3d angularVelocityWorld,
        double proportionalGain = 2.4,
        double dampingGain = 1.1,
        double rollDampingGain = 0.0)
    {
        var bodyAxis = localAxis.Normalized;
        var currentWorld = current.Rotate(bodyAxis).Normalized;
        var target = targetWorld.Normalized;
        var cross = currentWorld.Cross(target);
        double sin = cross.Magnitude;
        double dot = System.Math.Clamp(currentWorld.Dot(target), -1.0, 1.0);

        Vector3d errorWorld;
        if (sin > 1e-8)
            errorWorld = cross / sin * System.Math.Atan2(sin, dot);
        else if (dot < 0.0)
        {
            var reference = System.Math.Abs(currentWorld.Dot(Vector3d.Up)) < 0.9
                ? Vector3d.Up : Vector3d.Right;
            errorWorld = currentWorld.Cross(reference).Normalized * System.Math.PI;
        }
        else
            errorWorld = Vector3d.Zero;

        var errorLocal = current.Inverse().Rotate(errorWorld);
        var rateLocal = current.Inverse().Rotate(angularVelocityWorld);
        double rollRate = rateLocal.Dot(bodyAxis);
        rateLocal -= bodyAxis * rollRate; // the roll angle is deliberately unconstrained
        var torqueLocal = errorLocal * proportionalGain - rateLocal * dampingGain;

        // Optional roll-rate damping (the angle stays free). Needed wherever a draining liquid
        // vehicle must hold roll: propellant leaving its tanks' full radius hands its axial
        // angular momentum to the structure while the exhaust leaves near the axis (F4).
        return new Vector3d(
            System.Math.Clamp(torqueLocal.X, -1.0, 1.0),
            System.Math.Clamp(torqueLocal.Z, -1.0, 1.0),
            System.Math.Clamp(-rollRate * rollDampingGain, -1.0, 1.0));
    }

    /// <summary>
    /// Points a body axis at a target on a time-optimal rotation: the wanted rate toward the
    /// target is the stopping-curve rate √(2 κ A θ) of the remaining angle θ (A the authority
    /// about the rotation axis, κ the share of it the turn may plan on), capped at
    /// <paramref name="maximumRateRadPerS"/> and linear within one rate-gain time of the target;
    /// the command asks for the angular acceleration that closes the rate error, as a fraction
    /// of each axis's authority. The turn therefore arrives with its rate removed instead of
    /// coasting past the target. Roll is left free, with optional rate damping.
    /// </summary>
    /// <param name="authorityBody">Angular acceleration (rad/s²) of a full command about body X, Y (roll) and Z: the scale the command is a fraction of.</param>
    /// <param name="planningAuthorityBody">Angular acceleration (rad/s²) the turn may count on to stop, e.g. the thrust-vector envelope alone when the flaps fade through the turn.</param>
    public static Vector3d ComputeTimeOptimalAxisPointingCommand(
        Quaterniond current,
        Vector3d localAxis,
        Vector3d targetWorld,
        Vector3d angularVelocityWorld,
        Vector3d authorityBody,
        Vector3d planningAuthorityBody,
        double plannedAuthorityFraction,
        double maximumRateRadPerS,
        double rateGainPerSecond,
        double rollDampingGain = 0.0)
    {
        var bodyAxis = localAxis.Normalized;
        var currentWorld = current.Rotate(bodyAxis).Normalized;
        var target = targetWorld.Normalized;
        var cross = currentWorld.Cross(target);
        double sin = cross.Magnitude;
        double angle = System.Math.Atan2(sin, System.Math.Clamp(currentWorld.Dot(target), -1.0, 1.0));
        var turnAxisWorld = sin > 1e-8 ? cross / sin : Vector3d.Zero;
        var turnAxisLocal = current.Inverse().Rotate(turnAxisWorld);
        // Authority about the rotation axis: the weaker of the two transverse axes it mixes.
        double authority = System.Math.Max(1e-6, System.Math.Abs(turnAxisLocal.X) * planningAuthorityBody.X
            + System.Math.Abs(turnAxisLocal.Z) * planningAuthorityBody.Z);
        double wantedRate = System.Math.Min(maximumRateRadPerS, System.Math.Min(
            System.Math.Sqrt(2.0 * plannedAuthorityFraction * authority * angle),
            0.5 * rateGainPerSecond * angle));
        var rateLocal = current.Inverse().Rotate(angularVelocityWorld);
        double rollRate = rateLocal.Dot(bodyAxis);
        rateLocal -= bodyAxis * rollRate;
        var wantedAcceleration = (turnAxisLocal * wantedRate - rateLocal) * rateGainPerSecond;
        return new Vector3d(
            System.Math.Clamp(wantedAcceleration.X / System.Math.Max(1e-6, authorityBody.X), -1.0, 1.0),
            System.Math.Clamp(wantedAcceleration.Z / System.Math.Max(1e-6, authorityBody.Z), -1.0, 1.0),
            System.Math.Clamp(-rollRate * rollDampingGain, -1.0, 1.0));
    }

    /// <summary>
    /// Damping gain giving the pointing loop a chosen damping ratio on a vehicle whose full
    /// command yields <paramref name="angularAuthorityRadPerS2"/>. Linearised, the loop has
    /// ω_n² = a·Kp and 2ζω_n = a·Kd, so Kd = 2ζ√(Kp/a). Gains tuned for a high-authority
    /// booster leave a low-authority upper stage (S-IVB: ~0.09 rad/s²) at ζ ≈ 0.1, where a
    /// staging transient can grow into a saturated tumble.
    /// </summary>
    public static double DampingGainFor(double proportionalGain, double angularAuthorityRadPerS2,
        double dampingRatio = 0.8)
    {
        if (!(angularAuthorityRadPerS2 > 0.0) || !(proportionalGain > 0.0))
            throw new ArgumentOutOfRangeException(nameof(angularAuthorityRadPerS2));
        return 2.0 * dampingRatio * System.Math.Sqrt(proportionalGain / angularAuthorityRadPerS2);
    }

    /// <summary>
    /// Unit aim for a pitch program: <paramref name="elevationRad"/> above the local
    /// horizon, in the plane of <paramref name="localUp"/> and <paramref name="downrange"/>.
    /// Downrange is re-orthonormalized so geodetic vertical and a geodetic-horizon
    /// heading cannot mix into a below-horizon aim.
    /// </summary>
    public static Vector3d AimFromElevation(
        Vector3d localUp,
        Vector3d downrange,
        double elevationRad)
    {
        var up = localUp.Normalized;
        var horizon = downrange - up * downrange.Dot(up);
        if (horizon.MagnitudeSquared < 1e-16)
            return up;
        return (horizon.Normalized * System.Math.Cos(elevationRad)
            + up * System.Math.Sin(elevationRad)).Normalized;
    }

    /// <summary>
    /// Smooths a changing unit-direction command with a time-constant response. This is used
    /// for atmospheric entry references, where the measured velocity/corridor direction may
    /// move between physics samples but the vehicle cannot rotate instantaneously. It changes
    /// only the commanded reference; it never changes the physical angular state.
    /// </summary>
    public static Vector3d SmoothDirection(
        Vector3d current,
        Vector3d target,
        double deltaSeconds,
        double timeConstantSeconds)
    {
        var desired = target.Normalized;
        if (desired.MagnitudeSquared < 1e-12)
            return current.Normalized;

        var previous = current.Normalized;
        if (previous.MagnitudeSquared < 1e-12 || deltaSeconds <= 0.0
            || timeConstantSeconds <= 1e-6)
            return desired;

        double blend = 1.0 - System.Math.Exp(-deltaSeconds / timeConstantSeconds);
        blend = System.Math.Clamp(blend, 0.0, 1.0);
        var blended = previous.Lerp(desired, blend);
        return blended.MagnitudeSquared < 1e-12 ? desired : blended.Normalized;
    }

    /// <summary>
    /// Moves an attitude reference toward a new target at a bounded angular rate. The
    /// returned quaternion is only a command reference; the vessel still has to reach it
    /// through its physical actuators. This prevents a lift-side change from demanding an
    /// instantaneous roll reversal at atmospheric interface.
    /// </summary>
    public static Quaterniond SlewQuaternion(
        Quaterniond current,
        Quaterniond target,
        double deltaSeconds,
        double maximumRateRadPerSecond)
    {
        if (deltaSeconds <= 0.0 || maximumRateRadPerSecond <= 0.0)
            return current;

        double angle = ErrorAngleRadians(current, target);
        if (angle < 1e-9)
            return target.Normalize();

        double fraction = System.Math.Clamp(
            maximumRateRadPerSecond * deltaSeconds / angle, 0.0, 1.0);
        return current.Slerp(target, fraction);
    }

    /// <summary>
    /// Factor that keeps an attitude loop tuned with gimbals of <paramref name="tunedRangeDeg"/>
    /// unchanged on engines with a different range. Controllers command a fraction of the
    /// actuator authority, and the thrust-vector moment at full deflection grows as
    /// sin(range), so the same gains on a wider gimbal ask for proportionally larger, slower
    /// deflections at the same slew rate. One when no tuning range is declared, or when the
    /// engines do not gimbal.
    /// </summary>
    public static double GimbalGainScale(Exosphere.Simulation.Parts.Part engines, double tunedRangeDeg)
    {
        ArgumentNullException.ThrowIfNull(engines);
        if (!(tunedRangeDeg > 0.0)) return 1.0;
        double range = engines.Definition.GimbalRange;
        foreach (var model in engines.Definition.ResolvedEngineModels.Values)
            range = System.Math.Max(range, model.GimbalRangeDeg);
        if (!(range > 0.0)) return 1.0;
        return System.Math.Sin(tunedRangeDeg * MathUtils.DEG_TO_RAD) / System.Math.Sin(range * MathUtils.DEG_TO_RAD);
    }

    public static Vector3d ComputeCommand(
        Quaterniond current,
        Quaterniond desired,
        Vector3d angularVelocityWorld,
        double proportionalGain = 2.4,
        double dampingGain = 1.1,
        bool allowRoll = true)
    {
        var q = (desired * current.Inverse()).Normalize();
        if (q.W < 0.0)
            q = new Quaterniond(-q.W, -q.X, -q.Y, -q.Z);

        double w = System.Math.Clamp(q.W, -1.0, 1.0);
        double angle = 2.0 * System.Math.Acos(w);
        double sinHalf = System.Math.Sqrt(System.Math.Max(0.0, 1.0 - w * w));

        Vector3d errorLocal = Vector3d.Zero;
        if (angle > 1e-6 && sinHalf > 1e-8)
        {
            var axisWorld = new Vector3d(q.X, q.Y, q.Z) / sinHalf;
            errorLocal = current.Inverse().Rotate(axisWorld) * angle;
        }

        Vector3d rateLocal = current.Inverse().Rotate(angularVelocityWorld);
        Vector3d torqueLocal = errorLocal * proportionalGain - rateLocal * dampingGain;

        // Vehicle long axis is local +Y: local X=pitch, local Z=yaw, local Y=roll.
        return new Vector3d(
            System.Math.Clamp(torqueLocal.X, -1.0, 1.0),
            System.Math.Clamp(torqueLocal.Z, -1.0, 1.0),
            allowRoll ? System.Math.Clamp(torqueLocal.Y, -1.0, 1.0) : 0.0);
    }

    public static double ErrorAngleRadians(Quaterniond current, Quaterniond desired)
    {
        var q = (desired * current.Inverse()).Normalize();
        return 2.0 * System.Math.Acos(System.Math.Clamp(System.Math.Abs(q.W), 0.0, 1.0));
    }
}
