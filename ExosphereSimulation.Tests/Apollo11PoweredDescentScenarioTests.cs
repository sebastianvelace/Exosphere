namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Eagle's descent with no state assignment after the start: DOI lowers the perilune to 50,000 ft,
/// the DPS fires again at that perilune (PDI), and the quadratic guidance flies the braking and
/// approach phases before the 3 ft/s landing phase. The reference is NASA TN D-6846 (table I, the
/// premission events; table IV, the flown ones) and NASA SP-4029 for DOI: from PDI, fixed throttle
/// position at 0:26, throttle recovery at 6:24, high gate at 8:26 and 7,515 ft, low gate at 10:06
/// and 512 ft, flown touchdown at 12:35.
/// </summary>
public sealed class Apollo11PoweredDescentScenarioTests(ITestOutputHelper output)
{
    private const double Ft = 0.3048, Nmi = 1_852.0;
    /// <summary>The descent engine cannot run between 60 % and full thrust (10,500 lbf is 100 %).</summary>
    private const double BandBottom = 0.60 * 10_500.0 / 9_870.0, BandTop = 0.925 * 10_500.0 / 9_870.0;

    /// <summary>
    /// The first orbit is the one Eagle left: 63.7 by 56.0 n mi, DOI lit at 56.4 n mi and climbing
    /// (SP-4029), in the dated environment the mission flies. The second is the 60 n mi circular
    /// parking orbit the descent was designed from, in the default one.
    /// </summary>
    [Theory]
    [InlineData(63.7, 56.0, 56.4)]
    [InlineData(60.0, 60.0, 60.0)]
    public void EagleFliesThePublishedDescentProfileToASoftTouchdown(double apoluneNmi, double periluneNmi, double altitudeNmi)
    {
        var root = SaturnVAscentFlight.DataDirectory();
        var catalog = PartCatalog.LoadFromDirectory(Path.Combine(root, "parts"));
        var universe = Universe.LoadFromDataDirectory(root);
        if (apoluneNmi != periluneNmi)
            MissionEnvironment.Apply(universe,
                MissionDefinition.LoadFromJson(Path.Combine(root, "missions", "apollo11_1969.json")), root);
        var moon = universe.GetBody("moon")!;
        var eagle = VehicleVariantDefinition.LoadFromJson(Path.Combine(root, "vehicles",
            "apollo11_lm5_eagle_1969.json")).Build(catalog).ToVessel("Eagle", Apollo11FlightProfile.EagleVesselId);

        double radius = moon.Radius + altitudeNmi * Nmi;
        double apolune = moon.Radius + apoluneNmi * Nmi, perilune = moon.Radius + periluneNmi * Nmi;
        double speed = System.Math.Sqrt(moon.GM * (2.0 / radius - 2.0 / (apolune + perilune)));
        double tangential = System.Math.Sqrt(2.0 * moon.GM * apolune * perilune / (apolune + perilune)) / radius;
        double climb = System.Math.Sqrt(System.Math.Max(0.0, speed * speed - tangential * tangential));
        var tangent = Vector3d.Forward;
        double epoch = universe.CurrentTime;
        eagle.Position = moon.Position + Vector3d.Right * radius;
        eagle.Velocity = moon.Velocity + tangent * tangential + Vector3d.Right * climb;
        eagle.Orientation = Quaterniond.FromTo(Vector3d.Up, -tangent);
        eagle.ReferenceBodyId = moon.Id;
        eagle.SASEnabled = false;
        universe.AddVessel(eagle);
        universe.SetActiveVessel(eagle.Id);

        var descentStage = eagle.Parts.Parts.Single(part => part.Definition.HasVehicleRole("lunar_module_descent_stage"));
        var engine = eagle.Parts.Parts.Single(part => part.Definition.HasVehicleRole("lunar_module_descent_engine"));
        double loaded = descentStage.LiquidFuel + descentStage.Oxidizer;
        var descent = new LunarPoweredDescent();
        const double dt = 0.02;
        double ignition = double.NaN, fixedThrottle = double.NaN, recovery = double.NaN, highGate = double.NaN,
            lowGate = double.NaN, highGateAltitude = double.NaN, lowGateSpeed = double.NaN;
        double impulse = 0.0, insertionSeconds = 0.0, insertionDeltaV = double.NaN, commandedInBand = 0.0, deliveredInBand = 0.0;
        double approachTilt = 0.0, landingTilt = 0.0, nextTrace = 0.0;
        while (!descent.IsFinished && universe.CurrentTime - epoch < 12_000.0)
        {
            descent.Advance(eagle, moon, dt, universe.CurrentTime);
            // The half-orbit coast to perilune is unpowered: integrate it in coarser steps.
            universe.TimeScale = descent.Status == LunarPoweredDescentStatus.Coasting ? 50.0 : 1.0;
            var relative = eagle.Position - moon.Position;
            var surface = eagle.GetSurfaceVelocity(moon);
            double tilt = System.Math.Acos(System.Math.Clamp(
                eagle.Orientation.Rotate(Vector3d.Up).Dot(relative.Normalized), -1.0, 1.0)) * MathUtils.RAD_TO_DEG;
            double delivered = engine.EngineStates[0].ActualThrottle;
            if (delivered > 0.0 && descent.Status == LunarPoweredDescentStatus.DescentOrbitInsertion) insertionSeconds += dt;
            if (double.IsNaN(insertionDeltaV) && descent.Status == LunarPoweredDescentStatus.Coasting && delivered <= 0.0)
                insertionDeltaV = System.Math.Sqrt(moon.GM * (2.0 / radius - 2.0 / (apolune + perilune)))
                    - System.Math.Sqrt((eagle.Velocity - moon.Velocity).MagnitudeSquared
                        + 2.0 * moon.GM * (1.0 / radius - 1.0 / relative.Magnitude));
            impulse += engine.GetThrustMagnitude(0.0) * dt;
            if (eagle.Throttle is > BandBottom + 1e-9 and < BandTop) commandedInBand += dt;
            if (delivered is > BandBottom + 1e-9 and < BandTop) deliveredInBand += dt;
            double t = universe.CurrentTime - ignition;
            switch (descent.Status)
            {
                case LunarPoweredDescentStatus.Braking:
                    if (double.IsNaN(ignition)) (ignition, t) = (universe.CurrentTime, 0.0);
                    if (double.IsNaN(fixedThrottle) && eagle.Throttle >= 1.0) fixedThrottle = t;
                    if (double.IsNaN(recovery) && fixedThrottle > 0.0 && eagle.Throttle < 1.0) recovery = t;
                    break;
                case LunarPoweredDescentStatus.Approach or LunarPoweredDescentStatus.Terminal:
                    if (double.IsNaN(highGate)) (highGate, highGateAltitude) = (t, descent.AltitudeM);
                    if (double.IsNaN(lowGate) && descent.AltitudeM <= 512.0 * Ft) (lowGate, lowGateSpeed) = (t, surface.Magnitude);
                    // The turn from the braking attitude to the approach one takes a few seconds.
                    if (t > highGate + 5.0) approachTilt = System.Math.Max(approachTilt, tilt);
                    if (descent.AltitudeM < 30.0) landingTilt = System.Math.Max(landingTilt, tilt);
                    break;
            }
            if (t >= nextTrace)
            {
                output.WriteLine($"PDI+{t,5:F0} s alt {descent.AltitudeM / Ft,7:F0} ft, rate {surface.Dot(relative.Normalized) / Ft,6:F1} ft/s, "
                    + $"speed {surface.Magnitude / Ft,6:F0} ft/s, throttle {eagle.Throttle,5:F3}, tilt {tilt,4:F1}, {eagle.TotalMass:F0} kg, go {descent.TimeToGoSeconds:F1} s");
                nextTrace += 30.0;
            }
            universe.Tick(dt);
        }

        double remaining = descentStage.LiquidFuel + descentStage.Oxidizer;
        double contact = universe.CurrentTime - ignition;
        double specificImpulse = impulse / ((loaded - remaining) * 9.80665);
        output.WriteLine($"DOI {insertionSeconds:F1} s, {insertionDeltaV:F2} m/s; from PDI: fixed throttle {fixedThrottle:F1} s, "
            + $"recovery {recovery:F1} s, high gate {highGate:F1} s at {highGateAltitude / Ft:F0} ft, low gate {lowGate:F1} s at {lowGateSpeed / Ft:F0} ft/s, "
            + $"contact {contact:F1} s at {descent.TouchdownSpeedMps:F2} m/s; tilt after high gate {approachTilt:F1}, below 30 m {landingTilt:F1}");
        output.WriteLine($"status {descent.Status} {descent.BlockReason}, DPS left {remaining:F0} of {loaded:F0} kg, average specific impulse {specificImpulse:F1} s, "
            + $"in the band: commanded {commandedInBand:F2} s, delivered {deliveredInBand:F2} s");

        Assert.Equal(LunarPoweredDescentStatus.Landed, descent.Status);
        Assert.False(eagle.IsDestroyed);
        Assert.InRange(fixedThrottle, 24.0, 28.0);
        Assert.InRange(recovery, 384.0 - 30.0, 384.0 + 30.0);
        Assert.InRange(highGate, 506.0 - 30.0, 506.0 + 30.0);
        Assert.InRange(highGateAltitude, 0.9 * 7_515.0 * Ft, 1.1 * 7_515.0 * Ft);
        Assert.InRange(lowGate, 606.0 - 30.0, 606.0 + 30.0);
        Assert.InRange(contact, 756.0 - 30.0, 756.0 + 30.0);
        Assert.InRange(descent.TouchdownSpeedMps, 0.0, 1.2);
        Assert.True(approachTilt < 50.0, $"Tilted {approachTilt:F1}° after high gate: the crew could not see the site.");
        Assert.True(landingTilt < 10.0, $"Final let-down tilted {landingTilt:F1}°.");
        Assert.Equal(0.0, commandedInBand);
        // Throttling up after the trim and down at recovery crosses the band once each.
        Assert.True(deliveredInBand < 1.0, $"{deliveredInBand:F2} s delivered inside the band.");
        Assert.InRange(remaining, 200.0, 500.0);
        // Mean mission-average prediction for 14 engines, and its engine-to-engine deviation.
        Assert.InRange(specificImpulse, 300.6 - 0.9, 300.6 + 0.9);
        Assert.InRange(insertionSeconds, 28.0, 31.0);
        if (apoluneNmi != periluneNmi) Assert.InRange(insertionDeltaV, 23.3 - 0.5, 23.3 + 0.5);
    }

    /// <summary>
    /// A hand on the throttle meets the same engine as the guidance: continuous from 10 to 60 % of
    /// 10,500 lbf, and full thrust for anything above (TN D-6846).
    /// </summary>
    [Theory]
    [InlineData(0.05, 1_050.0)]
    [InlineData(0.30, 0.30 * 9_870.0)]
    [InlineData(0.63, 0.63 * 9_870.0)]
    [InlineData(0.65, 9_870.0)]
    [InlineData(0.85, 9_870.0)]
    [InlineData(1.00, 9_870.0)]
    public void HandFlownThrottleGivesOnlyThrustTheDescentEngineCanHold(double handle, double expectedLbf)
    {
        var root = SaturnVAscentFlight.DataDirectory();
        var universe = Universe.LoadFromDataDirectory(root);
        var moon = universe.GetBody("moon")!;
        var eagle = VehicleVariantDefinition.LoadFromJson(Path.Combine(root, "vehicles", "apollo11_lm5_eagle_1969.json"))
            .Build(PartCatalog.LoadFromDirectory(Path.Combine(root, "parts"))).ToVessel("Eagle", Apollo11FlightProfile.EagleVesselId);
        double radius = moon.Radius + 15_000.0;
        eagle.Position = moon.Position + Vector3d.Right * radius;
        eagle.Velocity = moon.Velocity + Vector3d.Forward * System.Math.Sqrt(moon.GM / radius);
        eagle.ReferenceBodyId = moon.Id;
        universe.AddVessel(eagle);
        universe.SetActiveVessel(eagle.Id);
        eagle.Throttle = handle;
        for (int i = 0; i < 200; i++) universe.Tick(0.02);

        var engine = eagle.Parts.Parts.Single(part => part.Definition.HasVehicleRole("lunar_module_descent_engine"));
        Assert.Equal(expectedLbf, engine.GetThrustMagnitude(0.0) / 4.4482216152605, 0.5);
    }
}
