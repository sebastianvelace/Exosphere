using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Visual;

namespace Exosphere.Simulation.Tests;

public class VaporConeTests
{
    [Theory]
    [InlineData(0.0, 0.0)]      // standing on the pad, whatever the planet does underneath
    [InlineData(0.6, 3_000.0)]
    [InlineData(1.6, 11_000.0)]
    [InlineData(1.0, 25_000.0)] // dry air
    public void NoCone_AwayFromHumidTransonicFlight(double mach, double altitudeM) =>
        Assert.Equal(0.0, VaporCone.Strength(mach, altitudeM, 1.0));

    [Fact]
    public void Cone_IsDenseAtTheSpeedOfSoundInHumidAir() =>
        Assert.InRange(VaporCone.Strength(1.0, 5_000.0, 1.0), 0.99, 1.0);

    [Fact]
    public void Cone_NeedsTheHullAlongTheFlow() =>
        Assert.Equal(0.0, VaporCone.Strength(1.0, 5_000.0, 0.3));

    [Theory]
    [InlineData(double.NaN, 0.0, 1.0)]
    [InlineData(1.0, double.PositiveInfinity, 1.0)]
    [InlineData(1.0, 0.0, double.NaN)]
    public void Cone_IsAbsentWithoutAirData(double mach, double altitudeM, double cosine) =>
        Assert.Equal(0.0, VaporCone.Strength(mach, altitudeM, cosine));

    // Station as a fraction of the height, and hull diameter there, off the drawn stack of each launcher. The commercial
    // ones are published lengths: Falcon 9 (70.0 - 13.1 m) / 70.0 m, New Glenn (98.0 - 21.9 m) / 98.0 m, each +-0.01.
    [Theory]
    [InlineData("apollo11_saturn5_as506_1969.json", 0.35, 0.50, 10.06)] // aft of the first/second stage transition
    [InlineData("apollo8_saturn5_as503_1968.json", 0.35, 0.50, 10.06)]
    [InlineData("falcon9_block5_standard_2025.json", 0.803, 0.823, 5.2)]  // base of the fairing
    [InlineData("falcon9_block5_extended_2025.json", 0.74, 0.76, 5.2)]
    [InlineData("newglenn_7x2_public_2026.json", 0.767, 0.787, 7.0)]
    [InlineData("starship_flight7_block2_2025.json", 0.83, 0.86, 9.0)]  // base of the nose cone
    [InlineData("starship_flight12_v3_2026.json", 0.83, 0.86, 9.0)]
    [InlineData("starship_flight15_v3_2026.json", 0.83, 0.86, 9.0)]
    [InlineData("mercury_redstone3_freedom7_1961.json", 0.70, 0.72, 1.89)]
    [InlineData("mercury_atlas6_friendship7_1962.json", 0.71, 0.73, 3.0)]
    [InlineData("gemini8_titan2_1966.json", 0.82, 0.84, 3.05)]
    public void Front_StandsAtTheShoulderOfEveryLauncher(string file, double lowest, double highest, double hullDiameterM)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "data", "parts"))) root = root.Parent;
        string data = Path.Combine(root!.FullName, "data");
        var catalog = PartCatalog.LoadFromDirectory(Path.Combine(data, "parts"));
        var vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(data, "vehicles", file)).Build(catalog).ToVessel("test");

        var (heightM, diameterM) = VaporCone.Front(vessel.Parts);

        Assert.InRange(heightM / vessel.VehicleLength, lowest, highest);
        Assert.InRange(diameterM, 0.95 * hullDiameterM, 1.05 * hullDiameterM);
    }
}
