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

    /// <param name="aimPosition">The aim point of the injection (Earth-relative at
    /// <paramref name="arrivalTime"/>), used when the flown path misses the Moon altogether. A path
    /// that reaches it keeps the side it passes on.</param>
    public static LambertGuidedBurn Create(Vessel vessel, CelestialBody earth, CelestialBody moon,
        double epoch, double arrivalTime, Vector3d aimPosition, double targetPeriluneRadius,
        double cutoffDeltaVMps = 0.1, double maximumBurnSeconds = 300.0) =>
        Create(vessel, earth, moon, epoch, arrivalTime, aimPosition, targetPeriluneRadius,
            out _, cutoffDeltaVMps, maximumBurnSeconds);

    /// <param name="predictedPeriluneErrorM">Predicted perilune radius of the returned aim less
    /// the target (m): inside <see cref="PeriluneToleranceM"/> when the iteration solved it, NaN
    /// when the aim predicts no lunar encounter. The burn is returned either way, so a caller
    /// that must not fly an unsolved aim reads this.</param>
    public static LambertGuidedBurn Create(Vessel vessel, CelestialBody earth, CelestialBody moon,
        double epoch, double arrivalTime, Vector3d aimPosition, double targetPeriluneRadius,
        out double predictedPeriluneErrorM, double cutoffDeltaVMps = 0.1, double maximumBurnSeconds = 300.0)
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
        var (arrivalPosition, arrivalVelocity) = OrbitalElements.FromStateVector(position, velocity, earth.GM,
            earth.Id, epoch).GetStateAtTime(arrivalTime, earth.GM);
        var bAxis = (arrivalVelocity - moonVelocity).Normalized
            .Cross(moonPosition.Cross(moonVelocity).Normalized).Normalized;
        // The impact parameter follows the shift one to one, signed by the side of the Moon.
        var moonNormal = moonPosition.Cross(moonVelocity).Normalized;

        CoastPassage? Passage(double shift) => CoastPrediction.From(earth, position,
                LambertSolver.Solve(earth.GM, position, arrivalPosition + bAxis * shift, timeOfFlight, normal)
                    .DepartureVelocity, epoch)
            .NextPeriapsis(moon, epoch + 1.2 * timeOfFlight);

        double shift = 0.0, slope = 1.0, previousShift = double.NaN, previousMiss = double.NaN;
        var passage = Passage(shift);
        if (passage == null)
        {
            // The flown path misses the Moon altogether: start from the point the injection aimed at.
            shift = (aimPosition - arrivalPosition).Dot(bAxis);
            passage = Passage(shift);
        }
        double side = passage is { } first && first.ImpactParameter(moonNormal) < 0.0 ? -1.0 : 1.0;
        predictedPeriluneErrorM = double.NaN;
        for (int iteration = 0; passage is { } flown; iteration++)
        {
            double miss = flown.ImpactParameter(moonNormal);
            predictedPeriluneErrorM = side * miss > 0.0
                ? flown.Radius - targetPeriluneRadius : -flown.Radius - targetPeriluneRadius;
            // The last pass only evaluates the final aim, so the reported error is its own.
            if (System.Math.Abs(predictedPeriluneErrorM) < PeriluneToleranceM || iteration == 12) break;
            if (!double.IsNaN(previousShift) && miss != previousMiss)
                slope = (miss - previousMiss) / (shift - previousShift);
            (previousShift, previousMiss) = (shift, miss);
            shift += (side * flown.ImpactParameterFor(targetPeriluneRadius) - miss) / slope;
            passage = Passage(shift);
            if (passage == null) predictedPeriluneErrorM = double.NaN;
        }
        return new LambertGuidedBurn(arrivalPosition + bAxis * shift, arrivalTime, epoch, normal,
            cutoffDeltaVMps, maximumBurnSeconds);
    }
}
