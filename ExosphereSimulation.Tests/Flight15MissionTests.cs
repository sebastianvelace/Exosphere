namespace ExosphereSimulation.Tests;

using System.Text.Json;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Xunit;
using Xunit.Abstractions;

public sealed class Flight15MissionTests(ITestOutputHelper output)
{
    [Fact]
    public void FixedArmProfileAndSeedMatchTheirCalibrationRecords()
    {
        string data = SaturnVAscentFlight.DataDirectory();
        var registry = DataProvenanceRegistry.LoadFromDirectory(Path.Combine(data, "provenance"));
        var profile = Flight15Mission.LoadCatchEstimate(data);
        Assert.NotNull(profile.DriftGuidance);
        Assert.NotNull(profile.DriftGuidance.WindEntry);
        Assert.NotNull(profile.DriftGuidance.TimedBurn);
        void Check(JsonElement element, string field)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var item in element.EnumerateObject())
                        Check(item.Value, field.Length == 0 ? item.Name : $"{field}.{item.Name}");
                    break;
                case JsonValueKind.Array:
                    int index = 0;
                    foreach (var item in element.EnumerateArray()) Check(item, $"{field}[{index++}]");
                    break;
                case JsonValueKind.Number:
                case JsonValueKind.True:
                case JsonValueKind.False:
                    double value = element.ValueKind == JsonValueKind.Number ? element.GetDouble()
                        : element.GetBoolean() ? 1.0 : 0.0;
                    Assert.Equal<double?>(value, registry.Require(profile.Id, field).Value);
                    break;
            }
        }
        using var burn = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "flight_profiles",
            "starship_flight15_v3_catch.json")));
        using var entry = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "flight_profiles",
            "starship_flight15_entry_estimate.json")));
        Check(burn.RootElement, "");
        Check(entry.RootElement.GetProperty("singleBurn"), "singleBurn");
    }

    [Theory]
    [InlineData("timedBurn", "singleEngineTargetS", 8.0)]
    [InlineData("timedBurn", "biasTimeConstantS", 0.0)]
    [InlineData("windEntry", "rangeAngleSlopeMPerDeg", 0.0)]
    [InlineData("windEntry", "releaseSpeedMps", 100.0)]
    [InlineData("windEntry.prediction", "handoffAltitudeM", 60_000.0)]
    [InlineData("windEntry.prediction", "stepS", 0.0)]
    [InlineData("windEntry.prediction", "releaseSpeedMps", 1.0)]
    [InlineData("timedBurn.flipThrow", "gainPerS2", 0.0)]
    [InlineData("timedBurn.flipThrow", "limitMps2", -1.0)]
    public void FixedArmProfileRejectsInvalidGuidance(string block, string field, double value)
    {
        var profile = Flight15Mission.LoadCatchEstimate(SaturnVAscentFlight.DataDirectory());
        var drift = JsonSerializer.SerializeToNode(profile.DriftGuidance)!;
        block.Split('.').Aggregate(drift, (node, name) => node[name]!)[field] = value;
        profile.DriftGuidance = drift.Deserialize<TowerCatchDriftGuidance>();
        Assert.Throws<InvalidDataException>(profile.Validate);
    }

    [Theory]
    [InlineData("gimbalRollShare", 1.2)]
    [InlineData("gimbalRollShare", -0.1)]
    [InlineData("heldTiltTimingSPerDeg", -0.1)]
    [InlineData("heldMinimumAngleDeg", 180.0)]
    [InlineData("terminalSteering.arrivalS", 0.0)]
    [InlineData("terminalSteering.authorityFraction", 1.1)]
    [InlineData("terminalSteering.maximumLeanDeg", 45.0)]
    public void FixedArmProfileRejectsInvalidActuation(string path, double value)
    {
        string file = Path.Combine(SaturnVAscentFlight.DataDirectory(), "flight_profiles", "starship_flight15_v3_catch.json");
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
        string[] names = path.Split('.');
        names[..^1].Aggregate(node, (n, name) => n[name]!)[names[^1]] = value;
        string edited = Path.GetTempFileName();
        try
        {
            File.WriteAllText(edited, node.ToJsonString());
            Assert.Throws<InvalidDataException>(() => TowerCatchBurnDefinition.LoadFromJson(edited));
        }
        finally { File.Delete(edited); }
    }

    [Fact]
    public void FlipThrustMakesUpTheDistanceLeftToTheTower()
    {
        var flip = Flight15Mission.LoadCatchEstimate(SaturnVAscentFlight.DataDirectory()).DriftGuidance!.TimedBurn!.FlipThrow!;
        const double speed = 8.0;
        double nominal = flip.ReferenceM + flip.ClosingS * speed;
        Assert.Equal(0.0, flip.AccelerationMps2(nominal, speed), 12);
        Assert.Equal(10.0 * flip.GainPerS2, flip.AccelerationMps2(nominal + 10.0, speed), 12);
        // Already closing faster, the same distance needs less.
        Assert.True(flip.AccelerationMps2(nominal, speed + 2.0) < 0.0);
        Assert.Equal(flip.LimitMps2, flip.AccelerationMps2(nominal + 1_000.0, speed));
        Assert.Equal(-flip.LimitMps2, flip.AccelerationMps2(nominal - 1_000.0, speed));
    }

    [Fact]
    public void CoastRelaxesTowardTheWind()
    {
        var entry = Flight15Mission.LoadCatchEstimate(SaturnVAscentFlight.DataDirectory()).DriftGuidance!.WindEntry!;
        const double altitude = 5_000.0, gravity = 9.8;
        var wind = new Vector3d(7.0, 0.0, -3.0);
        double depth = altitude - entry.IgnitionAltitudeM;
        double time = System.Math.Log(1.0 + entry.SinkGradientPerS * depth / entry.NominalSinkMps) / entry.SinkGradientPerS;

        // A hull that already drifts with the wind keeps its velocity all the way down.
        var (moved, velocity) = entry.Coast(_ => wind, altitude, wind, gravity);
        Assert.Equal(0.0, (velocity - wind).Magnitude, 9);
        Assert.InRange((moved - wind * time).Magnitude, 0.0, 0.001 * moved.Magnitude);

        // From rest it gains the wind with the time constant V/g, and the same air stops a drift in calm.
        var (_, gained) = entry.Coast(_ => wind, altitude, Vector3d.Zero, gravity);
        var (_, kept) = entry.Coast(_ => Vector3d.Zero, altitude, wind, gravity);
        Assert.Equal(0.0, (gained + kept - wind).Magnitude, 9);
        double expected = System.Math.Exp(-gravity * depth / (entry.NominalSinkMps * (entry.NominalSinkMps + entry.SinkGradientPerS * depth)));
        Assert.Equal(expected, kept.Magnitude / wind.Magnitude, 0.01);

        Assert.Equal(Vector3d.Zero, entry.Coast(_ => wind, entry.IgnitionAltitudeM, wind, gravity).Moved);
    }

    [Fact]
    public void ReturnEstimateAcceptsSignedBankWithinOneHalfTurn()
    {
        var definition = Flight15Mission.LoadReturnEstimate(SaturnVAscentFlight.DataDirectory());
        Assert.InRange(definition.EntryBankDegrees, -180, -1);
        definition.EntryBankDegrees = -181;
        Assert.Throws<InvalidDataException>(definition.Validate);
    }

    [Fact]
    public void DescentEstimateHasAValidBankAndFollowsTheReturnWitness()
    {
        var data = SaturnVAscentFlight.DataDirectory();
        var descent = Flight15Mission.LoadDescentEstimate(data);
        var returning = Flight15Mission.LoadReturnEstimate(data);
        Assert.True(descent.DiagnosticEndAltitudeM < returning.DiagnosticEndAltitudeM);
        Assert.InRange(descent.NominalBankDegrees, -180, 180);
        descent.NominalBankDegrees = 181;
        Assert.Throws<InvalidDataException>(descent.Validate);
    }

    [Fact]
    public void GuidedFlightFromPadTwoDeploysTheFullManifest()
    {
        var run = Flight15Mission.CreateAscent(SaturnVAscentFlight.DataDirectory());
        var exploration = new Flight14Exploration(run, Flight15Mission.AscentProfileId);
        Assert.True(run.Ship.IsGroundHeld);
        Assert.False(run.Guidance.InjectAscentFaults);

        run.Universe.TimeScale = 100;
        while (!exploration.IsStopped && run.Universe.CurrentTime <= run.PayloadDefinition.MaximumMissionSeconds + 5)
            exploration.AdvanceFrame(1.0, 100);

        output.WriteLine($"launch={run.Controller.Phase} deployment={run.PayloadController.Phase} "
            + $"separation={run.Controller.StagingElapsedSeconds:F2}s insertion={run.Controller.OrbitElapsedSeconds:F2}s");
        Assert.Null(exploration.BlockReason);
        Assert.True(exploration.IsTerminal);
        Assert.NotNull(run.Controller.DetachedBooster);
        Assert.Equal(Flight14LaunchPhase.OrbitReady, run.Controller.Phase);
        Assert.Equal(Flight15Mission.PayloadCount, run.PayloadController.Releases.Count);
        Assert.All(run.PayloadController.Releases, release =>
            Assert.True(release.PeriapsisAltitudeM >= run.PayloadDefinition.MinimumPeriapsisAltitudeM));
    }
}
