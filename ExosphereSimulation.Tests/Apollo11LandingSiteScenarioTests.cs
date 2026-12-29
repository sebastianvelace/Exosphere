namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;
using Xunit;
using Xunit.Abstractions;
using static ExosphereSimulation.Tests.ApolloMissionFlight;

/// <summary>
/// Apollo 11 from the pad to Tranquility Base on its own date, with the controllers the mission
/// director flies. The transposition and docking are skipped: the docked stack takes over the state
/// that the S-IVB left. Everything after that is thrust, attitude and coast.
/// </summary>
public sealed class Apollo11LandingSiteScenarioTests(ITestOutputHelper output)
{
    [Fact]
    public void EagleLandsAtTranquilityBaseAtItsHourAndInDaylight()
    {
        const string mission = "apollo11_1969.json";
        var (flight, liftoff) = FromThePad(mission, "apollo11_saturn5_as506_1969.json", Apollo11FlightProfile.LoiIgnitionSeconds);
        var (universe, earth, stack) = (flight.Universe, flight.Earth, flight.Vessel);
        var moon = universe.GetBody("moon")!;
        string Get(double epoch) => ElapsedTime(epoch - liftoff);

        // Injection to the arrival that puts the landing revolution over the site at its hour.
        var landing = Apollo11FlightProfile.Landing(liftoff);
        var plan = LunarTransferPlanner.PlanLanding(landing, stack.CenterOfMass - earth.Position,
            stack.CenterOfMassVelocity - earth.Velocity, universe.CurrentTime, earth, moon,
            liftoff + Apollo11FlightProfile.TliIgnitionSeconds, liftoff + Apollo11FlightProfile.LoiIgnitionSeconds,
            Apollo11FlightProfile.InitialLunarPeriluneAltitudeM);
        double halfBurn = 0.5 * stack.TotalMass * plan.InjectionDeltaVMag / stack.GetMaximumThrust(earth);
        var tli = TranslunarInjection.Create(plan, earth.GM, plan.BurnTime - halfBurn);
        CoastUntil(universe, plan.BurnTime - halfBurn - 120.0);
        Fly(universe, stack, earth, tli);
        output.WriteLine($"TLI {plan.InjectionDeltaVMag:F1} m/s planned, {tli.BurnSeconds:F1} s, arrival planned at {Get(plan.ArrivalTime)}");

        var (csm, eagle) = Apollo11Stack.AddTo(universe, earth, stack.Position, stack.Velocity);
        universe.RemoveVessel(stack);

        double perilune = moon.Radius + Apollo11FlightProfile.InitialLunarPeriluneAltitudeM;
        CoastUntil(universe, liftoff + Apollo11FlightProfile.MidcourseIgnitionSeconds);
        var midcourse = TranslunarCorrection.Create(csm, earth, moon, universe.CurrentTime, plan.ArrivalTime,
            plan.AimPosition, perilune, out double periluneError, target: landing.Arrival(moon, plan.ArrivalTime));
        double corrected = Fly(universe, csm, earth, midcourse);
        output.WriteLine($"midcourse {corrected:F2} m/s, perilune error {periluneError:F0} m");
        Assert.InRange(corrected, 0.0, 10.0);

        universe.TimeScale = 1_000.0;
        while (!TranslunarCorrection.IsTrimDue(universe, csm, moon)) universe.Tick(1.0 / 60.0);
        double trimmed = Fly(universe, csm, moon, TranslunarCorrection.CreateTrim(csm, moon, universe.CurrentTime, perilune));

        var loi = new PeriapsisCaptureBurn(Apollo11FlightProfile.InitialLunarApoluneAltitudeM, 600.0);
        FlyAtPerilune(universe, csm, moon, loi);
        double cutoff = universe.CurrentTime;
        output.WriteLine($"trim {trimmed:F2} m/s; LOI at {Get(cutoff - loi.BurnSeconds)} for {loi.BurnSeconds:F1} s to "
            + $"{loi.PeriapsisAltitudeM / 1852:F1} x {loi.ApoapsisAltitudeM / 1852:F1} n mi (flown 75:49:50, 357.5 s, 60.0 x 169.7)");

        CoastUntil(universe, cutoff + Apollo11FlightProfile.CircularizationWaitSeconds);
        var shaping = new ApsidesTargetBurn(Apollo11FlightProfile.LunarOrbitPericynthionAltitudeM,
            Apollo11FlightProfile.LunarOrbitApocynthionAltitudeM, 120.0);
        while (!shaping.IsFinished)
        {
            Pace(universe, SecondsToPerilune(csm, moon), 900.0);
            shaping.Advance(csm, moon, StepSeconds * universe.TimeScale, universe.CurrentTime);
            universe.Tick(StepSeconds);
        }
        output.WriteLine($"second burn done at {Get(universe.CurrentTime)}, {shaping.BurnSeconds:F1} s to "
            + $"{shaping.PeriapsisAltitudeM / 1852:F1} x {shaping.ApoapsisAltitudeM / 1852:F1} n mi (flown 80:11:37, 16.9 s)");
        Assert.Equal(PeriapsisCaptureBurnStatus.Completed, shaping.Status);

        CoastUntil(universe, liftoff + Apollo11FlightProfile.UndockingSeconds);
        Assert.True(universe.Undock(Apollo11FlightProfile.DockingConnectionId, Apollo11FlightProfile.UndockingSeparationSpeedMps));
        universe.SetActiveVessel(eagle.Id);
        CoastUntil(universe, liftoff + Apollo11FlightProfile.DescentOrbitInsertionSeconds
            - Apollo11FlightProfile.DescentOrbitInsertionWindowSeconds);
        double wait = LunarPoweredDescent.SecondsToDescentOrbitInsertion(eagle, moon,
            landing.LatitudeDeg, landing.LongitudeDeg, universe.CurrentTime);
        double insertion = universe.CurrentTime + wait;
        CoastUntil(universe, insertion - Apollo11FlightProfile.DescentAttitudeLeadSeconds);
        var descent = new LunarPoweredDescent(landing.LatitudeDeg, landing.LongitudeDeg, insertion);
        double pdi = double.NaN, pdiAltitude = double.NaN;
        while (!descent.IsFinished && universe.CurrentTime < insertion + 12_000.0)
        {
            descent.Advance(eagle, moon, StepSeconds, universe.CurrentTime);
            universe.TimeScale = descent.Status == LunarPoweredDescentStatus.Coasting ? 50.0 : 1.0;
            if (double.IsNaN(pdi) && descent.Status == LunarPoweredDescentStatus.Braking)
                (pdi, pdiAltitude) = (universe.CurrentTime, descent.AltitudeM);
            universe.Tick(StepSeconds);
        }

        double touchdown = universe.CurrentTime;
        moon.GetGeodeticCoordinates(eagle.Position, out double latitude, out double longitude, out _);
        var site = moon.GetSurfacePosition(landing.LatitudeDeg, landing.LongitudeDeg) - moon.Position;
        var up = (eagle.Position - moon.Position).Normalized;
        double missKm = System.Math.Acos(System.Math.Clamp(up.Dot(site.Normalized), -1.0, 1.0)) * moon.Radius / 1_000.0;
        var sun = (universe.GetBody("sun")!.Position - eagle.Position).Normalized;
        double sunElevation = System.Math.Asin(sun.Dot(up)) * MathUtils.RAD_TO_DEG;
        output.WriteLine($"DOI {Get(insertion)} (101:36:14), PDI {Get(pdi)} (102:33:05) at {pdiAltitude / 1000:F1} km, "
            + $"contact {Get(touchdown)} (102:45:40) at {descent.TouchdownSpeedMps:F2} m/s, {latitude:F4} N {longitude:F4} E, "
            + $"{missKm:F2} km from the site, Sun {sunElevation:F2} deg high");
        Assert.Equal(LunarPoweredDescentStatus.Landed, descent.Status);
        Assert.InRange(missKm, 0.0, 10.0);
        Assert.InRange(touchdown - landing.LandingTime, -300.0, 300.0);
        Assert.InRange(sunElevation, 10.8 - 1.0, 10.8 + 1.0);
    }
}
