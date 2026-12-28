namespace Exosphere.Tests;

using Exosphere.Simulation.Environment;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Visual;
using Xunit;

public sealed class StarMapTests
{
    // Right ascension (h) and declination (deg) of ICRS J2000, and the centre of the star in
    // assets/textures/starmap_milkyway_8k.jpg: centroid of its pixels above half its peak, 8192 x 4096.
    [Theory]
    [InlineData("Sirius", 6.7525, -16.716, 7116.6, 1844.5)]
    [InlineData("Canopus", 6.3992, -52.696, 6342.1, 1472.1)]
    [InlineData("Arcturus", 14.2610, 19.182, 3753.5, 3621.0)]
    [InlineData("Vega", 18.6156, 38.784, 2559.8, 2486.0)]
    [InlineData("Capella", 5.2782, 45.998, 395.9, 2151.5)]
    [InlineData("Rigel", 5.2423, -8.202, 7526.2, 1473.0)]
    [InlineData("Procyon", 7.6550, 5.225, 7424.2, 2343.8)]
    [InlineData("Betelgeuse", 5.9195, 7.407, 7741.1, 1843.4)]
    [InlineData("Achernar", 1.6286, -57.237, 5666.6, 711.1)]
    [InlineData("Altair", 19.8464, 8.868, 3009.0, 1845.8)]
    [InlineData("Aldebaran", 4.5987, 16.509, 8169.7, 1586.7)]
    [InlineData("Antares", 16.4901, -26.432, 4279.4, 2391.3)]
    [InlineData("Spica", 13.4199, -11.161, 5095.0, 3204.7)]
    [InlineData("Pollux", 7.7553, 28.026, 7913.1, 2579.9)]
    [InlineData("Fomalhaut", 22.9608, -29.622, 3630.1, 572.1)]
    [InlineData("Deneb", 20.6905, 45.280, 2176.9, 2094.4)]
    [InlineData("Regulus", 10.1395, 11.967, 7136.0, 3159.9)]
    [InlineData("Polaris", 2.5303, 89.264, 1290.2, 2650.5)]
    public void ABrightStarIsDrawnWithinATenthOfADegreeOfItsCataloguePlace(
        string star, double rightAscensionH, double declinationDeg, double pixelX, double pixelY)
    {
        double ra = rightAscensionH * System.Math.PI / 12.0, dec = declinationDeg * System.Math.PI / 180.0;
        Vector3d direction = IersEarthOrientation.GcrsToSimulation.Multiply(new Vector3d(
            System.Math.Cos(dec) * System.Math.Cos(ra), System.Math.Cos(dec) * System.Math.Sin(ra), System.Math.Sin(dec)));

        (double u, double v) = StarMap.TextureCoordinates(direction);

        double northSouth = (v * 4096.0 - pixelY) * 360.0 / 8192.0;
        double turns = u - pixelX / 8192.0;
        double eastWest = (turns - System.Math.Round(turns)) * 360.0 * System.Math.Sin(v * System.Math.PI);
        double error = System.Math.Sqrt(northSouth * northSouth + eastWest * eastWest);
        Assert.True(error < 0.1, $"{star} is {error:F3} deg from its place");
    }

    [Fact]
    public void TheSkyIsTurnedAndNeverMirrored()
    {
        var m = StarMap.SimulationToGalactic;
        Assert.Equal(1.0, m.Determinant, 12);
        // The centre of the Galaxy, Sagittarius A*, is in the middle of the map.
        double ra = 17.76112 * System.Math.PI / 12.0, dec = -29.00781 * System.Math.PI / 180.0;
        (double u, double v) = StarMap.TextureCoordinates(IersEarthOrientation.GcrsToSimulation.Multiply(new Vector3d(
            System.Math.Cos(dec) * System.Math.Cos(ra), System.Math.Cos(dec) * System.Math.Sin(ra), System.Math.Sin(dec))));
        Assert.Equal(0.5, u, 3);
        Assert.Equal(0.5, v, 3);
    }

    [Fact]
    public void TheSkyShaderReadsTheMapAsItIsDrawn()
    {
        var root = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (!System.IO.File.Exists(System.IO.Path.Combine(root.FullName, "Exosphere.csproj"))) root = root.Parent!;
        string shader = System.IO.File.ReadAllText(
            System.IO.Path.Combine(root.FullName, "assets", "shaders", "space_sky.gdshader"));
        Assert.Contains("vec3 g = world_to_galactic * direction;", shader);
        Assert.Contains("0.5 - atan(g.y, g.x) / (2.0 * PI)", shader);
        Assert.Contains("0.5 + asin(clamp(g.z, -1.0, 1.0)) / PI", shader);
        Assert.Contains("textureGrad(star_tex, star_uv,", shader);
    }
}
