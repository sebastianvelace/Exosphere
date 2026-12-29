namespace Exosphere.Simulation.Navigation;

using Exosphere.Simulation.Math;

/// <summary>
/// What a landing asks of the arrival at the Moon: when to be at perilune, so that the revolution of
/// the landing meets the site at its hour, and an orbit whose plane contains the site by then.
/// </summary>
/// <param name="ArrivalTime">Epoch of the perilune (s).</param>
/// <param name="SiteDirection">Direction from the Moon's centre to the site at the landing, in the inertial frame.</param>
public readonly record struct LunarArrivalTarget(double ArrivalTime, Vector3d SiteDirection)
{
    /// <summary>Distance off the aim (m) at which it is taken as met: 0.1° of plane, some seconds of arrival.</summary>
    public const double ToleranceM = 8_000.0;

    /// <param name="moon">The Moon.</param>
    /// <param name="latitudeDeg">Selenographic latitude of the site (deg).</param>
    /// <param name="longitudeDeg">Selenographic east longitude of the site (deg).</param>
    /// <param name="landingTime">Epoch of the landing (s).</param>
    /// <param name="arrivalTime">Epoch of the perilune (s).</param>
    public static LunarArrivalTarget For(CelestialBody moon, double latitudeDeg, double longitudeDeg,
        double landingTime, double arrivalTime)
    {
        ArgumentNullException.ThrowIfNull(moon);
        return new(arrivalTime,
            (moon.GetSurfacePositionAtTime(latitudeDeg, longitudeDeg, landingTime) - moon.Position).Normalized);
    }

    /// <summary>
    /// Out-of-plane part of a miss vector of length <paramref name="whole"/> (axes of
    /// <see cref="CoastPassage.MissVector"/>) that puts the site in the plane of the passage: that
    /// plane holds the approach asymptote and the site.
    /// </summary>
    /// <param name="side">Sign of the in-plane part: which way the passage turns.</param>
    internal double OutOfPlaneMiss(in CoastPassage passage, Vector3d normal, double side, double whole)
    {
        var (beside, across) = passage.MissAxes(normal);
        double inPlane = SiteDirection.Dot(beside), outOfPlane = SiteDirection.Dot(across);
        return side * (inPlane < 0.0 ? -1.0 : 1.0) * whole * outOfPlane
            / System.Math.Sqrt(inPlane * inPlane + outOfPlane * outOfPlane);
    }
}
