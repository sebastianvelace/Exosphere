namespace Exosphere.Simulation.Navigation;

using Exosphere.Simulation.Math;

/// <summary>The part of the planner that starts from the recovery.</summary>
public static partial class TransearthInjectionPlanner
{
    private const int ReturnBurnSamples = 180;

    /// <summary>
    /// The cheapest burn of one lunar revolution whose coast meets the atmosphere at the hour and in
    /// over the place of <paramref name="target"/>. Unlike the prograde burns of <see cref="Compute"/>, it
    /// may turn the plane of the lunar orbit.
    /// </summary>
    /// <param name="lunarPosition">Moon-relative centre of mass at <paramref name="epoch"/> (m).</param>
    /// <param name="lunarVelocity">Moon-relative velocity (m/s).</param>
    /// <param name="earliestBurnTime">Start of the revolution to burn in (s).</param>
    /// <exception cref="InvalidOperationException">The aim did not converge.</exception>
    public static TransearthInjectionPlan PlanReturn(EarthReturnTarget target, CelestialBody earth, CelestialBody moon,
        Vector3d lunarPosition, Vector3d lunarVelocity, double epoch, double earliestBurnTime)
    {
        ArgumentNullException.ThrowIfNull(earth);
        ArgumentNullException.ThrowIfNull(moon);
        var ephemeris = moon.PlanningElementsAt(earliestBurnTime)
            ?? throw new InvalidOperationException("The transearth injection needs the lunar ephemeris.");
        var orbit = CoastPrediction.From(moon, lunarPosition, lunarVelocity, epoch);
        double axis = OrbitalElements.FromStateVector(lunarPosition, lunarVelocity, moon.GM, moon.Id, epoch).SemiMajorAxis;
        double period = 2.0 * System.Math.PI * System.Math.Sqrt(axis * axis * axis / moon.GM);

        double burnTime = double.NaN, cheapest = double.PositiveInfinity;
        Vector3d position = default, velocity = default, departure = default;
        for (int sample = 0; sample < ReturnBurnSamples; sample++)
        {
            double time = earliestBurnTime + period * sample / ReturnBurnSamples;
            var (moonPosition, moonVelocity) = ephemeris.GetStateAtTime(time, earth.GM);
            var excess = ReturnVelocity(moonPosition, target, target.EntryTime - time, earth.GM) - moonVelocity;
            var (at, orbiting) = orbit.RelativeTo(moon, time);
            var leaving = VelocityToAsymptote(at, excess, moon.GM);
            double cost = (leaving - orbiting).Magnitude;
            if (!(cost < cheapest)) continue;
            (burnTime, cheapest, position, velocity, departure) = (time, cost, at, orbiting, leaving);
        }
        if (double.IsNaN(burnTime))
            throw new InvalidOperationException("No transearth injection solution in one lunar revolution.");

        var (injected, perigee) = target.Close(moon, position, departure, burnTime, earth);
        double energy = 0.5 * injected.MagnitudeSquared - moon.GM / position.Magnitude;
        return new TransearthInjectionPlan(burnTime, energy, AsymptoteOf(position, injected, moon.GM),
            perigee.Position, perigee.Time, (injected - velocity).Magnitude, 0.0)
        {
            DepartureOrbit = OrbitalElements.FromStateVector(position, injected, moon.GM, moon.Id, burnTime),
        };
    }

    /// <summary>
    /// Earth-relative velocity at the Moon's distance of the conic that reaches the perigee
    /// <paramref name="flightTime"/> later, in the plane of the Moon and the entry interface.
    /// </summary>
    private static Vector3d ReturnVelocity(Vector3d moonPosition, EarthReturnTarget target, double flightTime, double earthGm)
    {
        double perigeeRadius = target.PerigeeRadius;
        double distance = moonPosition.Magnitude;
        double escape = System.Math.Sqrt(2.0 * earthGm / perigeeRadius);
        (double Distance, double Radial, double Transverse) Before(double perigeeSpeed)
        {
            var (at, moving) = OrbitalElements.FromStateVector(new Vector3d(perigeeRadius, 0.0, 0.0),
                new Vector3d(0.0, perigeeSpeed, 0.0), earthGm, "earth", 0.0).GetStateAtTime(-flightTime, earthGm);
            double from = at.Magnitude;
            return (from, moving.Dot(at) / from, perigeeRadius * perigeeSpeed / from);
        }

        // The faster the perigee, the farther the return comes from in the same time: from the ellipse
        // with its apogee at the Moon, five days, to the parabola, two.
        double slow = escape * System.Math.Sqrt(distance / (distance + perigeeRadius)), fast = 0.9999 * escape;
        for (int iteration = 0; iteration < 50; iteration++)
        {
            double middle = 0.5 * (slow + fast);
            if (Before(middle).Distance < distance) slow = middle; else fast = middle;
        }
        var (_, radial, transverse) = Before(0.5 * (slow + fast));
        var up = moonPosition / distance;
        return up * radial + target.PlaneThrough(moonPosition).Cross(up) * transverse;
    }

    /// <summary>
    /// Velocity at <paramref name="position"/> of the hyperbola that leaves with the excess velocity
    /// <paramref name="excess"/>, turning through less than half a revolution (Battin, "An Introduction
    /// to the Mathematics and Methods of Astrodynamics", hyperbolic departure).
    /// </summary>
    internal static Vector3d VelocityToAsymptote(Vector3d position, Vector3d excess, double gm)
    {
        double radius = position.Magnitude, speed = excess.Magnitude;
        var up = position / radius;
        var away = excess / speed;
        double root = System.Math.Sqrt(gm / (radius * (1.0 + up.Dot(away))) + 0.25 * speed * speed);
        return away * (root + 0.5 * speed) + up * (root - 0.5 * speed);
    }

    /// <summary>Excess velocity the hyperbola through a state leaves with.</summary>
    private static Vector3d AsymptoteOf(Vector3d position, Vector3d velocity, double gm)
    {
        var momentum = position.Cross(velocity);
        var eccentricity = velocity.Cross(momentum) / gm - position.Normalized;
        double e = eccentricity.Magnitude;
        double speed = System.Math.Sqrt(velocity.MagnitudeSquared - 2.0 * gm / position.Magnitude);
        var axis = eccentricity / e;
        return (momentum.Normalized.Cross(axis) * System.Math.Sqrt(1.0 - 1.0 / (e * e)) - axis / e) * speed;
    }
}
