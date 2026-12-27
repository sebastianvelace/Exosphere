namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Persistence;

public sealed class SavedLaunchSiteTests
{
    private static readonly string Data = FindDataDirectory();

    public static TheoryData<string> EarthSites()
    {
        var data = new TheoryData<string>();
        foreach (var id in LaunchSite.LoadAllFromDirectory(Path.Combine(Data, "launch_sites")).Keys.Order())
            data.Add(id);
        return data;
    }

    [Fact]
    public void ASaveKeepsItsPadAndProfile()
    {
        var save = SaveGameV2Json.DeserializeOrMigrate(SaveGameV2Json.Serialize(
            new SaveGameV2 { LaunchSiteId = "kennedy", FlightProfileId = "falcon9-block5-ascent" }));

        Assert.Equal("falcon9-block5-ascent", save.FlightProfileId);
        // The recorded pad wins over the mission's.
        Assert.Equal("kennedy", Resolve(save, "cape_canaveral_lc5"));
    }

    [Theory]
    [MemberData(nameof(EarthSites))]
    public void AnOlderSaveFindsThePadItsVesselStandsOn(string siteId)
    {
        const double time = 5_000.0;
        var universe = Universe.LoadFromDataDirectory(Data);
        universe.SetSimulationTime(time);
        var earth = universe.GetBody("earth")!;
        var pad = LaunchSite.LoadAllFromDirectory(Path.Combine(Data, "launch_sites"))[siteId]
            .GetPosition(earth, time);
        var vessel = new Vessel("held")
        {
            Position = pad + earth.GetGeodeticUp(pad) * 30.0,
            ReferenceBodyId = "earth",
            IsGroundHeld = true,
        };
        universe.AddVessel(vessel);
        universe.SetActiveVessel(vessel.Id);
        var save = SaveGameV2Codec.Capture(universe);

        Assert.Null(save.LaunchSiteId);
        Assert.Equal(siteId, Resolve(save, null));
        // A mission says more than the ground does.
        Assert.Equal("cape_canaveral_lc19", Resolve(save, "cape_canaveral_lc19"));

        save.Vessels[0].IsGroundHeld = false;
        Assert.Null(Resolve(save, null));
    }

    private static string? Resolve(SaveGameV2 save, string? missionSite) => SavedLaunchSite.Resolve(save,
        Universe.LoadFromDataDirectory(Data),
        LaunchSite.LoadAllFromDirectory(Path.Combine(Data, "launch_sites")), missionSite);

    private static string FindDataDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "data", "launch_sites")))
            directory = directory.Parent;
        return Path.Combine(directory!.FullName, "data");
    }
}
