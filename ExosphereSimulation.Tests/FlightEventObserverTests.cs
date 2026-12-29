namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Presentation;
using Exosphere.Simulation.Propulsion;
using Xunit;
using Xunit.Abstractions;

/// <summary>Events shown to the player against the events of the flight they are read from.</summary>
public sealed class FlightEventObserverTests(ITestOutputHelper output)
{
    /// <summary>
    /// Saturn V events of NASA SP-4029 (Apollo 11 Timeline and Ascent Data): range time in seconds. Maximum dynamic
    /// pressure is compared with the peak of the simulated flight, which is not the flown one yet (criterion ascent-1).
    /// </summary>
    [Fact]
    public void Apollo11EventsAppearAtTheirFlownTimes()
    {
        var observer = new FlightEventObserver();
        double peak = 0, peakTime = 0, shownAt = double.NaN, zero = double.NaN;
        SaturnVAscentFlight.Fly(variantFile: "apollo11_saturn5_as506_1969.json", missionFile: "apollo11_1969.json",
            untilElapsedSeconds: 700.0, afterTickWithBody: (vessel, earth, elapsed, _) =>
            {
                double now = elapsed;
                observer.Observe(vessel, earth, now);
                double q = vessel.GetDynamicPressure(earth);
                if (q > peak) (peak, peakTime) = (q, now);
                if (double.IsNaN(shownAt) && observer.AtMaxQ) shownAt = now;
                if (observer.Events.All(e => e.Kind != FlightEventKind.MaxQ)) shownAt = double.NaN;
                zero = now;
            });

        foreach (var e in observer.Events) output.WriteLine($"{e.TimeS,8:F2}  {e.Kind} {e.Subject}");
        output.WriteLine($"peak {peak:F0} Pa at {peakTime:F2} s, label shown at {shownAt:F2} s");
        Near(135.2, FlightEventKind.CenterCutoff, "S-IC");
        Near(161.63, FlightEventKind.Cutoff, "S-IC");
        Near(162.3, FlightEventKind.Separation, "S-IC");
        Near(164.0, FlightEventKind.Ignition, "S-II");
        Near(192.3, FlightEventKind.Jettison, "INTERSTAGE");
        Near(197.9, FlightEventKind.Jettison, "ESCAPE TOWER");
        Near(460.62, FlightEventKind.CenterCutoff, "S-II");
        Near(548.22, FlightEventKind.Cutoff, "S-II");
        Near(549.0, FlightEventKind.Separation, "S-II");
        Near(552.2, FlightEventKind.Ignition, "S-IVB");
        double maxQ = Assert.Single(observer.Events, e => e.Kind == FlightEventKind.MaxQ).TimeS;
        Assert.Equal(peakTime, maxQ, 2);
        Assert.InRange(shownAt - peakTime, 0.0, 2.0);
        Assert.Equal(11, observer.Events.Count);

        void Near(double flown, FlightEventKind kind, string subject) => Assert.InRange(
            Assert.Single(observer.Events, e => e.Kind == kind && e.Subject == subject).TimeS, flown - 2.0, flown + 2.0);
    }

    /// <summary>Every vehicle of the catalogue names its own stages, and only the Starships say Starship or Super Heavy.</summary>
    [Fact]
    public void StageNamesBelongToTheVehicle()
    {
        var catalog = PartCatalog.LoadFromDirectory(Path.Combine(SaturnVAscentFlight.DataDirectory(), "parts"));
        foreach (string file in Directory.GetFiles(Path.Combine(SaturnVAscentFlight.DataDirectory(), "vehicles"), "*.json"))
        {
            string variant = Path.GetFileNameWithoutExtension(file);
            var vessel = VehicleVariantDefinition.LoadFromJson(file).Build(catalog).ToVessel(variant, variant);
            var names = FlightEngineBoards.Build(vessel.Parts).Select(b => b.Label).ToArray();
            string expected = variant switch
            {
                _ when variant.StartsWith("starship", StringComparison.Ordinal) => "SUPER HEAVY,STARSHIP",
                _ when variant.Contains("lm5", StringComparison.Ordinal) => "LM DESCENT,LM ASCENT",
                _ when variant.StartsWith("apollo", StringComparison.Ordinal) => "S-IC,S-II,S-IVB,SPS",
                _ when variant.StartsWith("falcon9", StringComparison.Ordinal) => "FIRST STAGE,SECOND STAGE",
                _ when variant.StartsWith("newglenn", StringComparison.Ordinal) => "GS1,GS2",
                _ when variant.StartsWith("gemini", StringComparison.Ordinal) => "STAGE I,STAGE II,RETROROCKETS",
                _ when variant.Contains("redstone", StringComparison.Ordinal) => "REDSTONE,RETRO PACK",
                _ when variant.Contains("atlas", StringComparison.Ordinal) => "ATLAS,RETRO PACK",
                _ => "",
            };
            Assert.Equal(expected, string.Join(',', names));
        }
    }

    [Fact]
    public void AnEngineFailureIsNotReportedAsAPlannedCutoff()
    {
        var catalog = PartCatalog.LoadFromDirectory(Path.Combine(SaturnVAscentFlight.DataDirectory(), "parts"));
        var universe = Universe.LoadFromDataDirectory(SaturnVAscentFlight.DataDirectory());
        var earth = universe.GetBody("earth")!;
        var part = new Part(catalog["saturn5_j2_five_sii_as506"], "sii");
        var vessel = new Vessel("v") { Position = earth.GetPositionAlongDirection(Vector3d.Right, 100_000.0), Velocity = earth.Velocity };
        vessel.Parts.SetRoot(part);
        var observer = new FlightEventObserver();
        observer.Observe(vessel, earth, 0.0);
        foreach (var engine in part.EngineStates) (engine.State, engine.ActualThrottle) = (EngineLifecycleState.Running, 1.0);
        observer.Observe(vessel, earth, 1.0);
        (part.EngineStates[4].State, part.EngineStates[4].FailureCode) = (EngineLifecycleState.Failed, "test");
        observer.Observe(vessel, earth, 2.0);

        Assert.Equal(FlightEventKind.Ignition, Assert.Single(observer.Events).Kind);
    }
}
