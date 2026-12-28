namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// AS-503 and AS-506 flown on their published loads, engine ratings and event times, against the
/// record of the real flights: NASA SP-4029, tables Ascent Data and Launch Vehicle Propellant Usage.
/// Nothing in the vehicle data was fitted to these speeds, cutoff times or remaining loads, except the
/// F-1 flow growth, which comes from the largest S-IC acceleration.
/// </summary>
public sealed class SaturnVFlownAscentTests(ITestOutputHelper output)
{
    private const double Pound = 0.45359237, Foot = 0.3048;

    /// <summary>Boost milestones of the same tables: transonic pass, cutoff states over the ground and in space-fixed speed.</summary>
    private sealed record Milestones(double Mach1S, double MaxQS, double MaxQPa, double SicAltitudeM, double SicSpaceSpeed,
        double SiiCutoffS, double SiiAltitudeM, double SiiSpaceSpeed);

    private const double Psf = 47.88025898;
    private static readonly Milestones Apollo8Boost = new(61.48, 78.9, 776.938 * Psf, 65_750.0, 2_713.0, 524.04, 191_500.0, 6_821.0);
    private static readonly Milestones Apollo11Boost = new(66.3, 83.0, 735.17 * Psf, 66_100.0, 2_764.0, 548.22, 187_300.0, 6_916.0);

    private sealed record Flown(double SicCutoffS, double SicSpeedFps, double SicMaxAccelerationFps2,
        double SiiSpeedFps, double SiiMaxAccelerationFps2, double SiiResidualLb,
        double SivbCutoffS, double SivbLoxLb, double SivbHydrogenLb);

    private static readonly Flown Apollo8 = new(153.82, 7_727.36, 127.46, 21_068.14, 59.71, 9_683, 684.98, 132_220, 30_678);
    private static readonly Flown Apollo11 = new(161.63, 7_882.9, 126.67, 21_377.0, 58.53, 14_354, 699.33, 135_144, 31_736);

    [Trait("FidelityGate", "F6")]
    [Trait("GateKind", "historical")]
    [Theory]
    [InlineData("apollo8_saturn5_as503_1968.json", "apollo8_1968.json")]
    [InlineData("apollo11_saturn5_as506_1969.json", "apollo11_1969.json")]
    public void TheAscentRepeatsTheFlownSpeedsTimesAndLoads(string variant, string mission)
    {
        bool apollo11 = variant.Contains("as506", StringComparison.Ordinal);
        var flown = apollo11 ? Apollo11 : Apollo8;
        var boost = apollo11 ? Apollo11Boost : Apollo8Boost;
        double mach1 = 0, maxQ = 0, maxQTime = 0, sicAltitude = 0, sicSpace = 0, siiCutoff = 0, siiAltitude = 0, siiSpace = 0;
        double sicCutoff = 0, sicSpeed = 0, sicAcceleration = 0, siiSpeed = 0, siiAcceleration = 0, siiResidual = 0;
        var flight = SaturnVAscentFlight.Fly(variantFile: variant, missionFile: mission,
            afterTickWithBody: (vessel, earth, elapsed, sicAttached) =>
            {
                double speed = vessel.GetSurfaceVelocity(earth).Magnitude;
                double pressure = earth.AtmosphericPressureAt(vessel.Position, vessel.GetAltitude(earth));
                double altitude = vessel.GetAltitude(earth), air = vessel.GetAirRelativeVelocity(earth).Magnitude;
                double space = (vessel.CenterOfMassVelocity - earth.Velocity).Magnitude;
                double q = 0.5 * earth.AtmosphericDensityAt(vessel.Position, altitude) * air * air;
                if (q > maxQ) (maxQ, maxQTime) = (q, elapsed);
                if (mach1 == 0 && air > Math.Sqrt(1.4 * 287.05 * earth.AtmosphericTemperatureAt(vessel.Position, altitude))) mach1 = elapsed;
                double acceleration = vessel.Parts.ActiveEngines.Sum(e => e.GetThrustMagnitude(pressure)) / vessel.TotalMass;
                var sii = vessel.Parts.Parts.FirstOrDefault(p => p.Definition.HasVehicleRole("sii_tank"));
                if (sicAttached)
                {
                    sicSpeed = Math.Max(sicSpeed, speed);
                    sicAcceleration = Math.Max(sicAcceleration, acceleration);
                    if (vessel.Throttle > 0) (sicCutoff, sicAltitude, sicSpace) = (elapsed, altitude, space);
                }
                else if (sii != null)
                {
                    siiSpeed = Math.Max(siiSpeed, speed);
                    if (vessel.Throttle > 0 && acceleration > 1.0) (siiCutoff, siiAltitude, siiSpace) = (elapsed, altitude, space);
                    siiAcceleration = Math.Max(siiAcceleration, acceleration);
                    siiResidual = sii.LiquidFuel + sii.Oxidizer;
                }
            });
        Assert.True(flight.Inserted);
        var tank = flight.Vessel.Parts.Parts.Single(p => p.Definition.HasVehicleRole("sivb_tank"));

        var missed = new List<string>();
        void Compare(string what, double simulated, double real, double tolerance, string unit)
        {
            output.WriteLine($"{what,-28} {simulated,10:F1} {real,10:F1} {unit}");
            if (Math.Abs(simulated - real) > tolerance) missed.Add($"{what}: {simulated:F1} against {real:F1} {unit}");
        }

        Compare("Mach 1", mach1, boost.Mach1S, 5.0, "s");
        Compare("Maximum q", maxQ, boost.MaxQPa, 0.05 * boost.MaxQPa, "Pa");
        Compare("Maximum q time", maxQTime, boost.MaxQS, 5.5, "s");
        Compare("S-IC cutoff altitude", sicAltitude, boost.SicAltitudeM, 0.05 * boost.SicAltitudeM, "m");
        Compare("S-IC space-fixed speed", sicSpace, boost.SicSpaceSpeed, 0.02 * boost.SicSpaceSpeed, "m/s");
        Compare("S-II cutoff", siiCutoff, boost.SiiCutoffS, 5.0, "s");
        Compare("S-II cutoff altitude", siiAltitude, boost.SiiAltitudeM, 5_000.0, "m");
        Compare("S-II space-fixed speed", siiSpace, boost.SiiSpaceSpeed, 0.01 * boost.SiiSpaceSpeed, "m/s");
        Compare("S-IC cutoff", sicCutoff, flown.SicCutoffS, 2.5, "s");
        Compare("S-IC speed", sicSpeed, flown.SicSpeedFps * Foot, 25.0, "m/s");
        Compare("S-IC acceleration", sicAcceleration, flown.SicMaxAccelerationFps2 * Foot, 0.4, "m/s2");
        Compare("S-II speed", siiSpeed, flown.SiiSpeedFps * Foot, 50.0, "m/s");
        Compare("S-II acceleration", siiAcceleration, flown.SiiMaxAccelerationFps2 * Foot, 0.4, "m/s2");
        Compare("S-II propellant left", siiResidual, flown.SiiResidualLb * Pound, 3_000.0, "kg");
        Compare("S-IVB first cutoff", flight.InsertionElapsedSeconds, flown.SivbCutoffS, 8.0, "s");
        Compare("S-IVB oxygen left", tank.Oxidizer, flown.SivbLoxLb * Pound, 1_500.0, "kg");
        Compare("S-IVB hydrogen left", tank.LiquidFuel, flown.SivbHydrogenLb * Pound, 500.0, "kg");
        Assert.Empty(missed);
    }

    /// <summary>
    /// A crew that flies the pad by hand and hands over later still reaches orbit: straight up until the
    /// autopilot takes over, which then pitches over from where it is.
    /// </summary>
    [Theory]
    [InlineData(20.0)]
    [InlineData(35.0)]
    public void AnAutopilotEngagedAfterAVerticalClimbStillReachesOrbit(double handoverS)
    {
        var flight = SaturnVAscentFlight.Fly(variantFile: "apollo11_saturn5_as506_1969.json", untilElapsedSeconds: 10.0);
        var (universe, earth, vessel) = (flight.Universe, flight.Earth, flight.Vessel);
        double rangeZero = universe.CurrentTime - 10.0;
        while (universe.CurrentTime < rangeZero + handoverS)
        {
            vessel.PitchYawRoll = AttitudeGuidance.ComputeAxisPointingCommand(vessel.Orientation, Vector3d.Up,
                earth.GetGeodeticUp(vessel.Position), vessel.AngularVelocity, proportionalGain: 2.3,
                dampingGain: Apollo8FlightProfile.AscentDampingGain(vessel.GetPitchYawAngularAuthority(earth)));
            universe.Tick(0.02);
        }
        var autopilot = SaturnVAscentController.Resume(SaturnVAscentSchedule.For(vessel), SaturnVAscentFlight.MinimumParkingPeriapsisM,
            null, vessel, earth, rangeZero, universe.CurrentTime);
        while (autopilot.Phase != SaturnVAscentPhase.Orbit && universe.CurrentTime < rangeZero + 1_000.0 && !vessel.IsDestroyed)
        {
            var events = autopilot.Step(vessel, earth, universe.CurrentTime, earth.GetEastDirection(vessel.Position));
            if (events.HasFlag(SaturnVAscentEvents.EscapeTowerJettison))
                universe.AddVessel(vessel.DeployPayload(vessel.Parts.Parts.First(p =>
                    p.Definition.HasVehicleRole("launch_escape_system")).InstanceId, "LES", new Vector3d(0, 1.5, 0))!);
            if ((events & (SaturnVAscentEvents.FirstStageSeparation | SaturnVAscentEvents.SecondStageSeparation)) != 0)
                universe.AddVessel(vessel.Stage()!);
            if (vessel.TakePartDueToFallOff() is { } interstage)
                universe.AddVessel(vessel.DeployPayload(interstage.InstanceId, "interstage", Vector3d.Zero)!);
            universe.Tick(0.02);
        }
        double left = vessel.Parts.Parts.Where(p => p.Definition.HasVehicleRole("sivb_tank")).Sum(p => p.LiquidFuel + p.Oxidizer);
        output.WriteLine($"handover {handoverS:F0} s: {autopilot.Phase} at T+{universe.CurrentTime - rangeZero:F0} s, {left / 1000:F1} t left");
        Assert.Equal(SaturnVAscentPhase.Orbit, autopilot.Phase);
    }

    /// <summary>
    /// The whole way from the pad: the stack that flew the ascent, with its sloshing propellant and its
    /// J-2, injects itself towards the Moon. With an unsourced limit on the acceleration of the J-2
    /// gimbal the slosh drove the stack into a tumble, and with the wrong mixture ratio the S-IVB ran dry.
    /// </summary>
    [Trait("FidelityGate", "F5")]
    [Trait("GateKind", "historical")]
    [Theory]
    [InlineData("apollo8_saturn5_as503_1968.json", "apollo8_1968.json", 317.72)]
    [InlineData("apollo11_saturn5_as506_1969.json", "apollo11_1969.json", 346.83)]
    public void TheStackThatFlewTheAscentInjectsItselfTowardsTheMoon(string variant, string mission, double flownBurnS)
    {
        var root = SaturnVAscentFlight.DataDirectory();
        var pad = Universe.LoadFromDataDirectory(root);
        MissionEnvironment.Apply(pad, MissionDefinition.LoadFromJson(Path.Combine(root, "missions", mission)), root);
        const double transfer = Apollo8FlightProfile.LoiIgnitionSeconds - Apollo8FlightProfile.TliIgnitionSeconds;
        var window = LunarLaunchWindow.FindNext(pad.GetBody("earth")!,
            pad.GetBody("moon")!.PlanningElementsAt(pad.CurrentTime + Apollo8FlightProfile.LoiIgnitionSeconds)!,
            LaunchSite.LoadFromJson(Path.Combine(root, "launch_sites", "kennedy.json")),
            pad.CurrentTime, Apollo8FlightProfile.LoiIgnitionSeconds, Apollo8FlightProfile.MinimumLaunchAzimuthDegrees,
            Apollo8FlightProfile.MaximumLaunchAzimuthDegrees,
            parkingCoastSeconds: Apollo8FlightProfile.TliIgnitionSeconds - Apollo8FlightProfile.ParkingOrbitInsertionSeconds,
            parkingAltitudeM: Apollo8FlightProfile.ParkingOrbitAltitudeM)!.Value;
        var flight = SaturnVAscentFlight.Fly(window.LiftoffTime, window.PlaneNormal, variantFile: variant, missionFile: mission);
        Assert.True(flight.Inserted);
        var (universe, earth, stack) = (flight.Universe, flight.Earth, flight.Vessel);
        var moon = universe.GetBody("moon")!;
        Assert.True(universe.PropellantSloshEnabled);

        double departure = window.LiftoffTime + Apollo8FlightProfile.TliIgnitionSeconds;
        var position = stack.CenterOfMass - earth.Position;
        var velocity = stack.CenterOfMassVelocity - earth.Velocity;
        var plan = LunarTransferPlanner.CloseAim(LunarTransferPlanner.Compute(earth.GM, moon.GM, moon.Radius,
                moon.SphereOfInfluence,
                OrbitalElements.FromStateVector(position, velocity, earth.GM, earth.Id, universe.CurrentTime),
                moon.PlanningElementsAt(departure + transfer)!, departure, transfer,
                Apollo8FlightProfile.InitialLunarPeriluneAltitudeM, windowSamples: 60),
            earth, moon, position, velocity, universe.CurrentTime);

        double halfBurn = 0.5 * stack.TotalMass * plan.InjectionDeltaVMag / stack.GetMaximumThrust(earth);
        var burn = TranslunarInjection.Create(plan, earth.GM, plan.BurnTime - halfBurn);
        stack.Throttle = 0.0;
        stack.PitchYawRoll = Vector3d.Zero;
        // Warp steps end 180 s before ignition, as the mission director leaves the time warp.
        double wake = plan.BurnTime - halfBurn - 180.0;
        universe.TimeScale = 1_000.0;
        while (universe.CurrentTime < wake - 1e-6)
            universe.Tick(Math.Min(1.0 / 60.0, (wake - universe.CurrentTime) / 1_000.0 + 1e-9));
        universe.TimeScale = 1.0;
        stack.IsOnRails = false;
        stack.OrbitalState = null;

        double fastest = 0.0, lit = double.NaN;
        while (!burn.IsFinished && universe.CurrentTime < plan.BurnTime + 600.0)
        {
            burn.Advance(stack, earth, 0.02, universe.CurrentTime);
            if (stack.Throttle > 0.0)
            {
                if (double.IsNaN(lit)) lit = universe.CurrentTime;
                if (universe.CurrentTime > lit + 30.0) fastest = Math.Max(fastest, stack.AngularVelocity.Magnitude);
            }
            universe.Tick(0.02);
        }
        double left = stack.Parts.Parts.Where(p => p.Definition.HasVehicleRole("sivb_tank")).Sum(p => p.LiquidFuel + p.Oxidizer);
        output.WriteLine($"{burn.Status} {burn.BlockReason}: {plan.InjectionDeltaVMag:F0} m/s in {burn.BurnSeconds:F1} s "
            + $"(flown {flownBurnS:F1}), {left / 1000:F2} t left, fastest turn {fastest:F4} rad/s");
        Assert.Equal(LambertGuidedBurnStatus.Completed, burn.Status);
        Assert.InRange(burn.BurnSeconds, flownBurnS - 20.0, flownBurnS + 20.0);
        // The aim turns with the orbit, 0.0012 rad/s; a stack that wallows turns ten times faster.
        Assert.InRange(fastest, 0.0, 0.01);
        Assert.True(left > 1_000.0, $"The S-IVB ended the injection with {left:F0} kg.");
    }
}
