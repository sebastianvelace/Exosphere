namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;

/// <summary>
/// A landing at a place and an hour, seen from the approach to the Moon. The orbit after the
/// insertion fixes when each revolution passes the site, and nothing after it can move that but the
/// choice of revolution; so the hour of the landing is set by the hour of the arrival, as Apollo's
/// planners set it, and the place by the plane of the approach.
/// </summary>
public sealed class LunarLandingSchedule
{
    /// <summary>Selenographic latitude and east longitude of the site (deg).</summary>
    public required double LatitudeDeg { get; init; }
    public required double LongitudeDeg { get; init; }
    /// <summary>Epoch of the touchdown (s).</summary>
    public required double LandingTime { get; init; }
    /// <summary>Apolune altitude left by the insertion burn at perilune (m).</summary>
    public required double InsertionApoluneAltitudeM { get; init; }
    /// <summary>From the perilune of the arrival to the second burn (s).</summary>
    public required double CircularizationDelaySeconds { get; init; }
    /// <summary>Apsides left by the second burn, altitudes (m).</summary>
    public required double OrbitPeriluneAltitudeM { get; init; }
    public required double OrbitApoluneAltitudeM { get; init; }

    /// <summary>Plane and hour of the approach for an arrival at <paramref name="arrivalTime"/>.</summary>
    public LunarArrivalTarget Arrival(CelestialBody moon, double arrivalTime) =>
        LunarArrivalTarget.For(moon, LatitudeDeg, LongitudeDeg, LandingTime, arrivalTime);

    /// <summary>
    /// How late (s) the nearest revolution would land after a perilune with this state, with both
    /// burns taken as impulses and the coasts flown under real forces.
    /// </summary>
    /// <param name="position">Moon-relative position at the perilune (m).</param>
    /// <param name="velocity">Moon-relative velocity there (m/s).</param>
    public double LandsLateBy(CelestialBody moon, Vector3d position, Vector3d velocity, double periluneTime)
    {
        ArgumentNullException.ThrowIfNull(moon);
        double SpeedAt(double radius, double axis) => System.Math.Sqrt(moon.GM * (2.0 / radius - 1.0 / axis));
        double insertionAxis = 0.5 * (position.Magnitude + moon.Radius + InsertionApoluneAltitudeM);
        double orbitAxis = moon.Radius + 0.5 * (OrbitPeriluneAltitudeM + OrbitApoluneAltitudeM);

        double circularization = periluneTime + CircularizationDelaySeconds;
        var (burnPosition, burnVelocity) = CoastPrediction.From(moon, position,
                velocity.Normalized * SpeedAt(position.Magnitude, insertionAxis), periluneTime)
            .RelativeTo(moon, circularization);
        double overflight = LandingTime - LandingLagSeconds(moon, orbitAxis);
        var (at, moving) = CoastPrediction.From(moon, burnPosition,
                burnVelocity.Normalized * SpeedAt(burnPosition.Magnitude, orbitAxis), circularization)
            .RelativeTo(moon, overflight);

        var site = SiteDirection(moon, overflight);
        double angle = LunarPoweredDescent.AngleAhead(at, moving, site);
        if (angle > System.Math.PI) angle -= 2.0 * System.Math.PI;
        // The site moves too: its rate along the track adds to or takes from the orbital one.
        const double probe = 60.0;
        double siteRate = LunarPoweredDescent.AngleAhead(at, moving, SiteDirection(moon, overflight + probe))
            - LunarPoweredDescent.AngleAhead(at, moving, site);
        siteRate = System.Math.IEEERemainder(siteRate, 2.0 * System.Math.PI) / probe;
        return angle / (System.Math.Sqrt(moon.GM / (orbitAxis * orbitAxis * orbitAxis)) - siteRate);
    }

    /// <summary>
    /// The touchdown comes after the mother craft passes the site: the descent orbit gains on it for
    /// half a revolution, and the powered descent loses more.
    /// </summary>
    private static double LandingLagSeconds(CelestialBody moon, double orbitAxis)
    {
        double descentAxis = 0.5 * (orbitAxis + moon.Radius + LunarPoweredDescent.DescentOrbitPeriluneAltitudeM);
        double HalfPeriod(double axis) => System.Math.PI * System.Math.Sqrt(axis * axis * axis / moon.GM);
        double motherAngle = System.Math.PI + LunarPoweredDescent.PoweredDescentRangeM / moon.Radius;
        return HalfPeriod(descentAxis) + LunarPoweredDescent.PoweredDescentSeconds
            - HalfPeriod(orbitAxis) * motherAngle / System.Math.PI;
    }

    private Vector3d SiteDirection(CelestialBody moon, double time) =>
        (moon.GetSurfacePositionAtTime(LatitudeDeg, LongitudeDeg, time) - moon.Position).Normalized;
}
