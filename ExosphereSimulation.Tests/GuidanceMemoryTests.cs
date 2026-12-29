using System.Text.Json.Nodes;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;
using Exosphere.Simulation.Persistence;
using Xunit;

namespace Exosphere.Simulation.Tests;

/// <summary>A resumed flight goes on with the memory its guidance had when it was saved.</summary>
public sealed class GuidanceMemoryTests
{
    private enum Leg { Idle, Climb }

    private sealed class Director(Vessel vessel)
    {
        public Vessel Flown { get; } = vessel;
        public Leg Leg { get; set; } = Leg.Idle;
        private bool _active;
        private double _cutoff = double.NaN;
        private double? _liftoff;
        private Vector3d? _aim;
        private (double Latitude, double Longitude) _site;
        private LunarLaunchWindowSolution? _window;
        private RendezvousInterceptPlan? _intercept;
        private LunarPoweredDescent? _descent;
        private ApsidesTargetBurn? _idleBurn = new(1.0, 2.0, 3.0);

        public void Fly()
        {
            Leg = Leg.Climb;
            _active = true;
            _liftoff = -961_000_000.0 / 3.0;
            _aim = new Vector3d(1.0 / 3.0, -2.0, 3e9);
            _site = (0.1, 0.2);
            _window = new LunarLaunchWindowSolution(5.0, 72.1, Vector3d.Up);
            _intercept = new RendezvousInterceptPlan(1, 2, Vector3d.Up, Vector3d.Right, Vector3d.Zero);
            _descent = new LunarPoweredDescent(700.0);
            _idleBurn = null;
        }

        public string Memory => $"{Leg} {_active} {_cutoff} {_liftoff:R} {_aim} {_site} {_window} {_intercept} "
            + $"{_descent?.Status} {GuidanceMemory.Capture(this).ToJsonString()}";
    }

    [Fact]
    public void AGuidanceResumesWithEveryFieldItHadAndKeepsItsOwnVessel()
    {
        var flown = new Director(new Vessel("saved"));
        flown.Fly();
        string text = GuidanceMemory.Capture(flown).ToJsonString();
        Assert.DoesNotContain("Flown", text);

        var resumed = new Director(new Vessel("loaded"));
        GuidanceMemory.Restore(resumed, JsonNode.Parse(text)!.AsObject());

        Assert.Equal(flown.Memory, resumed.Memory);
        Assert.Equal("loaded", resumed.Flown.Id);
    }

    /// <summary>Every plan and burn a guidance of the game holds must be made of what a save can carry.</summary>
    [Theory]
    [InlineData(typeof(LambertGuidedBurn))]
    [InlineData(typeof(ManeuverBurn))]
    [InlineData(typeof(SaturnVAscentController))]
    [InlineData(typeof(FlownAscentController))]
    [InlineData(typeof(MercurySpacecraftSequence))]
    [InlineData(typeof(GeminiRendezvous))]
    [InlineData(typeof(PeriapsisCaptureBurn))]
    [InlineData(typeof(ApsidesTargetBurn))]
    [InlineData(typeof(TranslationLambertBurn))]
    [InlineData(typeof(ProximityApproach))]
    [InlineData(typeof(LunarPoweredDescent))]
    [InlineData(typeof(RendezvousInterceptPlan))]
    [InlineData(typeof(LunarTransferPlan))]
    [InlineData(typeof(ManeuverNode))]
    [InlineData(typeof(OrbitalElements))]
    public void ThePlansAndBurnsOfTheGameCanBeSaved(Type plan)
    {
        object blank = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(plan);
        object holder = Activator.CreateInstance(typeof(Holder<>).MakeGenericType(plan), blank)!;
        string saved = GuidanceMemory.Capture(holder).ToJsonString();
        object empty = Activator.CreateInstance(typeof(Holder<>).MakeGenericType(plan), [null])!;
        GuidanceMemory.Restore(empty, JsonNode.Parse(saved)!.AsObject());
        Assert.Equal(saved, GuidanceMemory.Capture(empty).ToJsonString());
    }

    private sealed class Holder<T>(T? plan) { public T? Plan { get; } = plan; }

    [Fact]
    public void ADamagedPlanLeavesTheGuidanceAsItWas()
    {
        var flown = new Director(new Vessel("saved"));
        flown.Fly();
        var memory = GuidanceMemory.Capture(flown);
        memory["_descent"]!.AsObject().Remove("_burnSeconds");

        var resumed = new Director(new Vessel("loaded"));
        string before = resumed.Memory;
        Assert.Throws<InvalidDataException>(() => GuidanceMemory.Restore(resumed, memory));
        Assert.Equal(before, resumed.Memory);
    }
}
