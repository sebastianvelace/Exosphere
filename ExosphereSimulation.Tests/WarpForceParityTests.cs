namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Environment;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Persistence;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// A coast on rails must follow the forces of real-time flight: oblateness, the Moon, the Sun
/// and every other body, at any warp. The references are real-time flight itself and an
/// independent RK4 (<see cref="CoastReference"/>); the lunar case starts from the published
/// Apollo 11 translunar injection state.
/// </summary>
public sealed class WarpForceParityTests(ITestOutputHelper output)
{
    private const double FootM = 0.3048, NauticalMileM = 1852.0, Deg = Math.PI / 180.0;

    /// <summary>Apollo 11 TLI state (NASA SP-4029, "Translunar Injection" table), GET 2:50:13.03.</summary>
    private const double TliGetSeconds = 2 * 3600 + 50 * 60 + 13.03;

    private static (Universe Universe, double Launch) Apollo11World()
    {
        var root = SaturnVAscentFlight.DataDirectory();
        var universe = Universe.LoadFromDataDirectory(root);
        MissionEnvironment.Apply(universe,
            MissionDefinition.LoadFromJson(Path.Combine(root, "missions", "apollo11_1969.json")), root);
        return (universe, universe.CurrentTime);
    }

    private static (Vector3d Position, Vector3d Velocity) Apollo11TranslunarInjection(Universe universe, double time)
    {
        universe.SetSimulationTime(time);
        var earth = universe.GetBody("earth")!;
        earth.GetRotatingBasis(out var x, out var y, out var pole);
        double latitude = 9.9204 * Deg, longitude = -164.8373 * Deg;
        double pathAngle = 7.367 * Deg, heading = 60.073 * Deg, speed = 35_545.6 * FootM;
        var up = x * (Math.Cos(latitude) * Math.Cos(longitude))
            + y * (Math.Cos(latitude) * Math.Sin(longitude)) + pole * Math.Sin(latitude);
        var east = pole.Cross(up).Normalized;
        var north = up.Cross(east);
        return (earth.Position + up * (earth.GeocentricRadiusOfEllipsoid(up) + 180.581 * NauticalMileM),
            earth.Velocity + up * (speed * Math.Sin(pathAngle))
                + (north * Math.Cos(heading) + east * Math.Sin(heading)) * (speed * Math.Cos(pathAngle)));
    }

    private static Vessel Eagle()
    {
        var root = SaturnVAscentFlight.DataDirectory();
        var catalog = PartCatalog.LoadFromDirectory(Path.Combine(root, "parts"));
        return VehicleVariantDefinition.LoadFromJson(
            Path.Combine(root, "vehicles", "apollo11_lm5_eagle_1969.json")).Build(catalog).ToVessel("Eagle", "eagle");
    }

    private static void Release(Universe universe, Vessel vessel, Vector3d position, Vector3d velocity)
    {
        vessel.SASEnabled = false;
        vessel.Position = position;
        vessel.Velocity = velocity;
        vessel.AngularVelocity = Vector3d.Zero;
        universe.AddVessel(vessel);
        universe.ActiveVessel = vessel;
    }

    private static void Warp(Universe universe, double scale, double end, double frame = 1.0 / 60.0)
    {
        universe.TimeScale = scale;
        while (universe.CurrentTime < end - 1e-9)
            universe.Tick(Math.Min(frame, (end - universe.CurrentTime) / scale));
    }

    /// <summary>
    /// A frame the 1969 clock represents exactly. Its resolution is 0.12 µs, and in real-time flight
    /// a 20 ms step that is not a whole number of those leaves the vessel behind the Earth by the
    /// rounding times 30 km/s: 28 mm/s, 50 m in the half hour compared here. That belongs to
    /// off-rails flight, not to the coast under test.
    /// </summary>
    private const double ExactFrame = 1.0 / 64.0;

    [Theory]
    [InlineData(30.0)]
    [InlineData(55.0)]
    public void ThirtyTranslunarMinutesAreTheSameAtX1AndX100(double getHours)
    {
        var (reference, launch) = Apollo11World();
        double start = launch + getHours * 3600.0, end = start + 1800.0;
        var (tliPosition, tliVelocity) = Apollo11TranslunarInjection(reference, launch + TliGetSeconds);
        var (position, velocity) = CoastReference.Fly(reference, tliPosition, tliVelocity, launch + TliGetSeconds, start);

        Vector3d Fly(double warp)
        {
            var (universe, _) = Apollo11World();
            universe.SetSimulationTime(start);
            var vessel = Eagle();
            Release(universe, vessel, position, velocity);
            Warp(universe, warp, end, ExactFrame);
            Assert.Equal(warp >= 10.0, vessel.IsOnRails);
            return vessel.CenterOfMass - universe.GetBody("earth")!.Position;
        }

        double difference = (Fly(100.0) - Fly(1.0)).Magnitude;
        output.WriteLine($"GET {getHours} h: x1 and x100 end {difference:F3} m apart after 30 min.");
        Assert.True(difference < 10.0, $"x1 and x100 end {difference:F1} m apart after 30 min.");
    }

    [Theory]
    [InlineData(1_000.0)]
    [InlineData(100_000.0)]
    public void Apollo11CoastReachesTheMoonWhereRealForcesTakeIt(double warp)
    {
        var (reference, launch) = Apollo11World();
        double tli = launch + TliGetSeconds;
        var (position, velocity) = Apollo11TranslunarInjection(reference, tli);
        var (closestTime, closest) = CoastReference.Periapsis(reference, "moon", position, velocity,
            tli, tli + 75.0 * 3600.0);

        var (universe, _) = Apollo11World();
        universe.SetSimulationTime(tli);
        var vessel = new Vessel("coast");
        Release(universe, vessel, position, velocity);
        Warp(universe, warp, closestTime);

        Assert.Equal("moon", vessel.OrbitalState!.ReferenceBodyId);
        var moon = universe.GetBody("moon")!;
        double perilune = vessel.OrbitalState.Periapsis;
        var lunar = vessel.Velocity - moon.Velocity;
        double timeError = Math.Abs((vessel.Position - moon.Position).Dot(lunar) / lunar.MagnitudeSquared);
        output.WriteLine($"x{warp:F0}: closest approach {(perilune - moon.Radius) / NauticalMileM:F2} n mi at GET "
            + $"{(closestTime - launch) / 3600.0:F4} h; reference {(closest - moon.Radius) / NauticalMileM:F2} n mi. "
            + $"Differences {Math.Abs(perilune - closest):F1} m, {timeError:F3} s.");
        Assert.InRange(perilune - closest, -5_000.0, 5_000.0);
        Assert.InRange(timeError, 0.0, 60.0);
    }

    [Theory]
    [InlineData(1_200_000.0, 51.6, -3.385)]
    [InlineData(420_000.0, 51.6, -4.96)]
    public void OrbitPlanePrecessesUnderWarp(double altitude, double inclination, double degreesPerDay)
    {
        var universe = Universe.LoadFromDataDirectory(SaturnVAscentFlight.DataDirectory());
        var earth = universe.GetBody("earth")!;
        var pole = earth.RotationAxis;
        var node = pole.Cross(Vector3d.Right).Normalized;
        double radius = earth.EquatorialRadius + altitude;
        var along = pole.Cross(node) * Math.Cos(inclination * Deg) + pole * Math.Sin(inclination * Deg);
        var vessel = new Vessel("precession");
        Release(universe, vessel, earth.Position + node * radius,
            earth.Velocity + along * Math.Sqrt(earth.GM / radius));

        double Node()
        {
            var normal = (vessel.Position - earth.Position).Cross(vessel.Velocity - earth.Velocity);
            var ascending = pole.Cross(normal);
            return Math.Atan2(ascending.Dot(pole.Cross(node)), ascending.Dot(node)) / Deg;
        }

        double period = 2.0 * Math.PI * Math.Sqrt(radius * radius * radius / earth.GM);
        double duration = Math.Round(86_400.0 / period) * period;
        double before = Node();
        Warp(universe, 1_000.0, universe.CurrentTime + duration);
        double drift = (Node() - before) * 86_400.0 / duration;
        output.WriteLine($"{altitude / 1000.0:F0} km: {drift:F4} deg/day.");
        Assert.InRange(drift, degreesPerDay * 1.02, degreesPerDay * 0.98);
    }

    [Fact]
    public void ThePathDoesNotDependOnTheWarpOrTheTickLength()
    {
        Vector3d Fly(double warp, double frame)
        {
            var universe = Universe.LoadFromDataDirectory(SaturnVAscentFlight.DataDirectory());
            var earth = universe.GetBody("earth")!;
            var vessel = new Vessel("coast");
            double radius = earth.EquatorialRadius + 1_500_000.0;
            Release(universe, vessel, earth.Position + Vector3d.Right * radius,
                earth.Velocity + new Vector3d(0.0, 0.8, 0.6) * (Math.Sqrt(earth.GM / radius) * 1.3));
            universe.TimeScale = warp;
            double end = 10.0 * 86_400.0;
            while (universe.CurrentTime < end)
                universe.Tick(Math.Min(frame, (end - universe.CurrentTime) / warp));
            return vessel.Position - earth.Position;
        }

        var reference = Fly(1_000.0, 1.0 / 60.0);
        Assert.InRange((Fly(100_000.0, 1.0 / 60.0) - reference).Magnitude, 0.0, 1e-3);
        Assert.InRange((Fly(10_000.0, 1.0 / 37.0) - reference).Magnitude, 0.0, 1e-3);
    }

    /// <summary>The scheduler defers the vessels nobody flies; their path must not notice.</summary>
    [Fact]
    public void APassiveVesselCoastsAsTheActiveOneDoes()
    {
        double Radius(CelestialBody earth, int index) => earth.EquatorialRadius + 1_000_000.0 + 400_000.0 * index;

        Vector3d[] Fly(int active, int count, double warp)
        {
            var universe = Universe.LoadFromDataDirectory(SaturnVAscentFlight.DataDirectory());
            var earth = universe.GetBody("earth")!;
            var vessels = new List<Vessel>();
            for (int i = 0; i < count; i++)
            {
                double radius = Radius(earth, i);
                vessels.Add(new Vessel($"coast{i}"));
                Release(universe, vessels[i], earth.Position + Vector3d.Right * radius,
                    earth.Velocity + new Vector3d(0.0, 0.8, 0.6) * (Math.Sqrt(earth.GM / radius) * 1.1));
            }
            universe.ActiveVessel = vessels[active];
            Warp(universe, warp, 2.0 * 86_400.0);
            return vessels.Select(v => v.Position - earth.Position).ToArray();
        }

        var first = Fly(active: 0, count: 5, warp: 1_000.0);
        var last = Fly(active: 4, count: 5, warp: 100_000.0);
        for (int i = 0; i < first.Length; i++)
            Assert.InRange((first[i] - last[i]).Magnitude, 0.0, 1e-3);
    }

    [Theory]
    [InlineData(1_000.0)]
    [InlineData(100_000.0)]
    public void ASaveMadeDuringACoastContinuesExactly(double warp)
    {
        var root = SaturnVAscentFlight.DataDirectory();
        var catalog = PartCatalog.LoadFromDirectory(Path.Combine(root, "parts"));
        var universe = Universe.LoadFromDataDirectory(root);
        var earth = universe.GetBody("earth")!;
        double radius = earth.EquatorialRadius + 1_500_000.0;
        var vessel = Eagle();
        Release(universe, vessel, earth.Position + Vector3d.Right * radius,
            earth.Velocity + new Vector3d(0.0, 0.8, 0.6) * (Math.Sqrt(earth.GM / radius) * 1.3));
        Warp(universe, warp, 40_000.0);

        string json = SaveGameV2Json.Serialize(SaveGameV2Codec.Capture(universe));
        var restored = Universe.LoadFromDataDirectory(root);
        SaveGameV2Codec.Restore(restored, SaveGameV2Json.DeserializeOrMigrate(json), catalog);
        Warp(universe, warp, 140_000.0);
        Warp(restored, warp, 140_000.0);

        var copy = restored.ActiveVessel!;
        Assert.Equal(universe.CurrentTime, restored.CurrentTime);
        Assert.Equal(vessel.Position, copy.Position);
        Assert.Equal(vessel.Velocity, copy.Velocity);
        Assert.Equal(vessel.Orientation, copy.Orientation);
        Assert.Equal(vessel.AngularVelocity, copy.AngularVelocity);
    }

    /// <summary>
    /// A perigee inside the residual thermosphere between two ticks of a coast that starts and
    /// ends above it must cost the same energy at x100000 as at x100.
    /// </summary>
    [Fact]
    public void MaximumWarpDoesNotStepOverThePerigeeDrag()
    {
        double Energy(double warp, bool afterwards)
        {
            var universe = Universe.LoadFromDataDirectory(SaturnVAscentFlight.DataDirectory());
            var earth = universe.GetBody("earth")!;
            var vessel = Eagle();
            double apogee = earth.EquatorialRadius + 9_000_000.0, perigee = earth.EquatorialRadius + 200_000.0;
            Release(universe, vessel, earth.Position + Vector3d.Right * apogee,
                earth.Velocity + Vector3d.Up * Math.Sqrt(2.0 * earth.GM * perigee / (apogee * (apogee + perigee))));
            if (afterwards)
                Warp(universe, warp, 2.0 * Math.PI * Math.Sqrt(Math.Pow(0.5 * (apogee + perigee), 3.0) / earth.GM));
            var r = vessel.CenterOfMass - earth.Position;
            return (vessel.Velocity - earth.Velocity).MagnitudeSquared / 2.0 - earth.GM / r.Magnitude;
        }

        double lostAtHighWarp = Energy(100_000.0, true) - Energy(100.0, true);
        double lost = Energy(100.0, true) - Energy(100.0, false);
        output.WriteLine($"One perigee pass costs {lost:F2} J/kg; x100000 differs by {lostAtHighWarp:F3} J/kg.");
        Assert.True(lost < 0.0);
        Assert.InRange(Math.Abs(lostAtHighWarp / lost), 0.0, 0.01);
    }

    /// <summary>A straight fall used to destroy the vessel the moment warp engaged, wherever it was.</summary>
    [Fact]
    public void RadialFallIsFlownToTheSurface()
    {
        var universe = Universe.LoadFromDataDirectory(SaturnVAscentFlight.DataDirectory());
        var moon = universe.GetBody("moon")!;
        var vessel = new Vessel("faller");
        double height = 200_000.0;
        Release(universe, vessel, moon.Position + Vector3d.Right * (moon.Radius + height), moon.Velocity);
        double r0 = moon.Radius + height, s = moon.Radius / r0;
        double fall = Math.Sqrt(r0 * r0 * r0 / (2.0 * moon.GM)) * (Math.Sqrt(s * (1.0 - s)) + Math.Acos(Math.Sqrt(s)));

        universe.TimeScale = 10_000.0;
        while (!vessel.IsDestroyed && universe.CurrentTime < 2.0 * fall) universe.Tick(0.001);

        Assert.True(vessel.IsDestroyed);
        Assert.InRange(universe.CurrentTime, fall - 10.0, fall + 20.0);
        Assert.InRange(vessel.CrashImpactSpeed, Math.Sqrt(2.0 * moon.GM * (1.0 / moon.Radius - 1.0 / r0)) * 0.99,
            Math.Sqrt(2.0 * moon.GM * (1.0 / moon.Radius - 1.0 / r0)) * 1.01);
    }
}
