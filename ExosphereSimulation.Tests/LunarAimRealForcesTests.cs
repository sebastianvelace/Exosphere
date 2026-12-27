namespace ExosphereSimulation.Tests;

using System.Diagnostics;
using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// The lunar planners must aim where real forces take the vessel. The judge is an independent
/// RK4 of those forces (<see cref="CoastReference"/>), in the undated world and in that of
/// Apollo 11 (DE440, IERS).
/// </summary>
public sealed class LunarAimRealForcesTests(ITestOutputHelper output)
{
    private static (Universe Universe, CelestialBody Earth, CelestialBody Moon) World(bool dated)
    {
        var root = SaturnVAscentFlight.DataDirectory();
        var universe = Universe.LoadFromDataDirectory(root);
        if (dated)
            MissionEnvironment.Apply(universe,
                MissionDefinition.LoadFromJson(Path.Combine(root, "missions", "apollo11_1969.json")), root);
        return (universe, universe.GetBody("earth")!, universe.GetBody("moon")!);
    }

    /// <summary>A circular orbit in the plane of the Moon's motion, prograde or retrograde.</summary>
    private static (Vector3d Position, Vector3d Velocity) CoplanarOrbit(CelestialBody body, double altitude,
        CelestialBody earth, CelestialBody moon, double sense)
    {
        var line = moon.Position - earth.Position;
        var normal = line.Cross(moon.Velocity - earth.Velocity).Normalized * sense;
        double radius = body.Radius + altitude;
        return (line.Normalized * radius, normal.Cross(line.Normalized) * Math.Sqrt(body.GM / radius));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TranslunarInjectionPassesTheMoonAtThePlannedPeriluneAndTime(bool dated)
    {
        var (universe, earth, moon) = World(dated);
        double now = universe.CurrentTime;
        var (position, velocity) = CoplanarOrbit(earth, Apollo8FlightProfile.ParkingOrbitAltitudeM, earth, moon, 1.0);
        const double coast = Apollo8FlightProfile.LoiIgnitionSeconds - Apollo8FlightProfile.TliIgnitionSeconds;
        var conic = LunarTransferPlanner.Compute(earth.GM, moon.GM, moon.Radius, moon.SphereOfInfluence,
            OrbitalElements.FromStateVector(position, velocity, earth.GM, earth.Id, now),
            moon.PlanningElementsAt(now + 3_600.0 + coast)!, now + 3_600.0, coast,
            Apollo8FlightProfile.InitialLunarPeriluneAltitudeM);
        var plan = LunarTransferPlanner.CloseAim(conic, earth, moon, position, velocity, now);

        var (judge, judgeEarth, _) = World(dated);
        (double Radius, double Late) Fly(LunarTransferPlan flown)
        {
            // Both injections leave from the parking orbit that real forces flew.
            judge.SetSimulationTime(now);
            var (departure, parking) = CoastReference.Fly(judge, judgeEarth.Position + position,
                judgeEarth.Velocity + velocity, now, flown.BurnTime);
            var (time, radius) = CoastReference.Periapsis(judge, "moon", departure, parking + flown.InjectionDeltaV,
                flown.BurnTime, flown.ArrivalTime + 40_000.0);
            return (radius, time - flown.ArrivalTime);
        }

        var before = Fly(conic);
        var after = Fly(plan);
        double target = moon.Radius + Apollo8FlightProfile.InitialLunarPeriluneAltitudeM;
        output.WriteLine($"conic plan: perilune {(before.Radius - moon.Radius) / 1000:F0} km, {before.Late:F0} s late; "
            + $"closed aim: {(after.Radius - moon.Radius) / 1000:F2} km, {after.Late:F1} s late, "
            + $"injection {conic.InjectionDeltaVMag:F1} to {plan.InjectionDeltaVMag:F1} m/s.");
        Assert.InRange(after.Radius - target, -1_000.0, 1_000.0);
        Assert.InRange(after.Late, -30.0, 30.0);
        Assert.True(Math.Abs(before.Radius - target) > 100_000.0 || double.IsNaN(before.Radius));

        // The pilot's readout must name the perilune that the coast after the injection reaches.
        universe.SetSimulationTime(plan.BurnTime);
        var vessel = new VesselAssembly(PartCatalog.LoadFromDirectory(
            Path.Combine(SaturnVAscentFlight.DataDirectory(), "parts")));
        vessel.AddRoot("gemini8_reentry_module");
        var capsule = vessel.ToVessel("Capsule", "capsule");
        universe.AddVessel(capsule);
        capsule.Position += earth.Position + plan.DeparturePosition - capsule.CenterOfMass;
        capsule.Velocity = earth.Velocity + plan.PostBurnVelocity;
        var status = LunarStatusReadout.Compute(capsule, universe)!.Value;
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) LunarStatusReadout.Compute(capsule, universe);
        output.WriteLine($"readout: perilune {status.PeriluneAltitudeM / 1000:F2} km, {watch.Elapsed.TotalMilliseconds / 20.0:F1} ms");
        Assert.True(status.EncounterPredicted);
        Assert.InRange(moon.Radius + status.PeriluneAltitudeM - after.Radius, -1_000.0, 1_000.0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TransearthInjectionReturnsToTheEntryCorridor(bool dated)
    {
        var (universe, earth, moon) = World(dated);
        double now = universe.CurrentTime;
        var (position, velocity) = CoplanarOrbit(moon, Apollo8FlightProfile.CircularLunarOrbitAltitudeM, earth, moon, -1.0);
        double corridor = earth.Radius + Apollo8FlightProfile.EntryCorridorVacuumPerigeeAltitudeM;
        var conic = TransearthInjectionPlanner.Compute(earth.GM, moon.GM, moon.PlanningElementsAt(now + 600.0)!,
            OrbitalElements.FromStateVector(position, velocity, moon.GM, moon.Id, now), now + 600.0,
            Apollo8FlightProfile.TransearthTimeOfFlightSeconds, corridor,
            maximumTimeOfFlight: Apollo8FlightProfile.MaximumTransearthTimeOfFlightSeconds);
        var plan = TransearthInjectionPlanner.CloseAim(conic, earth, moon, position, velocity, now, corridor);

        var (judge, _, judgeMoon) = World(dated);
        double Perigee(TransearthInjectionPlan flown)
        {
            judge.SetSimulationTime(now);
            var (burn, orbiting) = CoastReference.Fly(judge, judgeMoon.Position + position,
                judgeMoon.Velocity + velocity, now, flown.BurnTime);
            judge.SetSimulationTime(flown.BurnTime);
            var prograde = (orbiting - judgeMoon.Velocity).Normalized;
            return CoastReference.Periapsis(judge, "earth", burn, orbiting + prograde * flown.ImpulsiveDeltaV,
                flown.BurnTime, flown.ArrivalTime + 40_000.0).Radius;
        }

        double before = Perigee(conic) - corridor, after = Perigee(plan) - corridor;
        output.WriteLine($"perigee error: conic plan {before / 1000:F0} km, closed aim {after / 1000:F2} km; "
            + $"burn moved {plan.BurnTime - conic.BurnTime:F1} s, coast {(plan.ArrivalTime - plan.BurnTime) / 3600:F2} h.");
        Assert.InRange(after, -5_000.0, 5_000.0);
        Assert.True(Math.Abs(before) > 100_000.0 || double.IsNaN(before));
    }

    /// <summary>The plane chosen at launch is the one that holds the Moon's arrival when the S-IVB relights.</summary>
    [Fact]
    public void TheLaunchPlaneContainsTheMoonAfterTheParkingCoast()
    {
        var (universe, earth, moon) = World(dated: true);
        var site = LaunchSite.LoadFromJson(Path.Combine(SaturnVAscentFlight.DataDirectory(), "launch_sites", "kennedy.json"));
        const double coast = Apollo8FlightProfile.TliIgnitionSeconds - Apollo8FlightProfile.ParkingOrbitInsertionSeconds;
        double liftoff = universe.CurrentTime, arrival = liftoff + Apollo8FlightProfile.LoiIgnitionSeconds;
        var moonAtArrival = moon.PlanningElementsAt(arrival)!;
        var moonDirection = moonAtArrival.GetStateAtTime(arrival, earth.GM).position.Normalized;

        double OutOfPlaneDeg(double parkingCoast)
        {
            var window = LunarLaunchWindow.Evaluate(earth, moonAtArrival, site, liftoff,
                Apollo8FlightProfile.LoiIgnitionSeconds, parkingCoast, Apollo8FlightProfile.ParkingOrbitAltitudeM)!.Value;
            var pad = (site.GetPosition(earth, liftoff) - earth.Position).Normalized;
            double radius = earth.EquatorialRadius + Apollo8FlightProfile.ParkingOrbitAltitudeM;
            var (position, velocity) = CoastPrediction.From(earth, pad * radius,
                window.PlaneNormal.Cross(pad) * Math.Sqrt(earth.GM / radius), liftoff).RelativeTo(earth, liftoff + coast);
            return Math.Asin(position.Cross(velocity).Normalized.Dot(moonDirection)) * MathUtils.RAD_TO_DEG;
        }

        double fixedPlane = OutOfPlaneDeg(0.0), driftingPlane = OutOfPlaneDeg(coast);
        output.WriteLine($"Moon out of the parking plane at TLI: {fixedPlane:F3} deg before, {driftingPlane:F3} deg now.");
        Assert.InRange(Math.Abs(driftingPlane), 0.0, 0.05);
        Assert.True(Math.Abs(fixedPlane) > 0.2);
    }

    /// <summary>
    /// From orbits the Saturn V really flew into, with their plane errors, the aim must close without
    /// buying a plane change the S-IVB cannot pay.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("apollo8_1968.json")]
    [InlineData("apollo11_1969.json")]
    public void AFlownParkingOrbitClosesItsAimOnTheMoon(string? mission)
    {
        var root = SaturnVAscentFlight.DataDirectory();
        Universe Fresh()
        {
            var fresh = Universe.LoadFromDataDirectory(root);
            if (mission != null)
                MissionEnvironment.Apply(fresh, MissionDefinition.LoadFromJson(Path.Combine(root, "missions", mission)), root);
            return fresh;
        }
        var pad = Fresh();
        var site = LaunchSite.LoadFromJson(Path.Combine(root, "launch_sites", "kennedy.json"));
        var window = LunarLaunchWindow.FindNext(pad.GetBody("earth")!,
            pad.GetBody("moon")!.PlanningElementsAt(pad.CurrentTime + Apollo8FlightProfile.LoiIgnitionSeconds)!, site,
            pad.CurrentTime, Apollo8FlightProfile.LoiIgnitionSeconds, Apollo8FlightProfile.MinimumLaunchAzimuthDegrees,
            Apollo8FlightProfile.MaximumLaunchAzimuthDegrees,
            parkingCoastSeconds: Apollo8FlightProfile.TliIgnitionSeconds - Apollo8FlightProfile.ParkingOrbitInsertionSeconds,
            parkingAltitudeM: Apollo8FlightProfile.ParkingOrbitAltitudeM)!.Value;

        var flight = SaturnVAscentFlight.Fly(window.LiftoffTime, window.PlaneNormal, missionFile: mission);
        Assert.True(flight.Inserted);
        var (earth, moon, stack) = (flight.Earth, flight.Universe.GetBody("moon")!, flight.Vessel);
        double now = flight.Universe.CurrentTime;
        double departure = window.LiftoffTime + Apollo8FlightProfile.TliIgnitionSeconds;
        const double coast = Apollo8FlightProfile.LoiIgnitionSeconds - Apollo8FlightProfile.TliIgnitionSeconds;
        var position = stack.CenterOfMass - earth.Position;
        var velocity = stack.CenterOfMassVelocity - earth.Velocity;
        var conic = LunarTransferPlanner.Compute(earth.GM, moon.GM, moon.Radius, moon.SphereOfInfluence,
            OrbitalElements.FromStateVector(position, velocity, earth.GM, earth.Id, now),
            moon.PlanningElementsAt(departure + coast)!, departure, coast,
            Apollo8FlightProfile.InitialLunarPeriluneAltitudeM, windowSamples: 60);
        var plan = LunarTransferPlanner.CloseAim(conic, earth, moon, position, velocity, now);

        var judge = Fresh();
        judge.SetSimulationTime(now);
        var judgeEarth = judge.GetBody("earth")!;
        var (burn, parking) = CoastReference.Fly(judge, judgeEarth.Position + position, judgeEarth.Velocity + velocity,
            now, plan.BurnTime);
        var (time, radius) = CoastReference.Periapsis(judge, "moon", burn, parking + plan.InjectionDeltaV,
            plan.BurnTime, plan.ArrivalTime + 40_000.0);
        output.WriteLine($"injection {conic.InjectionDeltaVMag:F0} to {plan.InjectionDeltaVMag:F0} m/s, perilune "
            + $"{(radius - moon.Radius) / 1000:F2} km, {time - plan.ArrivalTime:F1} s late, arrival "
            + $"{(plan.ArrivalTime - conic.ArrivalTime) / 3600:F2} h from the conic plan.");
        Assert.InRange(radius - moon.Radius - Apollo8FlightProfile.InitialLunarPeriluneAltitudeM, -1_000.0, 1_000.0);
        Assert.InRange(time - plan.ArrivalTime, -30.0, 30.0);
        Assert.InRange(plan.ArrivalTime - conic.ArrivalTime, -4.0 * 3_600.0, 4.0 * 3_600.0);
        double impulse = stack.Parts.Parts.First(part => part.Definition.Id.StartsWith("saturn5_j2_sivb_engine")).Definition.IspVac;
        double available = impulse * 9.80665 * Math.Log(stack.TotalMass / (stack.TotalMass - flight.SivbPropellantKg));
        Assert.True(plan.InjectionDeltaVMag < available,
            $"The injection asks {plan.InjectionDeltaVMag:F0} m/s of a stage that holds {available:F0} m/s.");
    }
}
