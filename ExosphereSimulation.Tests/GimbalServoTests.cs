namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Propulsion;
using Xunit;

/// <summary>Engine position servo of NASA TN D-5869, figure 28: 1/(m₂p² + m₁p + 1).</summary>
public sealed class GimbalServoTests
{
    [Theory]
    [InlineData(0.047, 0.0011)] // S-IC
    [InlineData(0.030, 0.0011)] // S-II
    [InlineData(0.049, 0.0017)] // S-IVB
    [InlineData(0.100, 0.0025)] // critically damped
    [InlineData(0.200, 0.0025)] // overdamped
    public void ASmallStepFollowsTheTransferFunctionAtAnyStepLength(double m1, double m2)
    {
        const double command = 0.05;
        double fine = 0.0, fineRate = 0.0;
        const int substeps = 20_000;
        double h = 0.1 / substeps;
        for (int i = 0; i < substeps; i++) // semi-implicit reference of the same equation
        {
            fineRate += h * (command - fine - m1 * fineRate) / m2;
            fine += h * fineRate;
        }
        foreach (int steps in new[] { 1, 5, 50 })
        {
            double x = 0.0, v = 0.0;
            for (int i = 0; i < steps; i++)
                (x, v) = GimbalServo.Advance(x, v, command, m1, m2, double.PositiveInfinity, 7.0, 0.1 / steps);
            Assert.Equal(fine, x, 5e-6);
            Assert.Equal(fineRate, v, 1e-4);
        }
    }

    [Fact]
    public void AFullDeflectionIsRateLimitedAndNeverPassesTheStop()
    {
        double x = 0.0, v = 0.0, peak = 0.0;
        for (int i = 1; i <= 100; i++)
        {
            double before = x;
            (x, v) = GimbalServo.Advance(x, v, 7.0, 0.049, 0.0017, 8.0, 7.0, 0.02);
            Assert.InRange(x - before, -0.16 - 1e-12, 0.16 + 1e-12);
            peak = Math.Max(peak, x);
        }
        Assert.InRange(peak, 6.99, 7.0);
        Assert.Equal(7.0, x, 1e-3);
    }

    [Fact]
    public void TheEnginesOfTheSaturnVDeclareTheMeasuredResponse()
    {
        var root = SaturnVAscentFlight.DataDirectory();
        foreach (var (file, m1, m2) in new[] { ("f1_as506_1969", 0.047, 0.0011), ("j2_sii_as506_1969", 0.030, 0.0011),
                     ("j2_sivb_as506_1969", 0.049, 0.0017), ("f1_as503_1968", 0.047, 0.0011),
                     ("j2_sii_as503_1968", 0.030, 0.0011), ("j2_sivb_as503_1968", 0.049, 0.0017) })
        {
            var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "engines", file + ".json"))).RootElement;
            Assert.Equal(m1, json.GetProperty("gimbalResponseM1S").GetDouble());
            Assert.Equal(m2, json.GetProperty("gimbalResponseM2S2").GetDouble());
        }
    }

    /// <summary>The part's ratio is the one the feed uses; the engine's is the one with a source.</summary>
    [Fact]
    public void EveryEnginePartBurnsTheMixtureRatioOfItsEngineModel()
    {
        var catalog = Exosphere.Simulation.Construction.PartCatalog.LoadFromDirectory(
            Path.Combine(SaturnVAscentFlight.DataDirectory(), "parts"));
        var different = new List<string>();
        foreach (var part in catalog.AllParts)
        {
            if (part.ResolvedEngineModel is not { } model || part.MixtureRatio <= 0.0) continue;
            if (Math.Abs(part.MixtureRatio - model.MixtureRatioOxidizerToFuel) > 0.005)
                different.Add($"{part.Id}: part {part.MixtureRatio}, engine {model.MixtureRatioOxidizerToFuel}");
        }
        Assert.True(different.Count == 0, string.Join("; ", different));
    }
}
