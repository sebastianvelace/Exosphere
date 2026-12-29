using Exosphere.Simulation.Data;
using Exosphere.Simulation.Visual;

namespace Exosphere.Simulation.Tests;

/// <summary>The drawn flight effects hold exactly the numbers their records vouch for.</summary>
public class FlightEffectsProvenanceTests
{
    public static TheoryData<string, string, double> CodeConstants() => new()
    {
        { "capsule-shock-layer", "standOffPerDiameter", CapsuleShock.StandOffPerDiameter },
        { "surface-dust", "onsetHeightM", SurfaceDust.OnsetHeightM },
        { "surface-dust", "referenceThrustN", SurfaceDust.ReferenceThrustN },
        { "surface-dust", "sheetAngleDeg", SurfaceDust.SheetAngleDeg },
        { "surface-dust", "grainSpeedMps", SurfaceDust.GrainSpeedMps },
        { "launch-cloud", "referenceFlowKgS", LaunchCloud.ReferenceFlowKgS },
        { "launch-cloud", "waterBoiledPerExhaustKg", LaunchCloud.WaterBoiledPerExhaustKg },
        { "night-illumination", "DirectSunLux", NightIllumination.DirectSunLux },
        { "night-illumination", "FullMoonLux", NightIllumination.FullMoonLux },
        { "night-illumination", "MoonlessSkyLux", NightIllumination.MoonlessSkyLux },
        { "night-illumination", "CityCentreLuminance", NightIllumination.CityCentreLuminance },
        { "night-illumination", "NightGain", NightIllumination.NightGain },
        { "lunar-relief", "EquilibriumCoefficient", LunarRelief.EquilibriumCoefficient },
        { "lunar-relief", "ProductionCoefficient", LunarRelief.ProductionCoefficient },
        { "lunar-relief", "ProductionSlope", LunarRelief.ProductionSlope },
        { "lunar-relief", "ShallowestDepthRatio", LunarRelief.ShallowestDepthRatio },
        { "lunar-relief", "DeepestDepthRatio", LunarRelief.DeepestDepthRatio },
        { "lunar-relief", "RimPerDepth", LunarRelief.RimPerDepth },
        { "lunar-relief", "BlanketRadii", LunarRelief.BlanketRadii },
    };

    [Theory]
    [MemberData(nameof(CodeConstants))]
    public void CodeConstantMatchesItsProvenanceRecord(string dataId, string field, double codeValue) =>
        Assert.Equal(codeValue, Records().Require(dataId, field).Value);

    [Fact]
    public void DelugeOfEveryPadMatchesItsProvenanceRecord()
    {
        var records = Records();
        var pads = LaunchSite.LoadAllFromDirectory(Path.Combine(DataDirectory(), "launch_sites")).Values
            .Where(pad => pad.DelugeWaterKgS > 0.0).ToArray();
        Assert.Equal(4, pads.Length);
        Assert.All(pads, pad => Assert.Equal(pad.DelugeWaterKgS,
            records.Require("launch-site-" + pad.Id, "deluge_water_kg_s").Value));
    }

    private static DataProvenanceRegistry Records() =>
        DataProvenanceRegistry.LoadFromDirectory(Path.Combine(DataDirectory(), "provenance"));

    private static string DataDirectory()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "data", "provenance"))) root = root.Parent;
        return Path.Combine(root!.FullName, "data");
    }
}
