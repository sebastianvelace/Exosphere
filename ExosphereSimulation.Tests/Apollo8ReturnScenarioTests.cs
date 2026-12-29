namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;
using Xunit;
using Xunit.Abstractions;
using static ExosphereSimulation.Tests.ApolloMissionFlight;

/// <summary>
/// Apollo 8 from the pad around the Moon to the Pacific on its own date, with the controllers the
/// mission director flies. Only thrust, attitude, staging and parachutes are commanded.
/// </summary>
public sealed class Apollo8ReturnScenarioTests(ITestOutputHelper output)
{
    [Fact]
    public void Apollo8ComesHomeAtItsHourToThePacific()
    {
        var (flight, liftoff) = FromThePad("apollo8_1968.json", "apollo8_saturn5_as503_1968.json",
            Apollo8FlightProfile.LoiIgnitionSeconds);
        var (universe, earth, craft) = (flight.Universe, flight.Earth, flight.Vessel);
        var moon = universe.GetBody("moon")!;
        string Get(double epoch) => ElapsedTime(epoch - liftoff);

        var arrival = Apollo8FlightProfile.Arrival(moon, liftoff);
        var plan = LunarTransferPlanner.PlanArrival(arrival, craft.CenterOfMass - earth.Position,
            craft.CenterOfMassVelocity - earth.Velocity, universe.CurrentTime, earth, moon,
            liftoff + Apollo8FlightProfile.TliIgnitionSeconds, Apollo8FlightProfile.InitialLunarPeriluneAltitudeM);
        double inclination = System.Math.Acos((craft.CenterOfMass - earth.Position).Cross(craft.CenterOfMassVelocity - earth.Velocity)
            .Normalized.Dot((earth.GetSurfacePosition(90.0, 0.0) - earth.Position).Normalized)) * MathUtils.RAD_TO_DEG;
        output.WriteLine($"parking orbit inclined {inclination:F2} deg (32.51)");
        double halfBurn = 0.5 * craft.TotalMass * plan.InjectionDeltaVMag / craft.GetMaximumThrust(earth);
        CoastUntil(universe, plan.BurnTime - halfBurn - 120.0);
        Fly(universe, craft, earth, TranslunarInjection.Create(plan, earth.GM, plan.BurnTime - halfBurn));
        Assert.NotNull(craft.Stage());
        Assert.Contains(craft.Parts.Parts, part => part.Definition.HasVehicleRole("command_module"));

        double perilune = moon.Radius + Apollo8FlightProfile.InitialLunarPeriluneAltitudeM;
        CoastUntil(universe, liftoff + Apollo8FlightProfile.MidcourseIgnitionSeconds);
        double outbound = Fly(universe, craft, earth, TranslunarCorrection.Create(craft, earth, moon, universe.CurrentTime,
            plan.ArrivalTime, plan.AimPosition, perilune, target: arrival));
        universe.TimeScale = 1_000.0;
        while (!TranslunarCorrection.IsTrimDue(universe, craft, moon)) universe.Tick(1.0 / 60.0);
        Fly(universe, craft, moon, TranslunarCorrection.CreateTrim(craft, moon, universe.CurrentTime, perilune));

        var insertion = new PeriapsisCaptureBurn(Apollo8FlightProfile.InitialLunarApoluneAltitudeM, 600.0);
        FlyAtPerilune(universe, craft, moon, insertion);
        output.WriteLine($"TLI {plan.InjectionDeltaVMag:F1} m/s, correction {outbound:F2} m/s, LOI cutoff {Get(universe.CurrentTime)} (69:12:27), {insertion.BurnSeconds:F1} s");
        CoastUntil(universe, universe.CurrentTime + Apollo8FlightProfile.CircularizationWaitSeconds);
        var circularization = new PeriapsisCaptureBurn(Apollo8FlightProfile.CircularLunarOrbitAltitudeM, 120.0);
        FlyAtPerilune(universe, craft, moon, circularization);
        output.WriteLine($"circular at {Get(universe.CurrentTime)} (73:35:16), {craft.TotalMass:F0} kg");

        var target = Apollo8FlightProfile.Return(earth, liftoff);
        CoastUntil(universe, liftoff + Apollo8FlightProfile.TeiIgnitionSeconds - Apollo8FlightProfile.TeiWindowSeconds);
        var home = TransearthInjectionPlanner.PlanReturn(target, earth, moon, craft.CenterOfMass - moon.Position,
            craft.CenterOfMassVelocity - moon.Velocity, universe.CurrentTime, universe.CurrentTime + 300.0);
        double half = 0.5 * craft.TotalMass * home.ImpulsiveDeltaV / craft.GetMaximumThrust(moon);
        CoastUntil(universe, home.BurnTime - half - 120.0);
        var tei = TransearthInjection.Create(home, moon.GM, home.BurnTime - half);
        Fly(universe, craft, moon, tei);
        double leaving = universe.CurrentTime;
        output.WriteLine($"TEI planned {home.ImpulsiveDeltaV:F1} m/s (1,072.6), cutoff {Get(leaving)} (89:22:40), {tei.BurnSeconds:F1} s (203.7)");

        universe.TimeScale = 1_000.0;
        while (universe.GetDominantBody(craft.Position) != earth) universe.Tick(1.0 / 60.0);
        double earthReturn = universe.CurrentTime, corrections = 0.0;
        for (int index = 0; index < TransearthCorrection.CorrectionCount; index++)
        {
            universe.TimeScale = index == TransearthCorrection.CorrectionCount - 1 ? 100.0 : 1_000.0;
            while (!TransearthCorrection.IsDue(index, universe.CurrentTime - earthReturn, PeriapsisCaptureBurn.TimeToPeriapsis(
                       craft.Position - earth.Position, craft.Velocity - earth.Velocity, earth.GM)))
                universe.Tick(1.0 / 60.0);
            double cutoff = TransearthCorrection.CutoffDeltaVFor(index);
            double flown = Fly(universe, craft, earth, index == 0
                ? TransearthCorrection.Create(craft, earth, universe.CurrentTime, target, cutoff)
                : TransearthCorrection.Create(craft, earth, universe.CurrentTime, target.PerigeeRadius, cutoff));
            output.WriteLine($"correction {index + 1} at {Get(universe.CurrentTime)}: {flown:F2} m/s");
            corrections += flown;
        }

        universe.TimeScale = 10.0;
        craft.Throttle = 0.0;
        craft.PitchYawRoll = Vector3d.Zero;
        while (earth.GetAltitude(craft.Position) > 800_000.0) universe.Tick(1.0 / 60.0);
        var serviceModule = craft.Parts.Parts.First(part => part.Definition.HasVehicleRole("service_module"));
        universe.AddVessel(craft.DeployPayload(serviceModule.InstanceId, "SM", new Vector3d(0.0, -0.5, 0.0))!);
        while (earth.GetAltitude(craft.Position) > Apollo8FlightProfile.EntryInterfaceAltitudeM)
        {
            craft.PitchYawRoll = CapsuleEntryGuidance.ComputeCommand(craft, earth);
            universe.TimeScale = 1.0;
            universe.Tick(StepSeconds);
        }
        double entry = universe.CurrentTime;
        var velocity = craft.CenterOfMassVelocity - earth.Velocity;
        double angle = System.Math.Asin(velocity.Normalized.Dot((craft.CenterOfMass - earth.Position).Normalized)) * MathUtils.RAD_TO_DEG;
        earth.GetGeodeticCoordinates(craft.Position, out double entryLatitude, out double entryLongitude, out _);
        output.WriteLine($"entry {Get(entry)} (146:46:13) at {entryLatitude:F2} N {entryLongitude:F2} E (20.83, -179.89), "
            + $"{velocity.Magnitude / 0.3048:F0} ft/s (36,221), {angle:F2} deg (-6.50)");

        double peak = 0.0, speed = craft.GetSurfaceVelocity(earth).Magnitude;
        bool open = false;
        while (earth.GetAltitude(craft.Position) > 2.0 && !craft.IsDestroyed && universe.CurrentTime < entry + 3_000.0)
        {
            double altitude = earth.GetAltitude(craft.Position);
            craft.PitchYawRoll = CapsuleEntryGuidance.ComputeCommand(craft, earth);
            if (!open && altitude <= 7_300.0) open = craft.DeployParachutes(earth) > 0;
            universe.Tick(StepSeconds);
            double now = craft.GetSurfaceVelocity(earth).Magnitude;
            if (altitude > 10_000.0) peak = System.Math.Max(peak, (speed - now) / StepSeconds / 9.80665);
            speed = now;
        }
        earth.GetGeodeticCoordinates(craft.Position, out double latitude, out double longitude, out _);
        var splash = earth.GetSurfacePosition(Apollo8FlightProfile.SplashdownLatitudeDeg, Apollo8FlightProfile.SplashdownLongitudeDeg)
            - earth.Position;
        double missKm = System.Math.Acos(splash.Normalized.Dot((craft.Position - earth.Position).Normalized)) * earth.Radius / 1_000.0;
        output.WriteLine($"splash {Get(universe.CurrentTime)} (147:00:42) at {latitude:F2} N {longitude:F2} E (8.10, -165.00), "
            + $"{missKm:F0} km off, {peak:F2} g (6.84), {speed:F1} m/s; corrections {corrections:F2} m/s");

        Assert.False(craft.IsDestroyed);
        Assert.InRange(home.ImpulsiveDeltaV, 0.97 * 1_072.6, 1.03 * 1_072.6);
        Assert.InRange(entry - leaving, Apollo8FlightProfile.TransearthTimeOfFlightSeconds - 10_800.0,
            Apollo8FlightProfile.TransearthTimeOfFlightSeconds + 10_800.0);
        Assert.InRange(corrections, 0.0, 10.0);
        Assert.InRange(angle, -6.8, -6.2);
        Assert.InRange(missKm, 0.0, 500.0);
    }
}
