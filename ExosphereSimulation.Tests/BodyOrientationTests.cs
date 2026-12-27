namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Math;
using Xunit;

/// <summary>
/// Which face a body turns to Earth and the Sun, against JPL Horizons (observer tables,
/// quantities 14 and 15, TT, read 2026-12-26). The same rotating basis places landing sites,
/// evaluates the lunar gravity field and orients the globes the game draws.
/// </summary>
public sealed class BodyOrientationTests
{
    /// <summary>Sub-Earth and sub-solar points of the Moon (MOON_ME, east positive), a week apart.</summary>
    [Theory]
    [InlineData("apollo11_1969.json", 1969, 7, 16, 357.612924, -4.665954, 162.108326, 1.377561)]
    [InlineData("apollo11_1969.json", 1969, 7, 23, 352.655744, 4.545620, 76.454493, 1.257577)]
    [InlineData("apollo11_1969.json", 1969, 7, 30, 3.614622, 3.628723, 351.087526, 1.103783)]
    [InlineData("apollo8_1968.json", 1969, 8, 6, 6.080336, -5.959516, 265.673826, 0.969895)]
    [InlineData("apollo8_1968.json", 1969, 8, 13, 357.630259, -3.811743, 180.008349, 0.861857)]
    public void DatedMoonTurnsTheFaceOfTheDate(string missionFile, int year, int month, int day,
        double earthLongitude, double earthLatitude, double sunLongitude, double sunLatitude)
    {
        var universe = Universe.LoadFromDataDirectory(DataDirectory());
        var mission = MissionDefinition.LoadFromJson(Path.Combine(DataDirectory(), "missions", missionFile));
        Assert.True(MissionEnvironment.Apply(universe, mission, DataDirectory()));
        universe.SetCurrentTime(SecondsFromJ2000(year, month, day, 0));
        AssertSubPoint(universe, "earth", earthLongitude, earthLatitude);
        AssertSubPoint(universe, "sun", sunLongitude, sunLatitude);
    }

    private static void AssertSubPoint(Universe universe, string observerId, double longitude, double latitude)
    {
        universe.GetBody("moon")!.GetGeodeticCoordinatesAtTime(universe.GetBody(observerId)!.Position,
            universe.CurrentTime, out double lat, out double lon, out _);
        Assert.InRange(System.Math.IEEERemainder(lon - longitude, 360.0), -0.1, 0.1);
        Assert.InRange(lat - latitude, -0.1, 0.1);
    }

    [Fact]
    public void UndatedMoonKeepsItsNearSideToEarth()
    {
        var universe = Universe.LoadFromDataDirectory(DataDirectory());
        var moon = universe.GetBody("moon")!;
        var earth = universe.GetBody("earth")!;
        double largest = 0.0, longitudeSum = 0.0;
        const int samples = 4000;
        for (int i = 0; i < samples; i++)
        {
            universe.SetCurrentTime(i * 86_400.0 * 5.0); // 55 years
            moon.GetGeodeticCoordinatesAtTime(earth.Position, universe.CurrentTime,
                out double latitude, out double longitude, out _);
            double fromCentre = System.Math.Acos(System.Math.Cos(latitude * MathUtils.DEG_TO_RAD)
                * System.Math.Cos(longitude * MathUtils.DEG_TO_RAD)) * MathUtils.RAD_TO_DEG;
            largest = System.Math.Max(largest, fromCentre);
            longitudeSum += longitude;
        }
        Assert.InRange(largest, 6.0, 10.0); // the optical librations, no more
        Assert.InRange(longitudeSum / samples, -0.2, 0.2);
    }

    /// <summary>
    /// Mars seen from the Sun (IAU_MARS, west positive, planetodetic) over thirty years. Horizons
    /// reports the point seen, which the surface turned to the Sun one light time before.
    /// </summary>
    [Theory]
    [InlineData(0, 35.736074, -25.373993, 1.39120347399588)]
    [InlineData(3650, 157.804424, 12.609404, 1.62568541217006)]
    [InlineData(7300, 292.181132, 20.178781, 1.59471920455487)]
    [InlineData(10950, 51.827396, -23.502964, 1.38158396209360)]
    public void MarsTurnsItsPublishedMeridianToTheSun(double days, double westLongitude,
        double planetodeticLatitude, double distanceAu)
    {
        const double lightSecondsPerAu = 499.004784, polarOverEquatorial = 3376.2 / 3396.19;
        var universe = Universe.LoadFromDataDirectory(DataDirectory());
        universe.UseDatedEphemeris(DataDirectory());
        universe.SetCurrentTime(days * 86_400.0 - distanceAu * lightSecondsPerAu);
        universe.GetBody("mars")!.GetGeodeticCoordinatesAtTime(universe.GetBody("sun")!.Position,
            universe.CurrentTime, out double latitude, out double longitude, out _);
        double planetocentric = System.Math.Atan(polarOverEquatorial * polarOverEquatorial
            * System.Math.Tan(planetodeticLatitude * MathUtils.DEG_TO_RAD)) * MathUtils.RAD_TO_DEG;
        Assert.InRange(System.Math.IEEERemainder(longitude + westLongitude, 360.0), -0.1, 0.1);
        Assert.InRange(latitude - planetocentric, -0.1, 0.1);
    }

    private static double SecondsFromJ2000(int year, int month, int day, int hour) =>
        (new DateTime(year, month, day, hour, 0, 0) - new DateTime(2000, 1, 1, 12, 0, 0)).TotalSeconds;

    private static string DataDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "data", "bodies")))
            directory = directory.Parent;
        return Path.Combine(directory!.FullName, "data");
    }
}
