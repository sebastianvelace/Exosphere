namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Mercury-Redstone 3, Mercury-Atlas 6 and Gemini-Titan VIII flown from the pad by the controller the game
/// uses, against the records of the flights (NASA SP-4001 appendix 3, SP-4012, TN D-1210-class reports).
/// One pitch number per rocket is calibrated: the last angle of the Redstone program to the flown apogee,
/// and the pitch-over of Atlas and Titan to the most propellant left at cutoff. Orbits of the last two are
/// where their guidance aims, so they prove that the vehicles reach them, not that the loads are right.
/// </summary>
public sealed class MercuryGeminiFlownAscentTests(ITestOutputHelper output)
{
    private const double Pound = 0.45359237, Foot = 0.3048;

    [Fact]
    public void FreedomSevenFliesItsArcAndItsEventsInTheOrderOfTheFlight()
    {
        var flight = new FlownAscentFlight("mercury_redstone3_freedom7_1961.json", "freedom7_1961.json");
        double cutoffSpeed = 0.0, retroPitch = double.NaN;
        flight.Ascend(events =>
        {
            if (events.HasFlag(FlownAscentEvents.EngineCutoff)) cutoffSpeed = flight.Vessel.GetSurfaceVelocity(flight.Earth).Magnitude;
        });
        double splash = flight.Return(MercuryRedstoneFlightProfile.Spacecraft, 1_200.0, events =>
        {
            if (events.HasFlag(MercurySpacecraftEvents.Retrofire)) retroPitch = RetroPitchDeg(flight);
        });
        var (range, bearing) = flight.FromPad();
        double miss = flight.DistanceKm(27.0 + 13.7 / 60.0, -(75.0 + 53.0 / 60.0));
        output.WriteLine($"apogee {flight.MaximumAltitudeM / 1000:F1} km, max q {flight.MaximumQPa / 1000:F1} kPa at {flight.MaximumQTime:F0} s, "
            + $"cutoff {cutoffSpeed:F0} m/s, range {range:F1} km, bearing {bearing:F2}, {miss:F1} km from the flown place, splash {splash:F0} s, "
            + $"retro pitch {retroPitch:F1}, retros {flight.RetroSpeedMps:F1} m/s");
        foreach (var (name, time) in flight.EventTimes) output.WriteLine($"  {name} {time:F1}");
        foreach (var (name, time) in flight.SpacecraftEventTimes) output.WriteLine($"  {name} {time:F1}");

        Assert.InRange(flight.MaximumAltitudeM / 1000.0, 187.5 - 10.0, 187.5 + 10.0);
        Assert.InRange(flight.MaximumQPa, 27_800.0 * 0.90, 27_800.0 * 1.10);
        Assert.InRange(cutoffSpeed, 6_550.0 * Foot * 0.97, 6_550.0 * Foot * 1.03);
        Assert.InRange(bearing, 105.2 - 1.0, 105.2 + 1.0);
        Assert.InRange(miss, 0.0, 30.0);
        Assert.InRange(splash, 922.0 - 60.0, 922.0 + 60.0);

        double[] order = [flight.EventTimes[FlownAscentEvents.EngineCutoff], flight.EventTimes[FlownAscentEvents.EscapeTowerJettison],
            flight.EventTimes[FlownAscentEvents.SpacecraftSeparation], flight.SpacecraftEventTimes[MercurySpacecraftEvents.Retrofire],
            flight.SpacecraftEventTimes[MercurySpacecraftEvents.RetroPackJettison]];
        double[] flown = [142.0, 142.5, 152.5, 315.0, 375.0];
        for (int i = 0; i < order.Length; i++) Assert.InRange(order[i], flown[i] - 5.0, flown[i] + 5.0);
        Assert.Equal(order.Order(), order);
        Assert.InRange(retroPitch, 34.0 - 3.0, 34.0 + 3.0);
        Assert.DoesNotContain(flight.Vessel.Parts.Parts, part => part.Definition.HasVehicleRole("retro_pack"));
    }

    [Trait("FidelityGate", "F1")]
    [Trait("GateKind", "historical")]
    [Fact]
    public void FriendshipSevenReachesItsOrbitAndComesBackWithItsPack()
    {
        var flight = new FlownAscentFlight("mercury_atlas6_friendship7_1962.json", "friendship7_1962.json");
        double launchMass = flight.Vessel.Parts.Parts.Where(IsSpacecraft).Sum(part => part.CurrentMass);
        flight.Ascend();
        flight.Universe.Tick(FlownAscentFlight.TickS);
        var orbit = flight.Orbit();
        double orbitMass = flight.Vessel.TotalMass, massAfterRetro = 0.0;
        double splash = flight.Return(MercuryAtlasFlightProfile.Spacecraft, 20_000.0, events =>
        {
            if (events.HasFlag(MercurySpacecraftEvents.RetrofireComplete)) massAfterRetro = flight.Vessel.TotalMass;
        });
        double miss = flight.DistanceKm(21.0 + 20.0 / 60.0, -(68.0 + 40.0 / 60.0));
        output.WriteLine($"orbit {orbit.PerigeeKm:F1} x {orbit.ApogeeKm:F1} km, i {orbit.InclinationDeg:F2}, max q {flight.MaximumQPa / 1000:F1} kPa "
            + $"at {flight.MaximumQTime:F0} s, {flight.MaximumLoadG:F2} g, masses {launchMass:F0} / {orbitMass:F0} / {massAfterRetro:F0} kg, "
            + $"retros {flight.RetroSpeedMps:F1} m/s, splash {splash:F0} s, {miss:F0} km from the flown place, range {flight.FromPad()}, lat {flight.Earth.GetLatitude(flight.Vessel.Position):F2}");
        foreach (var (name, time) in flight.EventTimes) output.WriteLine($"  {name} {time:F1}");
        foreach (var (name, time) in flight.SpacecraftEventTimes) output.WriteLine($"  {name} {time:F1}");

        Assert.InRange(orbit.PerigeeKm, 161.0 - 10.0, 161.0 + 10.0);
        Assert.InRange(orbit.ApogeeKm, 261.0 - 10.0, 261.0 + 10.0);
        Assert.InRange(orbit.InclinationDeg, 32.54 - 0.2, 32.54 + 0.2);
        Assert.InRange(flight.MaximumQPa, 47_000.0 * 0.90, 47_000.0 * 1.10);
        Assert.InRange(flight.EventTimes[FlownAscentEvents.BoosterEngineCutoff], 129.1, 130.1);
        Assert.InRange(flight.EventTimes[FlownAscentEvents.EscapeTowerJettison], 152.8, 153.8);
        Assert.InRange(flight.EventTimes[FlownAscentEvents.EngineCutoff], 301.4 - 10.0, 301.4 + 10.0);
        Assert.InRange(launchMass, 4_265.0 * Pound * 0.98, 4_265.0 * Pound * 1.02);
        Assert.InRange(orbitMass, 2_986.0 * Pound * 0.98, 2_986.0 * Pound * 1.02);
        Assert.InRange(massAfterRetro, 2_815.0 * Pound * 0.98, 2_815.0 * Pound * 1.02);
        // The 550 ft/s often quoted does not fit the published weights (at most 448 ft/s), the 1,000 lbf rating of
        // the motors (330 to 430 ft/s) or the landing: with 548 ft/s this flight comes down 1,040 km short.
        Assert.InRange(flight.RetroSpeedMps, 330.0 * Foot, 448.0 * Foot);
        Assert.Contains(flight.Vessel.Parts.Parts, part => part.Definition.HasVehicleRole("retro_pack"));
        Assert.InRange(splash, 17_723.0 - 60.0, 17_723.0 + 60.0);
        Assert.InRange(miss, 0.0, 150.0);
    }

    [Fact]
    public void GeminiEightReachesTheOrbitAndThePlaneOfItsFlight()
    {
        var flight = new FlownAscentFlight("gemini8_titan2_1966.json", "gemini8_1966.json");
        flight.Ascend();
        flight.Universe.Tick(FlownAscentFlight.TickS);
        var orbit = flight.Orbit();
        output.WriteLine($"orbit {orbit.PerigeeKm:F1} x {orbit.ApogeeKm:F1} km, i {orbit.InclinationDeg:F2}, max q {flight.MaximumQPa / 1000:F1} kPa, {flight.MaximumLoadG:F2} g");
        foreach (var (name, time) in flight.EventTimes) output.WriteLine($"  {name} {time:F1}");

        Assert.InRange(orbit.PerigeeKm, 159.9 - 5.0, 159.9 + 5.0);
        Assert.InRange(orbit.ApogeeKm, 271.9 - 5.0, 271.9 + 5.0);
        Assert.InRange(orbit.InclinationDeg, 28.9 - 0.2, 28.9 + 0.2);
        Assert.InRange(flight.EventTimes[FlownAscentEvents.BoosterEngineCutoff], 154.61 - 3.0, 154.61 + 3.0);
        Assert.InRange(flight.EventTimes[FlownAscentEvents.EngineCutoff], 337.5 - 10.0, 337.5 + 10.0);
    }

    [Fact]
    public void GeminiEightMeetsItsAgenaInTheFourthRevolutionAndDocksAtTheFlownMinute()
    {
        var flight = new FlownAscentFlight("gemini8_titan2_1966.json", "gemini8_1966.json", launch => launch.AddAgena());
        flight.Ascend();
        flight.Universe.Tick(FlownAscentFlight.TickS);
        var orbit = flight.Orbit();
        output.WriteLine($"orbit {orbit.PerigeeKm:F1} x {orbit.ApogeeKm:F1} km, i {orbit.InclinationDeg:F2}, {TrailDeg(flight):F2} degrees behind");
        double insertionTrail = TrailDeg(flight);
        var ends = new Dictionary<GeminiChasePhase, double>();
        var speeds = new Dictionary<GeminiChasePhase, double>();
        double docking = flight.ChaseAgena(26_000.0, (phase, chase) =>
        {
            ends[phase] = flight.Elapsed;
            speeds[phase] = chase.LastDeltaVMps;
            var after = flight.Orbit();
            output.WriteLine($"  {phase} over at {flight.Elapsed:F0} s, {chase.LastDeltaVMps:F1} m/s, {after.PerigeeKm:F1} x {after.ApogeeKm:F1} km, "
                + $"{(flight.Vessel.Position - flight.Agena!.Position).Magnitude / 1000:F2} km, {flight.Vessel.Parts.TotalMonopropellant:F0} kg {chase.BlockReason}");
        });
        output.WriteLine($"  in formation at {flight.FormationTime:F0} s, docked at {docking:F0} s");

        Assert.InRange(orbit.PerigeeKm, 159.9 - 5.0, 159.9 + 5.0);
        Assert.InRange(orbit.ApogeeKm, 271.9 - 5.0, 271.9 + 5.0);
        Assert.InRange(orbit.InclinationDeg, 28.9 - 0.2, 28.9 + 0.2);
        Assert.InRange(insertionTrail, 16.4, 17.4);
        // Flown: 49 ft/s at the second apogee and 61 ft/s for the coelliptic orbit.
        Assert.InRange(speeds[GeminiChasePhase.PhaseAdjust], 12.0, 19.0);
        Assert.InRange(speeds[GeminiChasePhase.Coelliptic], 12.0, 22.0);
        // SP-4203: terminal phase at 5:14:56 and braking over at 5:43:09; the chronology of SP-4002 has the rendezvous at 5:58.
        Assert.InRange(ends[GeminiChasePhase.TerminalPhase], 18_896.0 - 180.0, 18_896.0 + 180.0);
        Assert.InRange(flight.FormationTime, 21_480.0 - 600.0, 21_480.0 + 600.0);
        Assert.InRange(flight.FormationTime, 20_589.0 - 600.0, 20_589.0 + 600.0);
        Assert.InRange(docking, 23_596.0 - 600.0, 23_596.0 + 600.0);
    }

    /// <summary>Angle by which the spacecraft is behind the Agena along its orbit.</summary>
    private static double TrailDeg(FlownAscentFlight flight)
    {
        var chaser = flight.Vessel.Position - flight.Earth.Position;
        var target = flight.Agena!.Position - flight.Earth.Position;
        var normal = target.Cross(flight.Agena.Velocity - flight.Earth.Velocity).Normalized;
        return System.Math.Atan2(chaser.Cross(target).Dot(normal), chaser.Dot(target)) * MathUtils.RAD_TO_DEG;
    }

    [Theory]
    [InlineData(-0.1, 0)]
    [InlineData(0.0, 1)]
    [InlineData(4.9, 1)]
    [InlineData(5.0, 2)]
    [InlineData(10.0, 2)]
    [InlineData(15.0, 1)]
    [InlineData(20.0, 0)]
    public void TheRetroMotorsRippleFiveSecondsApart(double sinceRetrofire, int lit) =>
        Assert.Equal(lit, MercurySpacecraftSequence.LitRetroMotors(sinceRetrofire));

    private static bool IsSpacecraft(Exosphere.Simulation.Parts.Part part) =>
        part.Definition.HasVehicleRole("capsule") || part.Definition.HasVehicleRole("retro_pack")
        || part.Definition.HasVehicleRole("escape_tower") || part.Definition.HasVehicleRole("spacecraft_separation");

    /// <summary>Angle of the small end below the horizon, opposite to the flight, as the crew reads it.</summary>
    private static double RetroPitchDeg(FlownAscentFlight flight) => -System.Math.Asin(
        flight.Vessel.Orientation.Rotate(Vector3d.Up).Dot(flight.Earth.GetGeodeticUp(flight.Vessel.Position))) * MathUtils.RAD_TO_DEG;
}
