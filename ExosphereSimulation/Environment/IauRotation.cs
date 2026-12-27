namespace Exosphere.Simulation.Environment;

using Exosphere.Simulation.Math;

/// <summary>
/// Rotational elements as the IAU publishes them (Working Group on Cartographic Coordinates and
/// Rotational Elements): the north pole as ICRF right ascension α₀ and declination δ₀, and the
/// angle W, measured east along the body's equator from its ascending node on the ICRF equator
/// (right ascension α₀ + 90°) to the prime meridian.
/// </summary>
public static class IauRotation
{
    /// <summary>Unit north pole in the simulation frame (J2000 ecliptic).</summary>
    public static Vector3d NorthPole(double rightAscension, double declination)
    {
        double cosDeclination = System.Math.Cos(declination);
        return IersEarthOrientation.GcrsToSimulation.Multiply(new Vector3d(
            cosDeclination * System.Math.Cos(rightAscension),
            cosDeclination * System.Math.Sin(rightAscension),
            System.Math.Sin(declination)));
    }

    /// <summary>
    /// Angle (rad) of the prime meridian at J2000 from the body's epoch basis, for the published
    /// W at J2000 (rad).
    /// </summary>
    public static double PrimeMeridianAtEpoch(Vector3d northPole, double primeMeridianW)
    {
        var icrfNorth = IersEarthOrientation.GcrsToSimulation.Multiply(new Vector3d(0.0, 0.0, 1.0));
        return AngleInEpochBasis(northPole, icrfNorth.Cross(northPole)) + primeMeridianW;
    }

    /// <summary>Angle (rad, east) of a direction about the pole, from the body's epoch basis.</summary>
    public static double AngleInEpochBasis(Vector3d northPole, Vector3d direction)
    {
        CelestialBody.EpochEquatorialBasis(northPole, out var primeMeridian, out var ninetyEast);
        return System.Math.Atan2(direction.Dot(ninetyEast), direction.Dot(primeMeridian));
    }
}
