namespace ExosphereSimulation.Tests;

using System.Text.Json;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Environment;
using Exosphere.Simulation.Flight;
using Xunit;
using Xunit.Abstractions;

/// <summary>Repeat the published sensitivity study, including its fixed draw order
/// and Brownsville sounding. See docs/audits/flight15_fixed_arm_control.md.</summary>
public sealed class Flight15DispersionTests(ITestOutputHelper output)
{
    private static readonly string? Campaign = System.Environment.GetEnvironmentVariable("EXOSPHERE_VERIFY_FLIGHT15");
    internal static string Fixture(string data, string name) =>
        Path.Combine(data, "..", "ExosphereSimulation.Tests", "Fixtures", "flight15_catch", name);

    internal static ProfileWind Sounding(string data, int day) =>
        new(EnvironmentProductFile.Load(Fixture(data, $"brownsville_202611{day}_12z.envbin")));

    internal sealed record Sample(int Index, double North, double Upstream, double Mass, double Floor, double Slew);

    // Pair the same arrival draws across rates. Keep each weather/rate cell
    // separate so an early failure cannot hide later outcomes.
    public static IEnumerable<object[]> Campaigns()
    {
        if (Campaign is "fresh" or "fresh-held")
        {
            // Independent draws for every cell. Keep the paired historical
            // matrix below for direct comparisons of integration rates.
            foreach (int day in new[] { 12, 13, 14 })
            foreach (int rate in new[] { 50, 60, 120 })
                yield return new object[] { day, 17120000 + day * 1000 + rate, rate };
            yield break;
        }

        yield return new object[] { 13, 151215, 60 };
        if (Campaign is not ("1" or "held")) yield break;
        foreach (var (day, seed) in new[] { (12, 261112), (14, 261114) })
        foreach (int hz in new[] { 50, 60, 120 })
            yield return new object[] { day, seed, hz };
    }

    [Theory]
    [MemberData(nameof(Campaigns))]
    [Trait("FidelityGate", "F6")]
    [Trait("GateKind", "historical")]
    public void DatedWindCatchesAtLeast95WithEveryCatchInsideBands(int day, int seedValue, int hz)
    {
        string data = SaturnVAscentFlight.DataDirectory();
        var wind = Sounding(data, day);
        var samples = Samples(seedValue);
        string fixture = Fixture(data, "held_start.json");
        var flights = samples.AsParallel().AsOrdered().WithDegreeOfParallelism(System.Math.Min(10, Environment.ProcessorCount))
            .Select(s => Fly(s, wind, data, hz,
                Campaign is "held" or "fresh-held" ? TowerCatchBurnDefinition.LoadFromJson(fixture) : null)).ToArray();
        foreach (var s in samples)
        {
            var f = flights[s.Index];
            output.WriteLine(FormattableString.Invariant(
                $"{day},{seedValue},{hz},{s.Index},{s.North:R},{s.Upstream:R},{s.Mass:R},{s.Floor:R},{s.Slew:R},{f.Caught},{f.Outcome},{f.IgnitionMissM:F2},{f.VerticalS:F3},{f.PeakDecelerationMps2:F4},{f.ThreeToTwoS:F3},{f.TwoToOneS:F3},{f.BurnS:F3},{f.HoldEndS:R},{f.PitchUpStartS:R},{f.SurfaceSpeedRiseMps:R},{f.SurfacePeakMps2:R}"));
        }
        var caught = flights.Where(f => f.Caught).ToArray();
        output.WriteLine($"day={day} seed={seedValue} Hz={hz} caught={caught.Length}/{samples.Length}");
        Assert.All(caught, f =>
        {
            Flight15FlownLandingBurnTests.AssertFlownBands(f);
            if (Campaign is not ("1" or "held" or "fresh" or "fresh-held")) return;
            AssertStart(f);
        });
        Assert.InRange(caught.Length, 95, samples.Length);
    }

    internal static Sample[] Samples(int seedValue)
    {
        var seed = new Random(seedValue);
        double Draw(double centre, double half) => centre + (2 * seed.NextDouble() - 1) * half;

        // Materialize before parallel evaluation to keep each entry independent of scheduling.
        return Enumerable.Range(0, 100).Select(i => new Sample(i, Draw(1500, 2000), Draw(0, 2000),
            Draw(148000, 8000), Draw(.285, .035), Draw(11.5, 3.5))).ToArray();
    }

    [Fact]
    [Trait("FidelityGate", "F6")]
    [Trait("GateKind", "analytic")]
    public void HeldGuidanceRejectsInvalidTimingAndTrim()
    {
        var profile = TowerCatchBurnDefinition.LoadFromJson(
            Fixture(SaturnVAscentFlight.DataDirectory(), "held_start.json"));
        Assert.NotNull(profile.DriftGuidance?.WindEntry?.WindStart);
        double hold = profile.IgnitionHoldThrottle;
        profile.IgnitionHoldThrottle = 1;
        Assert.Throws<InvalidDataException>(profile.Validate);
        profile.IgnitionHoldThrottle = hold;
        double start = profile.HeldSteeringStartS;
        profile.HeldSteeringStartS = profile.IgnitionHoldSeconds;
        Assert.Throws<InvalidDataException>(profile.Validate);
        profile.HeldSteeringStartS = profile.IgnitionHoldSeconds + 1;
        Assert.Throws<InvalidDataException>(profile.Validate);
        profile.HeldSteeringStartS = start;
        profile.HeldTrimDepthM = 0;
        Assert.Throws<InvalidDataException>(profile.Validate);

        var game = Flight15Mission.LoadCatchEstimate(SaturnVAscentFlight.DataDirectory());
        game.SlowSlewDisturbanceTimeConstantS = double.NaN;
        Assert.Throws<InvalidDataException>(game.Validate);
    }

    [Fact]
    [Trait("FidelityGate", "F6")]
    [Trait("GateKind", "analytic")]
    public void HeldWindCalibrationHasProvenance()
    {
        string data = SaturnVAscentFlight.DataDirectory();
        var registry = DataProvenanceRegistry.LoadFromDirectory(Path.Combine(data, "provenance"));
        using var profile = JsonDocument.Parse(File.ReadAllText(Fixture(data, "held_start.json")));
        var id = profile.RootElement.GetProperty("id").GetString()!;
        var entry = profile.RootElement.GetProperty("driftGuidance").GetProperty("windEntry");
        const string prefix = "driftGuidance.windEntry.";
        foreach (var field in new[] { "reverseLeadM", "reverseAcrossM" })
            Assert.Equal(registry.Require(id, prefix + field).Value!.Value, entry.GetProperty(field).GetDouble());
        foreach (var field in entry.GetProperty("windStart").EnumerateObject())
            Assert.Equal(registry.Require(id, prefix + "windStart." + field.Name).Value!.Value,
                field.Value.GetDouble());
    }

    [Theory]
    [InlineData(12, 0)]
    [InlineData(12, 7)]
    [InlineData(14, 1)]
    [Trait("FidelityGate", "F6")]
    [Trait("GateKind", "historical")]
    public void ProjectedArmApproachFromEntryMeetsCombinedBands(int day, int index)
    {
        string data = SaturnVAscentFlight.DataDirectory();
        var profile = TowerCatchBurnDefinition.LoadFromJson(Fixture(data, "held_start.json"));
        var flight = Fly(Samples(151215)[index], Sounding(data, day), data, 60, profile);
        output.WriteLine(flight.ToString());
        Flight15FlownLandingBurnTests.AssertFlownBands(flight);
        AssertStart(flight);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(44)]
    [InlineData(75)]
    [Trait("FidelityGate", "F6")]
    [Trait("GateKind", "historical")]
    public void HeldStartFromEntryLimitsSpeedRise(int index)
    {
        string data = SaturnVAscentFlight.DataDirectory();
        var wind = Sounding(data, 13);
        var profile = TowerCatchBurnDefinition.LoadFromJson(Fixture(data, "held_start.json"));
        var f = Fly(Samples(151215)[index], wind, data, 60, profile);
        output.WriteLine(f.ToString());
        Flight15FlownLandingBurnTests.AssertFlownBands(f);
        AssertStart(f);
    }

    internal static void AssertStart(Flight15FlownLandingBurnTests.FlownBurn f)
    {
        Assert.InRange(f.HoldEndS, 3, 3.75);
        Assert.InRange(f.PitchUpStartS, 3, 3.75);
        Assert.InRange(f.SurfaceSpeedRiseMps, 0, 1);
        Assert.InRange(f.SurfacePeakMps2, 0, 15);
    }

    internal static Flight15FlownLandingBurnTests.FlownBurn Fly(Sample sample, ProfileWind wind, string data, int hz,
        TowerCatchBurnDefinition? profile = null, Action<Flight15CatchBench>? observe = null) =>
        Flight15FlownLandingBurnTests.Fly(FormattableString.Invariant($"game:{sample.North:R}:{sample.Upstream:R}"),
            hz, profile: profile ?? Flight15Mission.LoadCatchEstimate(data), observe: observe, catalogEdit: catalog =>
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
