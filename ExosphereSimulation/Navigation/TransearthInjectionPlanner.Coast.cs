namespace Exosphere.Simulation.Navigation;

using Exosphere.Simulation.Math;

/// <summary>The part of the planner that flies the coast instead of patching conics.</summary>
public static partial class TransearthInjectionPlanner
{
    /// <summary>Perigee error (m) at which <see cref="CloseAim"/> is satisfied.</summary>
    public const double PerigeeToleranceM = 1_000.0;

    /// <summary>
    /// Closes the aim of a patched-conic plan on the forces the vessel will feel: the lunar orbit is
    /// coasted, the same prograde burn is lit from it, and its epoch is moved until the coast home
    /// reaches the target vacuum perigee. Moving a burn along the orbit turns its asymptote about a
    /// degree every 20 s, which is some 600 km of perigee.
    /// </summary>
    /// <param name="lunarPosition">Moon-relative centre of mass at <paramref name="epoch"/> (m).</param>
    /// <param name="lunarVelocity">Moon-relative velocity (m/s).</param>
    /// <exception cref="InvalidOperationException">The aim did not converge.</exception>
    public static TransearthInjectionPlan CloseAim(TransearthInjectionPlan plan, CelestialBody earth, CelestialBody moon,
        Vector3d lunarPosition, Vector3d lunarVelocity, double epoch, double targetPerigeeRadius)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(earth);
        ArgumentNullException.ThrowIfNull(moon);
        var ephemeris = moon.PlanningElementsAt(plan.BurnTime)
            ?? throw new InvalidOperationException("The transearth injection needs the lunar ephemeris.");
        var (moonPosition, moonVelocity) = ephemeris.GetStateAtTime(plan.BurnTime, earth.GM);
        var returnNormal = moonPosition.Cross(moonVelocity).Normalized;
        var orbit = CoastPrediction.From(moon, lunarPosition, lunarVelocity, epoch);

        (CoastPassage Perigee, double DeltaV) Fly(double burnTime)
        {
            var (position, velocity) = orbit.RelativeTo(moon, burnTime);
            double speed = System.Math.Sqrt(2.0 * (plan.TargetSelenocentricEnergy + moon.GM / position.Magnitude));
            var perigee = CoastPrediction.From(moon, position, velocity.Normalized * speed, burnTime)
                .NextPeriapsis(earth, burnTime + 2.0 * (plan.ArrivalTime - plan.BurnTime))
                ?? throw new InvalidOperationException("The transearth injection does not reach the Earth.");
            return (perigee, speed - velocity.Magnitude);
        }

        // √r_p goes with the angular momentum of the return, so it is nearly linear in the epoch.
        const double probeSeconds = 5.0;
        double target = System.Math.Sqrt(targetPerigeeRadius);
        double burnTime = plan.BurnTime;
        var flown = Fly(burnTime);
        for (int iteration = 0; !Closed(flown.Perigee); iteration++)
        {
            if (iteration == 12)
                throw new InvalidOperationException(
                    $"The transearth aim did not converge (perigee radius {flown.Perigee.Radius:G6} m).");
            double root = flown.Perigee.SignedRootRadius(returnNormal);
            double slope = (Fly(burnTime + probeSeconds).Perigee.SignedRootRadius(returnNormal) - root) / probeSeconds;
            burnTime = System.Math.Max(epoch, burnTime + (target - root) / slope);
            flown = Fly(burnTime);
        }
        var (at, orbiting) = orbit.RelativeTo(moon, burnTime);
        return plan with
        {
            BurnTime = burnTime,
            DepartureOrbit = OrbitalElements.FromStateVector(at, orbiting.Normalized * (orbiting.Magnitude + flown.DeltaV),
                moon.GM, moon.Id, burnTime),
            AimPosition = flown.Perigee.Position,
            ArrivalTime = flown.Perigee.Time,
            ImpulsiveDeltaV = flown.DeltaV,
            AsymptoteErrorRad = 0.0,
        };

        bool Closed(CoastPassage perigee) =>
            System.Math.Abs(perigee.SignedRootRadius(returnNormal) * System.Math.Sqrt(perigee.Radius) - targetPerigeeRadius)
                < PerigeeToleranceM;
    }
}
