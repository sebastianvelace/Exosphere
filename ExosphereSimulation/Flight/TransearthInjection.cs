namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Navigation;

/// <summary>
/// Transearth injection flown in closed loop to the planned departure, as
/// <see cref="TranslunarInjection"/> flies the way out: the burn steers on the velocity to be gained
/// toward the hyperbola of the plan, so its three and a half minutes and the turn of the plane cost
/// no correction later.
/// </summary>
public static class TransearthInjection
{
    /// <summary>Cutoff on the remaining velocity to be gained (m/s).</summary>
    public const double CutoffDeltaVMps = 0.05;

    /// <summary>
    /// The burn steers to where the hyperbola is this long after the impulse: far enough for the aim
    /// to fix the direction of the departure, not only the place.
    /// </summary>
    public const double AimAheadSeconds = 10.0 * 3_600.0;

    /// <summary>The guided injection for <paramref name="plan"/>.</summary>
    /// <param name="ignitionTime">Normally the planned impulse less half the burn (s).</param>
    public static LambertGuidedBurn Create(TransearthInjectionPlan plan, double moonGm, double ignitionTime,
        double maximumBurnSeconds = 600.0)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var departure = plan.DepartureOrbit
            ?? throw new ArgumentException("The plan carries no departure orbit.", nameof(plan));
        var (position, velocity) = departure.GetStateAtTime(plan.BurnTime, moonGm);
        double aimTime = plan.BurnTime + AimAheadSeconds;
        return new LambertGuidedBurn(departure.GetStateAtTime(aimTime, moonGm).position, aimTime, ignitionTime,
            position.Cross(velocity), CutoffDeltaVMps, maximumBurnSeconds);
    }
}
