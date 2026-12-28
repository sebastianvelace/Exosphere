namespace Exosphere.Simulation.Visual;

using Exosphere.Simulation.Environment;
using Exosphere.Simulation.Math;
using SysMath = System.Math;

/// <summary>
/// Where the star photograph (<c>starmap_milkyway_8k.jpg</c>) shows a direction of the simulation. The map is
/// drawn in galactic coordinates with the centre of the Galaxy in the middle, longitude growing to the left and
/// the south galactic pole on top, so it is a mirror image that the texture coordinates undo.
/// </summary>
public static class StarMap
{
    // North galactic pole and longitude of the north celestial pole in ICRS: ESA SP-1200,
    // The Hipparcos and Tycho Catalogues, vol. 1, eq. 1.5.12.
    private const double PoleRightAscensionDeg = 192.85948;
    private const double PoleDeclinationDeg = 27.12825;
    private const double CelestialPoleLongitudeDeg = 122.93192;

    /// <summary>Simulation frame (J2000 ecliptic) → galactic axes: X the centre, Z the north galactic pole.</summary>
    public static readonly Matrix3x3d SimulationToGalactic = IersEarthOrientation.Multiply(
        IcrsToGalactic(), IersEarthOrientation.Transpose(IersEarthOrientation.GcrsToSimulation));

    /// <summary>Texture coordinates of a unit direction, as <c>star_map_uv</c> of <c>space_sky.gdshader</c>.</summary>
    public static (double U, double V) TextureCoordinates(Vector3d direction)
    {
        Vector3d g = SimulationToGalactic.Multiply(direction);
        return (0.5 - SysMath.Atan2(g.Y, g.X) / (2.0 * SysMath.PI),
            0.5 + SysMath.Asin(SysMath.Clamp(g.Z, -1.0, 1.0)) / SysMath.PI);
    }

    private static Matrix3x3d IcrsToGalactic()
    {
        const double degree = SysMath.PI / 180.0;
        double ra = PoleRightAscensionDeg * degree, dec = PoleDeclinationDeg * degree;
        double longitude = CelestialPoleLongitudeDeg * degree;
        var pole = new Vector3d(SysMath.Cos(dec) * SysMath.Cos(ra), SysMath.Cos(dec) * SysMath.Sin(ra), SysMath.Sin(dec));
        // The celestial pole lies on the meridian of its longitude: that fixes where longitude starts.
        Vector3d towardPole = (new Vector3d(0.0, 0.0, 1.0) - pole * pole.Z).Normalized;
        Vector3d ahead = pole.Cross(towardPole);
        Vector3d centre = towardPole * SysMath.Cos(longitude) - ahead * SysMath.Sin(longitude);
        Vector3d left = pole.Cross(centre);
        return new Matrix3x3d(centre.X, centre.Y, centre.Z, left.X, left.Y, left.Z, pole.X, pole.Y, pole.Z);
    }
}
