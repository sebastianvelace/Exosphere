namespace Exosphere.Simulation.Navigation;

using Exosphere.Simulation.Math;

/// <summary>The part of the planner that flies the coast instead of patching conics.</summary>
public static partial class LunarTransferPlanner
{
    /// <summary>Perilune error (m) at which <see cref="CloseAim"/> is satisfied.</summary>
    public const double PeriluneToleranceM = 200.0;
    /// <summary>Arrival error (s) at which <see cref="CloseAim"/> is satisfied.</summary>
    public const double ArrivalToleranceS = 10.0;

    /// <summary>
    /// Closes the aim of a patched-conic plan on the forces the vessel will feel. The parking orbit
    /// is coasted to the burn, and the injection is adjusted in its plane until the coast passes the
    /// Moon on the planned side, at the target perilune, at the plan's arrival time. That time is
    /// then the perilune, and <see cref="LunarTransferPlan.EarthTransferOrbit"/> the conic
    /// osculating at the injection: the steering target of the burn, not the path to the Moon.
    /// </summary>
    /// <param name="parkingPosition">Earth-relative centre of mass at <paramref name="epoch"/> (m).</param>
    /// <param name="parkingVelocity">Earth-relative velocity (m/s).</param>
    /// <exception cref="InvalidOperationException">The aim did not converge.</exception>
    public static LunarTransferPlan CloseAim(LunarTransferPlan plan, CelestialBody earth, CelestialBody moon,
        Vector3d parkingPosition, Vector3d parkingVelocity, double epoch)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(earth);
        ArgumentNullException.ThrowIfNull(moon);
        var ephemeris = moon.PlanningElementsAt(plan.ArrivalTime)
            ?? throw new InvalidOperationException("The lunar transfer needs the lunar ephemeris.");
        var (moonPosition, moonVelocity) = ephemeris.GetStateAtTime(plan.ArrivalTime, earth.GM);
        var moonNormal = moonPosition.Cross(moonVelocity).Normalized;
        var (aimPosition, aimVelocity) = plan.EarthTransferOrbit.GetStateAtTime(plan.ArrivalTime, earth.GM);
        double side = (aimPosition - moonPosition).Cross(aimVelocity - moonVelocity).Dot(moonNormal) < 0.0 ? -1.0 : 1.0;

        var (departure, parking) = CoastPrediction.From(earth, parkingPosition, parkingVelocity, epoch)
            .RelativeTo(earth, plan.BurnTime);
        // The planned injection, in the axes of the parking orbit where it will really be.
        var (plannedRadial, plannedAlong, plannedNormal) = OrbitAxes(plan.DeparturePosition, plan.PreBurnVelocity);
        var (radial, along, normal) = OrbitAxes(departure, parking);
        var injected = radial * plan.PostBurnVelocity.Dot(plannedRadial)
            + along * plan.PostBurnVelocity.Dot(plannedAlong) + normal * plan.PostBurnVelocity.Dot(plannedNormal);
        var (up, forward, _) = OrbitAxes(departure, injected);

        CoastPassage Passage(double addedForward, double addedUp) =>
            CoastPrediction.From(earth, departure, injected + forward * addedForward + up * addedUp, plan.BurnTime)
                .NextPeriapsis(moon, plan.ArrivalTime + 0.5 * plan.TimeOfFlight)
            ?? throw new InvalidOperationException("The injection does not reach the Moon under real forces.");
        // Both misses in metres: beside the Moon, and along the path for a late or early arrival.
        (double Beside, double Late) Miss(CoastPassage passage) => (
            passage.ImpactParameter(moonNormal) - side * passage.ImpactParameterFor(plan.TargetPeriluneRadius),
            (passage.Time - plan.ArrivalTime) * passage.ExcessSpeed);

        const double probeMps = 0.05;
        double addForward = 0.0, addUp = 0.0;
        var passage = Passage(0.0, 0.0);
        for (int iteration = 0; !Closed(passage); iteration++)
        {
            if (iteration == 12)
                throw new InvalidOperationException(
                    $"The injection aim did not converge (perilune radius {passage.Radius:G6} m).");
            var (beside, late) = Miss(passage);
            var byForward = Miss(Passage(addForward + probeMps, addUp));
            var byUp = Miss(Passage(addForward, addUp + probeMps));
            double a = (byForward.Beside - beside) / probeMps, b = (byUp.Beside - beside) / probeMps;
            double c = (byForward.Late - late) / probeMps, d = (byUp.Late - late) / probeMps;
            double determinant = a * d - b * c;
            addForward -= (d * beside - b * late) / determinant;
            addUp -= (a * late - c * beside) / determinant;
            passage = Passage(addForward, addUp);
        }

        var velocity = injected + forward * addForward + up * addUp;
        var analysis = AnalyzeEncounter(earth, moon, departure, velocity, plan.BurnTime, 1.5 * plan.TimeOfFlight);
        return plan with
        {
            DeparturePosition = departure,
            PreBurnVelocity = parking,
            PostBurnVelocity = velocity,
            InjectionDeltaV = velocity - parking,
            EarthTransferOrbit = OrbitalElements.FromStateVector(departure, velocity, earth.GM, earth.Id, plan.BurnTime),
            Encounter = analysis.Encounter,
            PredictedLunarRelativeSpeed = analysis.HyperbolicExcessSpeed,
            EstimatedCircularInsertionDeltaV = analysis.EstimatedCircularInsertionDeltaV,
            BPlaneAimRadius = System.Math.Abs(passage.ImpactParameter(moonNormal)),
            PredictedLunarPeriapsisRadius = analysis.PredictedPeriapsisRadius,
        };

        bool Closed(CoastPassage reached) =>
            System.Math.Abs(reached.Radius - plan.TargetPeriluneRadius) < PeriluneToleranceM
            && System.Math.Abs(reached.Time - plan.ArrivalTime) < ArrivalToleranceS
            && side * reached.ImpactParameter(moonNormal) > 0.0;
    }

    /// <summary>
    /// The encounter of a coast with the Moon under real forces: what
    /// <see cref="AnalyzeEncounter(double, double, double, double, OrbitalElements, OrbitalElements, double, double)"/>
    /// estimates with patched conics. State relative to the Earth.
    /// </summary>
    public static LunarEncounterAnalysis AnalyzeEncounter(CelestialBody earth, CelestialBody moon,
        Vector3d position, Vector3d velocity, double epoch, double searchWindow)
    {
        ArgumentNullException.ThrowIfNull(earth);
        ArgumentNullException.ThrowIfNull(moon);
        var coast = CoastPrediction.From(earth, position, velocity, epoch);
        if (coast.NextPeriapsis(moon, epoch + searchWindow) is not { } passage)
        {
            var (time, distance) = coast.ClosestApproach(moon, epoch + searchWindow);
            return new LunarEncounterAnalysis(
                new EncounterResult(false, time, distance, double.PositiveInfinity, coast.RelativeTo(earth, time).Position),
                HasEncounter: false, IsImpact: false, PredictedPeriapsisRadius: double.PositiveInfinity,
                HyperbolicExcessSpeed: 0.0, EstimatedCircularInsertionDeltaV: 0.0);
        }

        double perilune = passage.Radius;
        bool impact = perilune <= moon.Radius;
        double insertion = impact ? 0.0 : System.Math.Max(0.0, passage.Velocity.Magnitude - System.Math.Sqrt(moon.GM / perilune));
        return new LunarEncounterAnalysis(
            new EncounterResult(true, passage.Time, passage.Position.Magnitude, passage.SphereEntry,
                coast.RelativeTo(earth, passage.SphereEntry).Position),
            HasEncounter: true, IsImpact: impact, PredictedPeriapsisRadius: perilune,
            HyperbolicExcessSpeed: impact ? 0.0 : passage.ExcessSpeed, EstimatedCircularInsertionDeltaV: insertion);
    }

    private static (Vector3d Radial, Vector3d Along, Vector3d Normal) OrbitAxes(Vector3d position, Vector3d velocity)
    {
        var radial = position.Normalized;
        var normal = position.Cross(velocity).Normalized;
        return (radial, normal.Cross(radial), normal);
    }
}
