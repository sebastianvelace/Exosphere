namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Environment;
using Exosphere.Simulation.Flight;
using Xunit;
using Xunit.Abstractions;

/// <summary>Repeat the published sensitivity study, including its fixed draw order
/// and Brownsville sounding. See docs/audits/flight15_fixed_arm_control.md.</summary>
public sealed class Flight15DispersionTests(ITestOutputHelper output)
{
    private sealed record Sample(int Index, double North, double Upstream, double Mass, double Floor, double Slew);

    [Fact]
    [Trait("FidelityGate", "F6")]
    [Trait("GateKind", "historical")]
    public void DatedWindCatchesAtLeast95WithEveryCatchInsideBands()
    {
        string data = SaturnVAscentFlight.DataDirectory();
        var wind = new ProfileWind(EnvironmentProductFile.Load(Path.Combine(data, "..",
            "ExosphereSimulation.Tests", "Fixtures", "flight15_catch", "brownsville_20261113_12z.envbin")));
        var seed = new Random(151215);
        double Draw(double centre, double half) => centre + (2 * seed.NextDouble() - 1) * half;

        // Materialize before parallel evaluation to keep each entry independent of scheduling.
        var samples = Enumerable.Range(0, 100).Select(i => new Sample(i, Draw(1500, 2000), Draw(0, 2000),
            Draw(148000, 8000), Draw(.285, .035), Draw(11.5, 3.5))).ToArray();
        var flights = samples.AsParallel().AsOrdered().WithDegreeOfParallelism(System.Math.Min(10, Environment.ProcessorCount))
            .Select(s => Fly(s, wind, data)).ToArray();
        foreach (var s in samples)
        {
            var f = flights[s.Index];
            output.WriteLine(FormattableString.Invariant(
                $"{s.Index},{s.North:R},{s.Upstream:R},{s.Mass:R},{s.Floor:R},{s.Slew:R},{f.Caught},{f.Outcome},{f.IgnitionMissM:F2},{f.VerticalS:F3},{f.PeakDecelerationMps2:F4},{f.ThreeToTwoS:F3},{f.TwoToOneS:F3},{f.BurnS:F3}"));
        }
        var caught = flights.Where(f => f.Caught).ToArray();
        Assert.All(caught, Flight15FlownLandingBurnTests.AssertFlownBands);
        Assert.InRange(caught.Length, 95, samples.Length);
    }

    private static Flight15FlownLandingBurnTests.FlownBurn Fly(Sample sample, ProfileWind wind, string data) =>
        Flight15FlownLandingBurnTests.Fly(FormattableString.Invariant($"game:{sample.North:R}:{sample.Upstream:R}"),
            60, profile: Flight15Mission.LoadCatchEstimate(data), catalogEdit: catalog =>
            {
                var cluster = catalog.Parts["starship_v3_engines_flight15"];
                cluster.MinThrottle = sample.Floor;
                var model = cluster.ResolvedEngineModels["raptor3-starship-sl-flight15"];
                model.MinimumThrottle = sample.Floor;
                model.GimbalRateDegPerS = sample.Slew;
                model.GimbalAccelerationDegPerS2 = 3 * sample.Slew;
                // Preserve Isp and rated thrust at each pressure endpoint.
                model.PerformanceMap = model.PerformanceMap.Select(p => p.Throttle == 1 ? p : p with
                {
                    Throttle = sample.Floor, ThrustN = p.ThrustN * sample.Floor / p.Throttle
                }).ToList();
            }, prepare: bench =>
            {
                var ship = bench.Ship;
                var dry = ship.Parts.Parts.Where(p => p.Definition.Id.StartsWith("starship_v3_", StringComparison.Ordinal)).ToList();
                double fraction = (sample.Mass - ship.TotalMass) / dry.Sum(p => p.EffectiveMassDry);
                foreach (var part in dry) part.MassDryOffset += fraction * part.EffectiveMassDry;
                Assert.InRange(System.Math.Abs(ship.TotalMass - sample.Mass), 0, 0.01);
                bench.Universe.Bodies.First().Wind = wind;
            });
}
