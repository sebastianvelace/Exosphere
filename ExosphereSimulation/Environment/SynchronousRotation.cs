namespace Exosphere.Simulation.Environment;

using Exosphere.Simulation.Math;

/// <summary>
/// A tidally locked body on a Kepler orbit: it turns once per revolution about its fixed pole,
/// with longitude zero facing its reference body at the mean position of the orbit, as the
/// Moon's prime meridian is defined. What is left is the optical libration: 2e in longitude and
/// the tilt of the orbit to the equator in latitude (6.3° and 6.7° for the Moon). The rate is the
/// orbit's own mean motion, so the face cannot drift away from the reference body. The dated Moon
/// uses <see cref="LunarPrincipalAxesOrientation"/> instead.
/// </summary>
public sealed class SynchronousRotation : IBodyOrientation
{
    private readonly Vector3d _northPole;
    private readonly double _meanMotion;
    private readonly double _angleAtEpoch;

    public SynchronousRotation(CelestialBody body, CelestialBody reference)
    {
        var orbit = body.OrbitalElements
            ?? throw new ArgumentException($"Tidally locked body '{body.Id}' has no orbit.", nameof(body));
        _northPole = FixedAxisRotation.Instance.SpinAxis(body);
        _meanMotion = System.Math.Sqrt(reference.GM / System.Math.Pow(orbit.SemiMajorAxis, 3));

        double u = orbit.ArgumentOfPeriapsis + orbit.GetMeanAnomaly(0.0, reference.GM);
        double node = orbit.LongitudeOfAscendingNode, inclination = orbit.Inclination;
        var towardsNode = new Vector3d(System.Math.Cos(node), System.Math.Sin(node), 0.0);
        var pastNode = new Vector3d(
            -System.Math.Sin(node) * System.Math.Cos(inclination),
            System.Math.Cos(node) * System.Math.Cos(inclination),
            System.Math.Sin(inclination));
        var meanPosition = towardsNode * System.Math.Cos(u) + pastNode * System.Math.Sin(u);
        _angleAtEpoch = IauRotation.AngleInEpochBasis(_northPole, -meanPosition);
    }

    public string Id => "synchronous";

    public Vector3d SpinAxis(CelestialBody body) => _northPole;

    public double AngularSpeed(CelestialBody body) => _meanMotion;

    public double RotationAngleAt(CelestialBody body, double time) => _angleAtEpoch + _meanMotion * time;
}
