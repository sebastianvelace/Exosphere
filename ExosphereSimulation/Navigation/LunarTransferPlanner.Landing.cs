namespace Exosphere.Simulation.Navigation;

using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;

/// <summary>The part of the planner that starts from what the flight does at the Moon.</summary>
public static partial class LunarTransferPlanner
{
    /// <summary>
    /// The injection whose arrival, plane and hour, lets a later revolution land on schedule. State
    /// relative to the Earth.
    /// </summary>
    /// <param name="departure">Earliest epoch of the injection (s).</param>
    /// <param name="arrivalGuess">Arrival to start from (s); the plan moves it by less than half a lunar revolution.</param>
    public static LunarTransferPlan PlanLanding(LunarLandingSchedule landing, Vector3d position, Vector3d velocity,
        double epoch, CelestialBody earth, CelestialBody moon, double departure, double arrivalGuess,
        double periluneAltitudeM)
    {
        ArgumentNullException.ThrowIfNull(landing);
        ArgumentNullException.ThrowIfNull(earth);
        ArgumentNullException.ThrowIfNull(moon);
        var approach = landing.Arrival(moon, arrivalGuess);
        var plan = CloseAim(ConicTo(approach, position, velocity, epoch, earth, moon, departure, periluneAltitudeM),
            earth, moon, position, velocity, epoch, approach);
        var (at, moving) = CoastPrediction.From(earth, plan.DeparturePosition, plan.PostBurnVelocity, plan.BurnTime)
            .RelativeTo(moon, plan.ArrivalTime);
        double arrival = plan.ArrivalTime - landing.LandsLateBy(moon, at, moving, plan.ArrivalTime);
        return PlanArrival(landing.Arrival(moon, arrival), position, velocity, epoch, earth, moon, departure, periluneAltitudeM);
    }

    /// <summary>
    /// The injection that arrives at the Moon at an hour, in the plane over a site. State relative to
    /// the Earth.
    /// </summary>
    /// <param name="departure">Earliest epoch of the injection (s).</param>
    public static LunarTransferPlan PlanArrival(LunarArrivalTarget target, Vector3d position, Vector3d velocity,
        double epoch, CelestialBody earth, CelestialBody moon, double departure, double periluneAltitudeM)
    {
        ArgumentNullException.ThrowIfNull(earth);
        ArgumentNullException.ThrowIfNull(moon);
        var conic = ConicTo(target, position, velocity, epoch, earth, moon, departure, periluneAltitudeM);
        LunarTransferPlan LitAt(double burnTime) =>
            CloseAim(conic with { BurnTime = burnTime }, earth, moon, position, velocity, epoch, target);

        // The conic finds the burn to a minute and a half, and lighting it five degrees off the best
        // place costs some 80 m/s: take the bottom of the parabola through three epochs.
        const double apart = 60.0;
        var (early, middle, late) = (LitAt(conic.BurnTime - apart), LitAt(conic.BurnTime), LitAt(conic.BurnTime + apart));
        double curvature = early.InjectionDeltaVMag - 2.0 * middle.InjectionDeltaVMag + late.InjectionDeltaVMag;
        if (curvature <= 0.0) return middle;
        double best = 0.5 * apart * (early.InjectionDeltaVMag - late.InjectionDeltaVMag) / curvature;
        return LitAt(System.Math.Max(departure, conic.BurnTime + System.Math.Clamp(best, -2.0 * apart, 2.0 * apart)));
    }

    private static LunarTransferPlan ConicTo(LunarArrivalTarget target, Vector3d position, Vector3d velocity,
        double epoch, CelestialBody earth, CelestialBody moon, double departure, double periluneAltitudeM) =>
        Compute(earth.GM, moon.GM, moon.Radius, moon.SphereOfInfluence,
            OrbitalElements.FromStateVector(position, velocity, earth.GM, earth.Id, epoch),
            moon.PlanningElementsAt(target.ArrivalTime)!, departure, target.ArrivalTime - departure, periluneAltitudeM,
            windowSamples: 60);
}
