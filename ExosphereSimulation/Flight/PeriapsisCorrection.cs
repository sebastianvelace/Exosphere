namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;

/// <summary>
/// Velocity-to-be-gained burn that moves the coming periapsis to a target radius with the least
/// velocity change, across the line to the body. The periapsis is the one the coast really reaches
/// (<see cref="CoastPrediction"/>), not that of the osculating conic: from the edge of the Moon's
/// sphere of influence the Moon and the Sun move the perigee of a conic by some 3 000 km. Used for
/// the transearth entry corridor and for the lunar approach inside the Moon's sphere of influence.
/// </summary>
public static class PeriapsisCorrection
{
    /// <summary>Periapsis error (m) at which the aim is taken as solved.</summary>
    public const double PeriapsisToleranceM = 50.0;

    public static LambertGuidedBurn Create(Vessel vessel, CelestialBody body, double epoch,
        double targetPeriapsisRadius, double cutoffDeltaVMps = 0.1, double maximumBurnSeconds = 300.0)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(body);
        var position = vessel.CenterOfMass - body.Position;
        var velocity = vessel.CenterOfMassVelocity - body.Velocity;
        double timeToPeriapsis = PeriapsisCaptureBurn.TimeToPeriapsis(position, velocity, body.GM);
        if (!double.IsFinite(timeToPeriapsis) || timeToPeriapsis <= 0.0)
            throw new InvalidOperationException("The conic has no periapsis ahead.");
        var normal = position.Cross(velocity).Normalized;
        var across = normal.Cross(position.Normalized);

        // √r_p, negative on the far side of the body: proportional to the angular momentum, so
        // linear in the velocity added across the radius even where the path passes the centre.
        double PeriapsisRoot(double added)
        {
            var coast = CoastPrediction.From(body, position, velocity + across * added, epoch);
            if (coast.NextPeriapsis(body, epoch + 2.0 * timeToPeriapsis) is not { } periapsis)
                throw new InvalidOperationException("The coast has no periapsis ahead.");
            var (r, v) = coast.RelativeTo(body, periapsis.Time);
            return System.Math.Sqrt(periapsis.Radius) * (r.Cross(v).Dot(normal) < 0.0 ? -1.0 : 1.0);
        }

        double eccentricity = OrbitalElements.FromStateVector(position, velocity, body.GM, body.Id, epoch).Eccentricity;
        double slope = position.Magnitude / System.Math.Sqrt(body.GM * (1.0 + eccentricity));
        double target = System.Math.Sqrt(targetPeriapsisRadius);
        double deltaV = 0.0, root = PeriapsisRoot(0.0);
        for (int iteration = 0; iteration < 12
            && System.Math.Abs(root * System.Math.Abs(root) - targetPeriapsisRadius) >= PeriapsisToleranceM; iteration++)
        {
            double step = (target - root) / slope;
            double next = PeriapsisRoot(deltaV + step);
            if (next != root) slope = (next - root) / step;
            deltaV += step;
            root = next;
        }

        // The guidance flies to a point of the corrected conic half way down: near the periapsis
        // itself the two ends would be half a revolution apart and leave the plane undefined.
        var corrected = OrbitalElements.FromStateVector(position, velocity + across * deltaV, body.GM, body.Id, epoch);
        double arrival = epoch + 0.5 * timeToPeriapsis;
        return new LambertGuidedBurn(corrected.GetStateAtTime(arrival, body.GM).position, arrival, epoch,
            normal, cutoffDeltaVMps, maximumBurnSeconds);
    }
}
