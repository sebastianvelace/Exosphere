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

        // √r_p goes with the angular momentum, so it is linear in the velocity added across the
        // radius, even where the path passes from one side of the centre to the other.
        double PeriapsisRoot(double added) =>
            CoastPrediction.From(body, position, velocity + across * added, epoch)
                .NextPeriapsis(body, epoch + 2.0 * timeToPeriapsis)?.SignedRootRadius(normal)
            ?? throw new InvalidOperationException("The coast has no periapsis ahead.");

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

        return ToConic(body, position, velocity + across * deltaV, epoch, timeToPeriapsis, cutoffDeltaVMps, maximumBurnSeconds);
    }

    /// <summary>
    /// The burn that turns the present path into the conic of <paramref name="velocity"/>. It flies to
    /// a point half way down: near the periapsis itself the two ends would be half a revolution apart
    /// and leave the plane undefined.
    /// </summary>
    internal static LambertGuidedBurn ToConic(CelestialBody body, Vector3d position, Vector3d velocity, double epoch,
        double timeToPeriapsis, double cutoffDeltaVMps, double maximumBurnSeconds)
    {
        double arrival = epoch + 0.5 * timeToPeriapsis;
        var aim = OrbitalElements.FromStateVector(position, velocity, body.GM, body.Id, epoch)
            .GetStateAtTime(arrival, body.GM).position;
        return new LambertGuidedBurn(aim, arrival, epoch, position.Cross(velocity), cutoffDeltaVMps, maximumBurnSeconds);
    }
}
