namespace Exosphere.Simulation.Navigation;

using Exosphere.Simulation.Math;

/// <summary>A liftoff time and the parking-orbit plane that contains the Moon at arrival.</summary>
/// <param name="LiftoffTime">Simulation time (s) of liftoff.</param>
/// <param name="AzimuthDegrees">Inertial launch azimuth at the pad, clockwise from north.</param>
/// <param name="PlaneNormal">Unit angular-momentum direction of the target parking orbit.</param>
public readonly record struct LunarLaunchWindowSolution(
    double LiftoffTime, double AzimuthDegrees, Vector3d PlaneNormal);

/// <summary>
/// Apollo-style lunar launch window. A coplanar translunar injection needs a parking orbit
/// whose plane contains the Moon's position at arrival. At liftoff that plane must also
/// contain the pad, so it is fixed by the pad and the Moon directions; Earth's rotation then
/// sweeps the required azimuth through the day and the window is open while it stays inside
/// the range-safety limits (Apollo: 72°–108°). Searches forward from the earliest liftoff.
/// The Earth's oblateness turns a parking orbit's plane by some 0.3° an hour, so the plane flown
/// at launch is the one that will contain the Moon's arrival after the parking coast.
/// </summary>
public static class LunarLaunchWindow
{
    /// <summary>
    /// How far ahead of the Moon, in time along its orbit, a transfer to a low far-side perilune aims:
    /// the Moon pulls the approaching craft back over some 10 000 km, so the plane of a coplanar
    /// injection holds the place the Moon reaches this much after the arrival (s). Estimated from the
    /// arrival that a free injection of Apollo 8 finds by itself.
    /// </summary>
    public const double FarSideAimLeadSeconds = 2.6 * 3_600.0;

    public static LunarLaunchWindowSolution? FindNext(
        CelestialBody earth,
        OrbitalElements moonEphemeris,
        LaunchSite site,
        double earliestLiftoffTime,
        double liftoffToArrivalSeconds,
        double minimumAzimuthDegrees,
        double maximumAzimuthDegrees,
        double searchSpanSeconds = 86_400.0,
        double stepSeconds = 30.0,
        double parkingCoastSeconds = 0.0,
        double parkingAltitudeM = 0.0,
        double aimLeadSeconds = 0.0)
    {
        ArgumentNullException.ThrowIfNull(earth);
        ArgumentNullException.ThrowIfNull(moonEphemeris);
        ArgumentNullException.ThrowIfNull(site);
        if (!double.IsFinite(earliestLiftoffTime) || !(liftoffToArrivalSeconds > 0.0)
            || !(stepSeconds > 0.0) || !(searchSpanSeconds > 0.0)
            || !(minimumAzimuthDegrees < maximumAzimuthDegrees))
            throw new ArgumentOutOfRangeException(nameof(liftoffToArrivalSeconds));

        for (double t = earliestLiftoffTime; t <= earliestLiftoffTime + searchSpanSeconds; t += stepSeconds)
        {
            var solution = Evaluate(earth, moonEphemeris, site, t, liftoffToArrivalSeconds,
                parkingCoastSeconds, parkingAltitudeM, aimLeadSeconds);
            if (solution is { } s
                && s.AzimuthDegrees >= minimumAzimuthDegrees
                && s.AzimuthDegrees <= maximumAzimuthDegrees)
                return s;
        }
        return null;
    }

    /// <summary>
    /// Plane through the pad and the Moon's arrival position for a liftoff at
    /// <paramref name="liftoffTime"/>, oriented so the vehicle departs eastward.
    /// </summary>
    /// <param name="parkingCoastSeconds">Time spent in the parking orbit before the injection (s).</param>
    /// <param name="parkingAltitudeM">Altitude of that circular orbit (m).</param>
    /// <param name="aimLeadSeconds">Aim at the Moon this much later (<see cref="FarSideAimLeadSeconds"/>).</param>
    public static LunarLaunchWindowSolution? Evaluate(
        CelestialBody earth,
        OrbitalElements moonEphemeris,
        LaunchSite site,
        double liftoffTime,
        double liftoffToArrivalSeconds,
        double parkingCoastSeconds = 0.0,
        double parkingAltitudeM = 0.0,
        double aimLeadSeconds = 0.0)
    {
        var pad = (site.GetPosition(earth, liftoffTime) - earth.Position).Normalized;
        var (moonPosition, _) = moonEphemeris.GetStateAtTime(
            liftoffTime + liftoffToArrivalSeconds + aimLeadSeconds, earth.GM);
        var frame = site.GetLocalFrame(earth, liftoffTime);

        Vector3d? PlaneThrough(Vector3d direction)
        {
            var normal = pad.Cross(direction);
            if (normal.MagnitudeSquared < 1e-12) return null;
            normal = normal.Normalized;
            return normal.Cross(pad).Dot(frame.East) < 0.0 ? -normal : normal;
        }

        var direction = moonPosition.Normalized;
        if (PlaneThrough(direction) is not { } plane) return null;
        // The Moon is met by the plane after its drift: aim the launch at the Moon turned back by it.
        // The drift depends on the inclination, which it changes by hundredths of a degree.
        double radius = earth.EquatorialRadius + parkingAltitudeM;
        double drift = -1.5 * earth.J2 * System.Math.Pow(earth.EquatorialRadius / radius, 2.0)
            * System.Math.Sqrt(earth.GM / (radius * radius * radius)) * parkingCoastSeconds;
        for (int iteration = 0; drift != 0.0 && iteration < 3; iteration++)
        {
            double angle = drift * plane.Dot(earth.RotationAxis);
            if (PlaneThrough(Quaterniond.FromAxisAngle(earth.RotationAxis, -angle).Rotate(direction)) is not { } next)
                return null;
            plane = next;
        }

        var normal = plane;
        var departure = normal.Cross(pad);
        double azimuth = System.Math.Atan2(departure.Dot(frame.East), departure.Dot(frame.North))
            * MathUtils.RAD_TO_DEG;
        if (azimuth < 0.0) azimuth += 360.0;
        return new LunarLaunchWindowSolution(liftoffTime, azimuth, normal);
    }
}
