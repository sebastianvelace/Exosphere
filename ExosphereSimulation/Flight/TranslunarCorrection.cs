namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;

/// <summary>
/// Translunar midcourse correction aimed at a perilune altitude, not at a stored point. The
/// flown conic is shifted in the lunar B-plane, at its own arrival, until the coast under real
/// forces (<see cref="CoastPrediction"/>) passes the Moon at the target perilune; the crossing of
/// the Moon's path is left when and where the flown trajectory puts it, since correcting that
/// buys nothing. Aiming at the point the TLI plan estimated left Apollo 8 at a 211 km perilune
/// instead of 111 km.
/// </summary>
public static class TranslunarCorrection
{
    /// <summary>
    /// The trim (Apollo MCC-4) is flown inside the Moon's sphere of influence once perilune is
    /// this close, as a <see cref="PeriapsisCorrection"/> on the Moon-centred hyperbola: there an
    /// Earth-centred conic no longer describes the approach.
    /// </summary>
    public const double TrimLeadTimeSeconds = 6.0 * 3_600.0;

    /// <summary>True once the inside-SOI trim is due.</summary>
    public static bool IsTrimDue(Universe universe, Vessel vessel, CelestialBody moon)
    {
        ArgumentNullException.ThrowIfNull(universe);
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(moon);
        if (universe.GetDominantBody(vessel.Position) != moon) return false;
        double timeToPerilune = PeriapsisCaptureBurn.TimeToPeriapsis(vessel.CenterOfMass - moon.Position,
            vessel.CenterOfMassVelocity - moon.Velocity, moon.GM);
        return double.IsFinite(timeToPerilune) && timeToPerilune <= TrimLeadTimeSeconds;
    }

    /// <summary>The inside-SOI trim burn to the target perilune radius.</summary>
    public static LambertGuidedBurn CreateTrim(Vessel vessel, CelestialBody moon, double epoch,
        double targetPeriluneRadius) =>
        PeriapsisCorrection.Create(vessel, moon, epoch, targetPeriluneRadius, cutoffDeltaVMps: 0.02);

    /// <summary>Perilune error (m) below which the aim is taken as solved.</summary>
    public const double PeriluneToleranceM = 200.0;

    /// <param name="aimPosition">The aim point of the injection
    /// (<see cref="LunarTransferPlan.AimPosition"/>, Earth-relative at <paramref name="arrivalTime"/>);
    /// it fixes which side of the Moon the trajectory passes, and replaces the flown arrival when
    /// that misses the Moon's sphere of influence altogether.</param>
    /// <param name="target">Arrival time and plane a landing asks for; null leaves both as flown.</param>
    public static LambertGuidedBurn Create(Vessel vessel, CelestialBody earth, CelestialBody moon,
        double epoch, double arrivalTime, Vector3d aimPosition, double targetPeriluneRadius,
        double cutoffDeltaVMps = 0.1, double maximumBurnSeconds = 300.0, LunarArrivalTarget? target = null) =>
        Create(vessel, earth, moon, epoch, arrivalTime, aimPosition, targetPeriluneRadius,
            out _, cutoffDeltaVMps, maximumBurnSeconds, target);

    /// <param name="predictedPeriluneErrorM">Predicted perilune radius of the returned aim less
    /// the target (m): inside <see cref="PeriluneToleranceM"/> when the iteration solved it, NaN
    /// when the aim predicts no lunar encounter. The burn is returned either way, so a caller
    /// that must not fly an unsolved aim reads this.</param>
    public static LambertGuidedBurn Create(Vessel vessel, CelestialBody earth, CelestialBody moon,
        double epoch, double arrivalTime, Vector3d aimPosition, double targetPeriluneRadius,
        out double predictedPeriluneErrorM, double cutoffDeltaVMps = 0.1, double maximumBurnSeconds = 300.0,
        LunarArrivalTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(earth);
        ArgumentNullException.ThrowIfNull(moon);
        // Osculating at the arrival: exact where the encounter is decided (E5).
        var ephemeris = moon.PlanningElementsAt(arrivalTime)
            ?? throw new InvalidOperationException("The translunar correction needs the lunar ephemeris.");
        double timeOfFlight = arrivalTime - epoch;
        if (!(timeOfFlight > 0.0))
            throw new InvalidOperationException("The planned lunar arrival is already past.");

        var position = vessel.CenterOfMass - earth.Position;
        var velocity = vessel.CenterOfMassVelocity - earth.Velocity;
        var normal = position.Cross(velocity);
        var (moonPosition, moonVelocity) = ephemeris.GetStateAtTime(arrivalTime, earth.GM);
        var moonNormal = moonPosition.Cross(moonVelocity).Normalized;
        var (arrival, arrivalVelocity) = OrbitalElements.FromStateVector(position, velocity, earth.GM,
            earth.Id, epoch).GetStateAtTime(arrivalTime, earth.GM);
        var approach = (arrivalVelocity - moonVelocity).Normalized;
        var beside = approach.Cross(moonNormal).Normalized;
        var across = approach.Cross(beside);
        double side = (aimPosition - moonPosition).Dot(beside) < 0.0 ? -1.0 : 1.0;

        CoastPassage? Passage(Vector3d aim) => CoastPrediction.From(earth, position,
                LambertSolver.Solve(earth.GM, position, aim, timeOfFlight, normal).DepartureVelocity, epoch)
            .NextPeriapsis(moon, epoch + 1.2 * timeOfFlight);

        var passage = Passage(arrival);
        if (passage == null)
        {
            arrival = aimPosition;
            passage = Passage(arrival);
        }
        double tiltMiss = passage is { } first ? LunarTransferPlanner.KeptOutOfPlaneMiss(
            first.MissVector(moonNormal).OutOfPlane, first.ImpactParameterFor(targetPeriluneRadius)) : 0.0;
        predictedPeriluneErrorM = double.NaN;
        for (int iteration = 0; passage is { } flown; iteration++)
        {
            var (inPlane, outOfPlane) = flown.MissVector(moonNormal);
            predictedPeriluneErrorM = (side * inPlane > 0.0 ? flown.Radius : -flown.Radius) - targetPeriluneRadius;
            // The last pass only evaluates the final aim, so the reported error is its own.
            double whole = flown.ImpactParameterFor(targetPeriluneRadius);
            double late = 0.0;
            if (target is { } landing)
            {
                tiltMiss = landing.OutOfPlaneMiss(flown, moonNormal, side, whole);
                late = (flown.Time - landing.ArrivalTime) * flown.ExcessSpeed;
            }
            bool onTarget = target == null || System.Math.Abs(outOfPlane - tiltMiss) + System.Math.Abs(late) < LunarArrivalTarget.ToleranceM;
            if (System.Math.Abs(predictedPeriluneErrorM) < PeriluneToleranceM && onTarget || iteration == 12) break;
            // The miss vector follows the aim point nearly one to one, and so does the distance flown.
            arrival += approach * late + beside * (side * System.Math.Sqrt(whole * whole - tiltMiss * tiltMiss) - inPlane)
                + across * (tiltMiss - outOfPlane);
            passage = Passage(arrival);
            if (passage == null) predictedPeriluneErrorM = double.NaN;
        }
        return new LambertGuidedBurn(arrival, arrivalTime, epoch, normal, cutoffDeltaVMps, maximumBurnSeconds);
    }
}
