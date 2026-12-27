using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Visual;

namespace Exosphere.Simulation.Tests;

public class LaunchCloudTests
{
    private static readonly string Data = DataDirectory();
    private static readonly PartCatalog Catalog = PartCatalog.LoadFromDirectory(Path.Combine(Data, "parts"));

    [Fact] // the shape was set on its frames
    public void Flight14_KeepsItsCloud() =>
        Assert.InRange(CloudScale("super_heavy_v3_booster_flight12", "starbase_pad2"), 0.99, 1.01);

    [Fact]
    public void Redstone_RaisesUnderATenthOfTheCloudOfASaturnV()
    {
        double redstone = VolumeM3(CloudScale("redstone_a7_engine_mr3", "cape_canaveral_lc5"), 8.0);
        double saturn = VolumeM3(CloudScale("saturn5_f1_five_sic_as506", "kennedy"), 8.0);
        Assert.InRange(redstone / saturn, 0.001, 0.1);
    }

    [Fact]
    public void Volume_GrowsWithTheFlowOfExhaustAndOfWater()
    {
        double last = 0.0;
        foreach (var (exhaust, water) in new[] { (100.0, 0.0), (700.0, 0.0), (2_700.0, 0.0), (2_700.0, 2_839.0),
            (13_000.0, 2_839.0), (13_000.0, 22_700.0), (28_500.0, 22_700.0) })
        {
            double volume = VolumeM3(LaunchCloud.Scale(exhaust, water), 8.0);
            Assert.True(volume > last, $"{exhaust} + {water} kg/s: {volume} after {last} m3");
            last = volume;
        }
    }

    [Fact] // a small engine cannot boil the deluge of a large pad
    public void Water_CountsOnlyWhereTheExhaustBoilsIt() =>
        Assert.Equal(LaunchCloud.Scale(165.0, 660.0), LaunchCloud.Scale(165.0, 22_700.0), 12);

    [Theory]
    [InlineData(1.0)]
    [InlineData(8.0)]
    [InlineData(60.0)]
    public void Cloud_LiesAlongTheWayTheExhaustLeaves(double age)
    {
        var lobes = Enumerable.Range(0, LaunchCloud.LobeCount).Select(i => LaunchCloud.LobeAt(i, 1.0, age))
            .Where(lobe => lobe.Fill > 0.01).ToArray();
        double along = lobes.Sum(l => l.AlongM * l.AlongM), across = lobes.Sum(l => l.AcrossM * l.AcrossM);
        double cross = lobes.Sum(l => l.AlongM * l.AcrossM);
        double axisDeg = 0.5 * System.Math.Atan2(2.0 * cross, along - across) * 180.0 / System.Math.PI;
        Assert.InRange(axisDeg, -10.0, 10.0);
        Assert.Contains(lobes, lobe => lobe.AlongM < 0.0);
        Assert.Contains(lobes, lobe => lobe.AlongM > 0.0);
    }

    private static double CloudScale(string enginePart, string site)
    {
        Assert.True(Catalog.TryGet(enginePart, out var engines));
        return LaunchCloud.Scale(engines.ThrustSL / (engines.IspSL * 9.80665),
            LaunchSite.LoadFromJson(Path.Combine(Data, "launch_sites", site + ".json")).DelugeWaterKgS);
    }

    private static double VolumeM3(double scale, double age) =>
        Enumerable.Range(0, LaunchCloud.LobeCount).Select(i => LaunchCloud.LobeAt(i, scale, age))
            .Sum(lobe => lobe.Fill * System.Math.PI / 6.0 * lobe.LengthM * lobe.HeightM * lobe.WidthM);

    private static string DataDirectory()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "data", "parts"))) root = root.Parent;
        return Path.Combine(root!.FullName, "data");
    }
}
