namespace Exosphere.Simulation.Navigation;

using Exosphere.Simulation.Math;

/// <summary>The part of the planner that flies the coast instead of patching conics.</summary>
public static partial class LunarTransferPlanner
{
    /// <summary>Perilune error (m) at which <see cref="CloseAim"/> is satisfied.</summary>
    public const double PeriluneToleranceM = 200.0;
    /// <summary>
    /// Sine of the largest tilt from the plane of the Moon's motion that an approach may keep. A
    /// return lit along the velocity of a lunar orbit leaves in the plane of that orbit, and it can
    /// carry to the entry corridor at most √(2μr) ≈ 7.1e10 m²/s of angular momentum: 0.19 of what a
    /// 0.95 km/s asymptote has at the Moon's distance.
    /// </summary>
    public const double MaximumApproachTiltSine = 0.19;

    /// <summary>
    /// Out-of-plane miss (m) worth aiming at: the one the path has already, within
    /// <see cref="MaximumApproachTiltSine"/> of the whole miss.
    /// </summary>
    internal static double KeptOutOfPlaneMiss(double outOfPlane, double wholeMiss) =>
        System.Math.Clamp(outOfPlane, -MaximumApproachTiltSine * wholeMiss, MaximumApproachTiltSine * wholeMiss);

    /// <summary>
    /// Closes the aim of a patched-conic plan on the forces the vessel will feel. The parking orbit
    /// is coasted to the burn, and the injection takes the smallest change of velocity that makes
    /// the coast pass the Moon on the planned side at the target perilune. The arrival is the one
    /// that gives: holding it to the minute would turn a parking plane that passes the Moon an hour
    /// earlier, for some 150 m/s. <see cref="LunarTransferPlan.ArrivalTime"/> is then the perilune,
    /// and <see cref="LunarTransferPlan.EarthTransferOrbit"/> the conic osculating at the injection:
    /// the steering target of the burn, not the path to the Moon.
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

        var (departure, parking) = CoastPrediction.From(earth, parkingPosition, parkingVelocity, epoch)
            .RelativeTo(earth, plan.BurnTime);
        var parkingNormal = departure.Cross(parking).Normalized;
        var approach = plan.EarthTransferOrbit.GetStateAtTime(plan.ArrivalTime, earth.GM).velocity - moonVelocity;
        var beside = approach.Cross(moonNormal).Normalized;
        var across = approach.Normalized.Cross(beside);
        double aimed = (plan.AimPosition - moonPosition).Dot(beside), side = aimed < 0.0 ? -1.0 : 1.0;
        // Start where the parking plane passes the Moon, so that no plane change is paid for.
        double crossing = -(moonPosition + beside * aimed).Dot(parkingNormal) / across.Dot(parkingNormal);
        var arc = LambertSolver.Solve(earth.GM, departure,
            moonPosition + beside * aimed + across * KeptOutOfPlaneMiss(crossing, plan.BPlaneAimRadius),
            plan.TimeOfFlight, parkingNormal);

        CoastPassage? TryPassage(Vector3d injected) =>
            CoastPrediction.From(earth, departure, injected, plan.BurnTime)
                .NextPeriapsis(moon, plan.ArrivalTime + 0.5 * plan.TimeOfFlight);
        CoastPassage Passage(Vector3d injected) => TryPassage(injected)
            ?? throw new InvalidOperationException("The injection does not reach the Moon under real forces.");

        const double probeMps = 0.05;
        var velocity = arc.DepartureVelocity;
        var passage = Passage(velocity);
        double tiltMiss = KeptOutOfPlaneMiss(passage.MissVector(moonNormal).OutOfPlane,
            passage.ImpactParameterFor(plan.TargetPeriluneRadius));
        (double Beside, double Across) Miss(CoastPassage passage)
        {
            var (inPlane, outOfPlane) = passage.MissVector(moonNormal);
            double whole = passage.ImpactParameterFor(plan.TargetPeriluneRadius);
            return (inPlane - side * System.Math.Sqrt(whole * whole - tiltMiss * tiltMiss), outOfPlane - tiltMiss);
        }
        static double Size((double Beside, double Across) miss) =>
            System.Math.Sqrt(miss.Beside * miss.Beside + miss.Across * miss.Across);

        for (int iteration = 0; !Closed(passage); iteration++)
        {
            if (iteration == 12)
                throw new InvalidOperationException(
                    $"The injection aim did not converge (perilune radius {passage.Radius:G6} m).");
            var miss = Miss(passage);
            var byX = Miss(Passage(velocity + new Vector3d(probeMps, 0.0, 0.0)));
            var byY = Miss(Passage(velocity + new Vector3d(0.0, probeMps, 0.0)));
            var byZ = Miss(Passage(velocity + new Vector3d(0.0, 0.0, probeMps)));
            var toBeside = (new Vector3d(byX.Beside, byY.Beside, byZ.Beside)
                - new Vector3d(miss.Beside, miss.Beside, miss.Beside)) / probeMps;
            var toAcross = (new Vector3d(byX.Across, byY.Across, byZ.Across)
                - new Vector3d(miss.Across, miss.Across, miss.Across)) / probeMps;
            // The shortest velocity change that removes both misses.
            double common = toBeside.Dot(toAcross);
            double determinant = toBeside.MagnitudeSquared * toAcross.MagnitudeSquared - common * common;
            var step = toBeside * ((toAcross.MagnitudeSquared * miss.Beside - common * miss.Across) / determinant)
                + toAcross * ((toBeside.MagnitudeSquared * miss.Across - common * miss.Beside) / determinant);
            // Hours of arrival are far from linear in the velocity: shorten a step that leaves the
            // Moon's sphere or does not come closer.
            CoastPassage? next;
            while (!((next = TryPassage(velocity - step)) is { } reached
                       && Size(Miss(reached)) < Size(miss)) && step.Magnitude > 1e-3)
                step *= 0.5;
            passage = next ?? passage;
            velocity -= step;
        }

        var analysis = AnalyzeEncounter(earth, moon, departure, velocity, plan.BurnTime, 1.5 * plan.TimeOfFlight);
        double aimRadius = passage.ImpactParameterFor(plan.TargetPeriluneRadius);
        return plan with
        {
            ArrivalTime = passage.Time,
            DeparturePosition = departure,
            PreBurnVelocity = parking,
            PostBurnVelocity = velocity,
            InjectionDeltaV = velocity - parking,
            EarthTransferOrbit = OrbitalElements.FromStateVector(departure, velocity, earth.GM, earth.Id, plan.BurnTime),
            Encounter = analysis.Encounter,
            PredictedLunarRelativeSpeed = analysis.HyperbolicExcessSpeed,
            EstimatedCircularInsertionDeltaV = analysis.EstimatedCircularInsertionDeltaV,
            BPlaneAimRadius = aimRadius,
            AimPosition = ephemeris.GetStateAtTime(passage.Time, earth.GM).position + across * tiltMiss
                + beside * (side * System.Math.Sqrt(aimRadius * aimRadius - tiltMiss * tiltMiss)),
            PredictedLunarPeriapsisRadius = analysis.PredictedPeriapsisRadius,
        };

        bool Closed(CoastPassage reached) =>
            System.Math.Abs(reached.Radius - plan.TargetPeriluneRadius) < PeriluneToleranceM
            && side * reached.MissVector(moonNormal).InPlane > 0.0;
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
}
