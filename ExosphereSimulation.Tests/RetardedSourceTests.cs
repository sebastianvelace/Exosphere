namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Acoustics;
using Exosphere.Simulation.Math;
using Xunit;

/// <summary>Sound that travels: arrival times and Doppler ratios against their closed forms.</summary>
public sealed class RetardedSourceTests
{
    private const double SoundSpeed = 340.3, SamplePeriod = 0.05;
    private static readonly Vector3d Listener = new(1_900.0, 0.0, 0.0);
    private static readonly EngineExhaust Burning = new(74.4e6, 3.8e8, 3_110.0, 7.5);

    private static PlumeState Plume(double time, Vector3d position, Vector3d velocity, EngineExhaust exhaust) =>
        new(time, position, velocity, -Vector3d.Up, 0.0, 1.225, exhaust);

    /// <summary>Records a source on a straight line until the given time, at the rate the game samples.</summary>
    private static RetardedSource Fly(Vector3d start, Vector3d velocity, double until, double ignition = 0.0,
        double cutoff = double.PositiveInfinity)
    {
        var source = new RetardedSource();
        for (int i = 0; i * SamplePeriod <= until; i++)
        {
            double t = i * SamplePeriod;
            source.Record(Plume(t, start + velocity * t, velocity,
                t >= ignition && t < cutoff ? Burning : default), SoundSpeed, 1.0 / SoundSpeed);
        }
        return source;
    }

    [Fact]
    public void AStaticSourceIsHeardAfterItsDistanceOverTheSpeedOfSound()
    {
        double delay = 1_900.0 / SoundSpeed;   // 5.58 s
        const double ignition = 3.0, cutoff = 20.0;
        double Firsts(System.Func<PlumeState, bool> heardNow)
        {
            for (double now = 0.0; now < 40.0; now += SamplePeriod)
                if (Fly(Vector3d.Zero, Vector3d.Zero, now, ignition, cutoff)
                        .TryHear(now, Listener, out var plume, out _) && heardNow(plume)) return now;
            return double.NaN;
        }
        double on = Firsts(plume => plume.Exhaust.ThrustN > 0.0);
        Assert.InRange(on - ignition - delay, -0.1, 0.1);
        double off = Firsts(plume => plume.Time > cutoff - SamplePeriod && plume.Exhaust.ThrustN == 0.0);
        Assert.InRange(off - cutoff - delay, -0.1, 0.1);
    }

    [Fact]
    public void NothingIsHeardBeforeTheFirstSoundArrives()
    {
        Assert.False(new RetardedSource().TryHear(10.0, Listener, out _, out double doppler));
        Assert.Equal(1.0, doppler);
        Assert.False(Fly(Vector3d.Zero, Vector3d.Zero, 5.0).TryHear(5.0, Listener, out _, out _));
        Assert.True(Fly(Vector3d.Zero, Vector3d.Zero, 6.0).TryHear(6.0, Listener, out _, out _));
    }

    /// <summary>
    /// Emission time and pitch of a source on the line through the listener: r(tₑ) = c (t - tₑ), and
    /// f/f₀ = dtₑ/dt = 1/(1 + M).
    /// </summary>
    [Theory]
    [InlineData(-300.0)]
    [InlineData(-100.0)]
    [InlineData(100.0)]
    [InlineData(300.0)]
    [InlineData(700.0)]
    public void AMovingSourceHasTheAnalyticDelayAndPitch(double recedingMps)
    {
        const double startM = 20_000.0, now = 65.0;
        var listener = Vector3d.Zero;
        var source = Fly(Vector3d.Up * startM, Vector3d.Up * recedingMps, now);
        double emitted = (SoundSpeed * now - startM) / (SoundSpeed + recedingMps);
        double expected = 1.0 / (1.0 + recedingMps / SoundSpeed);

        Assert.True(source.TryHear(now, listener, out var heard, out double doppler));
        Assert.InRange(heard.Time - emitted, -0.1, 0.1);
        Assert.InRange(doppler / System.Math.Min(4.0, expected), 0.97, 1.03);

        // The pitch is also the rate at which the heard past goes by.
        Assert.True(source.TryHear(now - 4.0, listener, out var before, out _));
        if (expected <= 4.0) Assert.InRange((heard.Time - before.Time) / 4.0 / expected, 0.97, 1.03);
    }

    /// <summary>A returning stage outruns its own roar: the latest emission is the one in the air here.</summary>
    [Fact]
    public void ASupersonicApproachIsHeardFromItsLatestArrival()
    {
        // Mach 2 towards the listener, 20 km away at t = 0, overhead after 29.4 s.
        var source = Fly(Vector3d.Up * 20_000.0, Vector3d.Up * (-2.0 * SoundSpeed), 25.0);
        Assert.False(source.TryHear(25.0, Vector3d.Zero, out _, out _));
        source = Fly(Vector3d.Up * 20_000.0, Vector3d.Up * (-2.0 * SoundSpeed), 29.0);
        Assert.False(source.TryHear(28.9, Vector3d.Zero, out _, out _));
    }

    [Fact]
    public void AnotherFlightForgetsThePast()
    {
        var source = Fly(Vector3d.Zero, Vector3d.Zero, 60.0);
        source.Record(Plume(1.0, Vector3d.Zero, Vector3d.Zero, Burning), SoundSpeed, 1.0 / SoundSpeed);
        Assert.False(source.TryHear(5.0, Listener, out _, out _));
    }

    /// <summary>
    /// US Standard Atmosphere 1976: 340.3 m/s at the ground, falling in proportion to the root of temperature
    /// to 295.1 m/s at 11 km. For that linear lapse the mean slowness is 2 (√T₀ − √T₁)/(L h √(γR)).
    /// </summary>
    [Fact]
    public void TravelTimeUsesTheTemperatureOfTheAirOnTheWay()
    {
        var earth = CelestialBody.LoadFromJson(Path.Combine(FindRepoRoot().FullName, "data", "bodies", "earth.json"));
        var position = earth.GetSurfacePosition(26.0, -97.0, 11_000.0);
        double expected = 2.0 * (System.Math.Sqrt(288.15) - System.Math.Sqrt(216.65))
            / (6.5e-3 * 11_000.0 * System.Math.Sqrt(401.87));
        Assert.InRange(RetardedSource.SecondsPerMetre(earth, position, 11_000.0) / expected, 0.998, 1.002);
        Assert.InRange(1.0 / RetardedSource.SecondsPerMetre(earth, position, 0.0), 339.8, 340.8);
    }

    private static DirectoryInfo FindRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")))
            dir = dir.Parent;
        return dir ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
