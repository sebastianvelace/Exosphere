namespace ExosphereSimulation.Tests;

using System.Text.Json;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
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
    public void FixedArmProfileRejectsInvalidGuidance(string block, string field, double value)
    {
        var profile = Flight15Mission.LoadCatchEstimate(SaturnVAscentFlight.DataDirectory());
        var drift = JsonSerializer.SerializeToNode(profile.DriftGuidance)!;
        drift[block]![field] = value;
        profile.DriftGuidance = drift.Deserialize<TowerCatchDriftGuidance>();
        Assert.Throws<InvalidDataException>(profile.Validate);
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
