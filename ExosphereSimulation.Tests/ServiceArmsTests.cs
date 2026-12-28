using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Visual;

namespace Exosphere.Simulation.Tests;

public class ServiceArmsTests
{
    // Corner of the LC-39 tower deck the game draws.
    private static readonly ServiceArmHinge Hinge = new(14.0, 5.0);
    private static readonly string Data = DataDirectory();
    private static readonly PartCatalog Catalog = PartCatalog.LoadFromDirectory(Path.Combine(Data, "parts"));
    private static readonly Dictionary<string, IReadOnlyList<PartDefinition>> Hulls = new();

    [Fact]
    public void ThePadShowsTheArmsOfTMinusTenSeconds()
    {
        Assert.Equal(Enumerable.Range(1, 9), ServiceArms.SaturnV.Select(a => a.Number));
        Assert.Equal([4, 5, 6, 7, 8], ServiceArms.SaturnV
            .Where(a => ServiceArms.SwingFraction(a, double.NegativeInfinity) == 0.0).Select(a => a.Number));
        foreach (var arm in ServiceArms.SaturnV)
            Assert.Equal(arm.RetractSeconds is null ? 1.0 : 0.0, ServiceArms.SwingFraction(arm, 0.0));
    }

    [Theory]
    [InlineData("apollo8_saturn5_as503_1968")]
    [InlineData("apollo11_saturn5_as506_1969")]
    public void TheJoinedTipsStandWithinOneMetreOfTheSkin(string vehicle)
    {
        foreach (var arm in ServiceArms.SaturnV.Where(a => a.RetractSeconds is not null))
            Assert.InRange(Hinge.AxisGapM(arm, 0.0) - SkinRadiusM(vehicle, arm.HeightM), 0.0, 1.0);
    }

    [Fact]
    public void TheArmsTurnSteadilyAndStopAgainstTheTower()
    {
        foreach (var arm in ServiceArms.SaturnV.Where(a => a.RetractSeconds is not null))
        {
            double last = 0.0;
            for (double t = 0.05; t < arm.RetractSeconds; t += 0.05)
            {
                double fraction = ServiceArms.SwingFraction(arm, t);
                Assert.InRange(fraction - last, 0.0, 0.05 / arm.RetractSeconds!.Value / 0.9 + 1e-9);
                last = fraction;
            }
            Assert.Equal(1.0, ServiceArms.SwingFraction(arm, arm.RetractSeconds!.Value), 12);
            // Clear of the fins, the widest thing that rises past them.
            Assert.True(Hinge.AxisGapM(arm, 1.0) > 0.5 * SaturnVExterior.FinSpanM + 1.0);
        }
    }

    [Fact] // liftoff thrust and mass of AS-506: 33.4 MN on 2,938 t
    public void TheRocketRisesPastEveryArmWithoutTouchingIt()
    {
        double rise = 0.0, speed = 0.0;
        const double step = 0.01;
        for (double t = 0.0; t < 15.0; t += step)
        {
            foreach (var arm in ServiceArms.SaturnV)
            {
                // The arm is DepthM tall and the vehicle has already moved up past it.
                double gap = Hinge.AxisGapM(arm, ServiceArms.SwingFraction(arm, t));
                for (double y = -0.5; y <= 0.5; y += 0.5)
                {
                    double skin = SkinRadiusM("apollo11_saturn5_as506_1969", arm.HeightM + y * ServiceArms.DepthM - rise);
                    Assert.True(gap > skin, $"arm {arm.Number} at T+{t:F2} s: arm {gap:F2} m, skin {skin:F2} m");
                }
            }
            speed += (33.4e6 / (2.938e6 - 13_200.0 * t) - 9.80665) * step;
            rise += speed * step;
        }
    }

    /// <summary>Radius of the outer skin at a height of the stacked parts, with fins and fairings.</summary>
    private static double SkinRadiusM(string vehicle, double heightM)
    {
        if (heightM < 0.0) return 0.0;
        if (heightM is >= SaturnVExterior.FinTrailingEdgeM and <= SaturnVExterior.FinRootTopM) return 0.5 * SaturnVExterior.FinSpanM;
        if (heightM < SaturnVExterior.FairingApexM) return 7.0;
        double bottom = 0.0;
        foreach (var part in Hull(vehicle))
        {
            double above = heightM - bottom;
            bottom += part.LengthM;
            if (heightM >= bottom) continue;
            // The stage skirts hide the J-2 engines and the SM its bell; the upper interstage and the SLA are cones.
            if (part.Id.Contains("j2_five")) return 5.05;
            if (part.Id.Contains("j2_sivb")) return 3.3;
            if (part.Id.Contains("sii_sivb_interstage")) return 5.05 + (3.3 - 5.05) * above / part.LengthM;
            if (part.Id.Contains("sla_l")) return 3.3 + (1.955 - 3.3) * above / part.LengthM;
            return System.Math.Max(0.5 * part.DiameterM, 1.955);
        }
        return 0.0;
    }

    private static IReadOnlyList<PartDefinition> Hull(string vehicle)
    {
        if (Hulls.TryGetValue(vehicle, out var hull)) return hull;
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Data, "vehicles", vehicle + ".json")));
        return Hulls[vehicle] = json.RootElement.GetProperty("stackTopToBottom").EnumerateArray().Reverse()
            .Select(p => Catalog[p.GetString()!]).ToList();
    }

    private static string DataDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "data", "parts"))) directory = directory.Parent;
        return Path.Combine(directory!.FullName, "data");
    }
}
