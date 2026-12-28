namespace ExosphereSimulation.Tests;

using System.IO;
using System.Linq;
using System.Text.Json;
using Exosphere.Simulation;
using Exosphere.Simulation.Math;
using Xunit;

/// <summary>
/// The Starbase map in the pad frame. Both drawing layers used to read the file's northward z as the frame's
/// southward one, so the whole site stood in a mirror: the Control Center 161 m from its place.
/// </summary>
public sealed class SiteMapTests
{
    // Centroids of the outlines in OpenStreetMap, https://www.openstreetmap.org/way/<id>, read 2026-12-27.
    [Theory]
    [InlineData("893790338", 25.9979220, -97.1574637)]  // Control Center
    [InlineData("968227813", 25.9961268, -97.1547360)]  // Integration Tower 1
    [InlineData("1207227015", 25.9970461, -97.1580666)] // Integration Tower 2
    public void AFeaturePlacedInThePadFrameStandsAtItsMappedCoordinates(string id, double latitude, double longitude)
    {
        var earth = CelestialBody.LoadFromJson(Data("bodies", "earth.json"));
        foreach (string siteId in new[] { "starbase", "starbase_pad2" })
        {
            var site = LaunchSite.LoadFromJson(Data("launch_sites", siteId + ".json"));
            var feature = Map().CentredOn(site.Latitude, site.Longitude).Features.Single(f => f.Id == id);
            // The frame the pad node takes its axes from, so this is where the player sees the feature.
            var frame = site.GetLocalFrame(earth);
            var position = site.GetPosition(earth)
                + frame.East * feature.Centre.EastM + frame.South * feature.Centre.SouthM;
            var expected = earth.GetSurfacePosition(latitude, longitude, site.Altitude);

            // 0.6 m of it is the 0.3 % by which the file's metres per degree of latitude are too long here.
            Assert.InRange((position - expected).Magnitude, 0.0, 1.0);
        }
    }

    [Fact]
    public void TheControlCenterIsNorthOfTheOriginAndTowerOneSouth()
    {
        var map = Map();
        Assert.True(map.Features.Single(f => f.Name == "Control Center").Centre.NorthM > 75.0);
        Assert.True(map.Features.Single(f => f.Name == "Starbase Integration Tower 1").Centre.NorthM < -115.0);
    }

    [Fact]
    public void EveryFeatureKeepsTheFilesValuesAsLatitudeAndLongitude()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Data("launch_sites", "starbase_openmap.json")));
        var raw = file.RootElement.GetProperty("features").EnumerateArray().ToArray();
        var map = Map();
        var moved = map.CentredOn(25.9976, -97.1573);
        Assert.Equal(raw.Length, map.Features.Count);
        for (int i = 0; i < raw.Length; i++)
        {
            if (!raw[i].TryGetProperty("x", out var x)) continue;
            var (latitude, longitude) = map.ToGeodetic(map.Features[i].Centre);
            Assert.Equal(raw[i].GetProperty("z").GetDouble(), (latitude - 25.9972) * 111_132.92, 3);
            Assert.Equal(x.GetDouble(),
                (longitude + 97.1566) * 111_412.84 * System.Math.Cos(25.9972 * MathUtils.DEG_TO_RAD), 3);
            var again = moved.ToGeodetic(moved.Features[i].Centre);
            Assert.Equal(latitude, again.Latitude, 9);
            Assert.Equal(longitude, again.Longitude, 9);
        }
    }

    [Theory]
    [InlineData("starbase", "Starbase Integration Tower 1", 20.0, 40.0)]
    [InlineData("starbase_pad2", "Starbase Integration Tower 2", 20.0, 40.0)]
    public void EachMountStandsBesideItsMappedTower(string site, string tower, double nearestM, double farthestM)
    {
        var map = Map();
        var pad = LaunchSite.LoadFromJson(Data("launch_sites", site + ".json"));
        var mount = map.ToLocal(pad.MountLatitude, pad.MountLongitude);
        var centre = map.Features.Single(f => f.Name == tower).Centre;
        double distance = System.Math.Sqrt(System.Math.Pow(mount.EastM - centre.EastM, 2)
            + System.Math.Pow(mount.NorthM - centre.NorthM, 2));
        Assert.InRange(distance, nearestM, farthestM);
    }

    [Fact]
    public void OnlyPadTwoLaunchesAwayFromTheMountItIsDrawnOn()
    {
        foreach (var site in LaunchSite.LoadAllFromDirectory(Data("launch_sites")).Values)
        {
            bool same = site.Latitude == site.MountLatitude && site.Longitude == site.MountLongitude;
            Assert.Equal(site.Id != "starbase_pad2", same);
        }
    }

    [Fact]
    public void MappedTanksRunNorthNorthEastAndDoNotShareSpace()
    {
        var tanks = Map().Features.Where(f => f.Kind == "tank").OrderBy(f => f.Centre.EastM).ToArray();
        Assert.Equal(18, tanks.Length);
        for (int i = 0; i < tanks.Length; i++)
        {
            // 13 degrees east of north: long sides of ways 1240890702, 1352374668 and 1002874660.
            Assert.InRange(tanks[i].LongAxisHeadingDeg, 12.0, 14.0);
            if (i == 0) continue;
            double heading = tanks[i].LongAxisHeadingDeg * MathUtils.DEG_TO_RAD;
            double apart = (tanks[i].Centre.EastM - tanks[i - 1].Centre.EastM) * System.Math.Cos(heading)
                + (tanks[i].Centre.SouthM - tanks[i - 1].Centre.SouthM) * System.Math.Sin(heading);
            Assert.True(apart > 0.5 * (tanks[i].DiameterM + tanks[i - 1].DiameterM), $"{tanks[i - 1].Id} {tanks[i].Id} {apart:F2}");
        }
    }

    [Fact]
    public void DistanceToAnOutlineIsZeroInsideIt()
    {
        var reclaim = Map().Features.Single(f => f.Name == "CH4 Reclaim");
        Assert.Equal(0.0, reclaim.DistanceFrom(reclaim.Centre));
        Assert.InRange(reclaim.DistanceFrom(default), 2.0, 5.0);
        Assert.True(Map().Features.Single(f => f.Name == "Megabunker").DistanceFrom(default) > 60.0);
    }

    private static SiteMap Map() => SiteMap.Parse(File.ReadAllText(Data("launch_sites", "starbase_openmap.json")));

    private static string Data(params string[] parts)
    {
        var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "data", "bodies"))) dir = dir.Parent;
        return Path.Combine(new[] { dir!.FullName, "data" }.Concat(parts).ToArray());
    }
}
