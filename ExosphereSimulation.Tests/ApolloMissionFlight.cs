namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;
using Xunit;

/// <summary>What the pad-to-landing flights of the lunar missions share.</summary>
internal static class ApolloMissionFlight
{
    public const double StepSeconds = 0.02;

    /// <summary>Parking orbit of a dated mission, launched into the plane that holds the Moon at its arrival.</summary>
    /// <param name="arrivalSeconds">Range time of the arrival at the Moon (s).</param>
    public static (SaturnVAscentResult Flight, double Liftoff) FromThePad(string mission, string vehicle, double arrivalSeconds,
        double aimLeadSeconds = LunarLaunchWindow.FarSideAimLeadSeconds)
    {
        var root = SaturnVAscentFlight.DataDirectory();
        var pad = Universe.LoadFromDataDirectory(root);
        MissionEnvironment.Apply(pad, MissionDefinition.LoadFromJson(Path.Combine(root, "missions", mission)), root);
        double liftoff = pad.CurrentTime;
        var window = LunarLaunchWindow.FindNext(pad.GetBody("earth")!,
            pad.GetBody("moon")!.PlanningElementsAt(liftoff + arrivalSeconds)!,
            LaunchSite.LoadFromJson(Path.Combine(root, "launch_sites", "kennedy.json")), liftoff, arrivalSeconds,
            Apollo8FlightProfile.MinimumLaunchAzimuthDegrees, Apollo8FlightProfile.MaximumLaunchAzimuthDegrees,
            parkingCoastSeconds: Apollo8FlightProfile.TliIgnitionSeconds - Apollo8FlightProfile.ParkingOrbitInsertionSeconds,
            parkingAltitudeM: Apollo8FlightProfile.ParkingOrbitAltitudeM,
            aimLeadSeconds: aimLeadSeconds)!.Value;
        var flight = SaturnVAscentFlight.Fly(planeNormal: window.PlaneNormal, variantFile: vehicle, missionFile: mission);
        Assert.True(flight.Inserted);
        return (flight, liftoff);
    }

    /// <summary>Ground elapsed time as the mission reports print it, h:mm:ss.</summary>
    public static string ElapsedTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(System.Math.Round(seconds));
        return $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}";
    }

    public static double SecondsToPerilune(Vessel vessel, CelestialBody moon) => PeriapsisCaptureBurn.TimeToPeriapsis(
        vessel.CenterOfMass - moon.Position, vessel.CenterOfMassVelocity - moon.Velocity, moon.GM);

    /// <summary>Warp far from the burn and one physics step per tick near it.</summary>
    public static void Pace(Universe universe, double untilBurn, double leadSeconds) =>
        universe.TimeScale = untilBurn > leadSeconds && untilBurn < 40_000.0 && universe.ActiveVessel!.Throttle <= 0.0
            ? 50.0 : 1.0;

    public static void CoastUntil(Universe universe, double time)
    {
        foreach (var vessel in universe.Vessels)
            (vessel.Throttle, vessel.PitchYawRoll, vessel.SASEnabled) = (0.0, Vector3d.Zero, false);
        universe.TimeScale = 1_000.0;
        while (universe.CurrentTime < time - 1e-6)
            universe.Tick(System.Math.Min(1.0 / 60.0, (time - universe.CurrentTime) / 1_000.0 + 1e-9));
        universe.TimeScale = 1.0;
    }

    /// <summary>Coasts to the perilune ahead and flies the burn that lowers the apolune there.</summary>
    public static void FlyAtPerilune(Universe universe, Vessel vessel, CelestialBody moon, PeriapsisCaptureBurn burn)
    {
        while (!burn.IsFinished)
        {
            Pace(universe, SecondsToPerilune(vessel, moon), 900.0);
            burn.Advance(vessel, moon, StepSeconds * universe.TimeScale, universe.CurrentTime);
            universe.Tick(StepSeconds);
        }
        Assert.Equal(PeriapsisCaptureBurnStatus.Completed, burn.Status);
    }

    /// <summary>Flies a guided burn and returns the velocity it started with to gain (m/s).</summary>
    public static double Fly(Universe universe, Vessel vessel, CelestialBody body, LambertGuidedBurn burn)
    {
        universe.TimeScale = 1.0;
        double initial = double.NaN, timeout = universe.CurrentTime + 1_500.0;
        while (!burn.IsFinished && universe.CurrentTime < timeout)
        {
            burn.Advance(vessel, body, StepSeconds, universe.CurrentTime);
            if (double.IsNaN(initial)) initial = burn.RemainingDeltaVMps;
            universe.Tick(StepSeconds);
        }
        Assert.Equal(LambertGuidedBurnStatus.Completed, burn.Status);
        return initial;
    }
}
