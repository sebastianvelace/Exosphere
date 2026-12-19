namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// The Flight 15 catch burn flown from the 4 km glide against the landing burns read off the
/// SpaceX webcast overlays (docs/research/starship_aero/data/landing_flip_video_timing.json,
/// <c>webcast_telemetry</c> and <c>flight15_spacex_telemetry</c>): first light near 1 km, a
/// low-thrust start before the pitch-up, vertical about 5 s after first light with almost no
/// speed rise, and a burn of about 19 s.
/// </summary>
public sealed class Flight15FlownLandingBurnTests(ITestOutputHelper output)
{
    internal sealed record FlownBurn(
        bool Caught, string Outcome, double IgnitionClearanceM, double IgnitionSpeedMps,
        double HoldEndS, double PitchUpStartS, double VerticalS, double VerticalClearanceM,
        double SpeedRiseMps, double PeakDecelerationMps2, double ThreeToTwoS, double BurnS,
        double MaximumTiltAfterVerticalDeg, string Steps, double IgnitionMissM = double.NaN, double IgnitionGlideMps = double.NaN, double MainstageS = double.NaN,
        double MaximumThrowMps = double.NaN, double HoldSpeedRiseMps = double.NaN, double HoldTiltChangeDeg = double.NaN,
        double TwoToOneS = double.NaN, double SurfaceSpeedRiseMps = double.NaN, double SurfacePeakMps2 = double.NaN);

    // Only count adjacent transitions. A missing event is not an event at ignition.
    private static double TransitionTime(IReadOnlyList<TowerCatchEngineStep> steps, int from, int to)
    {
        double time = double.NaN;
        for (int i = 1; i < steps.Count; i++)
            if (steps[i - 1].EngineCount == from && steps[i].EngineCount == to)
            {
                if (!double.IsNaN(time)) return double.NaN;
                time = steps[i].TimeS;
            }
        return time;
    }

    [Fact]
    public void EngineTimingPreservesPrecisionAndDistinguishesSkippedSteps()
    {
        TowerCatchEngineStep[] steps = [new(0, 3), new(10.02, 2), new(18.52, 1)];
        Assert.Equal(10.02, TransitionTime(steps, 3, 2));
        Assert.Equal(18.52, TransitionTime(steps, 2, 1));
        Assert.True(double.IsNaN(TransitionTime(steps, 1, 0)));
        Assert.True(double.IsNaN(TransitionTime([new(0, 3), new(12, 1)], 2, 1)));
    }

    /// <summary>
    /// Flies a fixture capture, or with <c>chapter[:northShiftM[:upstreamShiftM]]</c> the archived 70 km comparison entry
    /// (<see cref="Flight15CatchBench.FromLegacyEntry"/>), optionally shifted north for sweeps.
    /// </summary>
    internal static FlownBurn Fly(string capture, double hz, Action<TowerCatchBurnDefinition>? edit = null,
        Action<Exosphere.Simulation.Vessel>? shipEdit = null, Action<string>? trace = null,
        Action<Exosphere.Simulation.Construction.PartCatalog>? catalogEdit = null, bool alignArms = false,
        TowerCatchBurnDefinition? profile = null, Action<Flight15CatchBench>? prepare = null,
        Action<Flight15CatchBench>? observe = null)
    {
        bool shipped = capture.StartsWith("game", StringComparison.Ordinal);
        var definition = profile ?? TowerCatchBurnTests.Bench.Definition();
        edit?.Invoke(definition);
        var bench = shipped ? Flight15CatchBench.FromCandidateEntry(definition, catalogEdit,
                upstreamShiftM: capture.Split(':').Length > 2
                    ? double.Parse(capture.Split(':')[2], System.Globalization.CultureInfo.InvariantCulture) : 0.0,
                northShiftM: capture.Contains(':')
                    ? double.Parse(capture.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture) : 1_500.0)
            : capture.StartsWith("chapter", StringComparison.Ordinal)
            ? Flight15CatchBench.FromLegacyEntry(definition,
                upstreamShiftM: capture.Split(':').Length > 2
                    ? double.Parse(capture.Split(':')[2], System.Globalization.CultureInfo.InvariantCulture) : 0.0,
                northShiftM: capture.Contains(':')
                    ? double.Parse(capture.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture) : 0.0,
                catalogEdit: catalogEdit)
            : Flight15CatchBench.Restore(capture, definition, catalogEdit);
        bench.PhysicalDescent = Flight15CatchBench.Flight15Descent();
        bench.AlignArmsWithIgnitionApproach = alignArms;
        var ship = bench.Ship;
        shipEdit?.Invoke(ship);
        prepare?.Invoke(bench);
        double ignitionSpeed = double.NaN, speedRise = 0.0, peak = 0.0;
        // Preserve the historical rotating datum metrics. The cockpit uses the
        // center of mass relative to the rotating surface, which excludes the
        // pitch-rate contribution at the ship base.
        var earth = bench.Universe.Bodies.First();
        double initialSurface = double.NaN, lastSurface = double.NaN, surfaceRise = 0, surfacePeak = 0;
        bool pinsTouched = false;
        double pitchUp = double.NaN, vertical = double.NaN, verticalClearance = double.NaN, tiltAfter = 0.0;
        double ignitionTilt = double.NaN, lastSpeed = double.NaN, lastTime = double.NaN, maximumThrow = 0.0;
        double holdRise = 0.0, holdTilt = 0.0, lastTrace = double.NegativeInfinity;
        bench.OnControlStep = b =>
        {
            observe?.Invoke(b);
            if (b.Burn == null) return;
            double t = b.Burn.ElapsedS(b.Universe);
            var up = ship.CatchTargetUpWorld.Normalized;
            var relative = ship.Velocity - ship.CatchTargetVelocityWorld;
            double speed = relative.Magnitude;
            double surface = ship.GetSurfaceVelocity(earth).Magnitude;
            if (double.IsNaN(initialSurface)) initialSurface = surface;
            if (double.IsNaN(vertical)) surfaceRise = System.Math.Max(surfaceRise, surface - initialSurface);
            double tilt = System.Math.Acos(System.Math.Clamp(
                ship.Orientation.Rotate(Vector3d.Up).Normalized.Dot(up), -1.0, 1.0)) * MathUtils.RAD_TO_DEG;
            if (double.IsNaN(ignitionSpeed)) { ignitionSpeed = speed; ignitionTilt = tilt; }
            if (double.IsNaN(vertical)) speedRise = System.Math.Max(speedRise, speed - ignitionSpeed);
            if (double.IsNaN(b.Burn.StartHoldEndS))
            {
                holdRise = System.Math.Max(holdRise, speed - ignitionSpeed);
                holdTilt = System.Math.Max(holdTilt, System.Math.Abs(tilt - ignitionTilt));
            }
            maximumThrow = System.Math.Max(maximumThrow, (relative - up * relative.Dot(up)).Magnitude);
            if (double.IsNaN(pitchUp) && tilt < ignitionTilt - 5.0) pitchUp = t;
            if (double.IsNaN(vertical) && tilt < 15.0)
            {
                vertical = t;
                verticalClearance = TowerCatchBurn.UprightPinClearanceM(ship, b.Universe.CurrentTime);
            }
            else if (!double.IsNaN(vertical) && t < vertical + 6.0) tiltAfter = System.Math.Max(tiltAfter, tilt);
            // The flown peak is the powered braking read off the broadcast speed; the pins
            // striking the rails is a contact impulse, not engine deceleration.
            pinsTouched |= ship.LastCatchContact is { ContactCount: > 0 };
            if (!pinsTouched && !double.IsNaN(lastSpeed) && t > 0.5 && b.Universe.CurrentTime > lastTime)
            {
                double dt = b.Universe.CurrentTime - lastTime;
                peak = System.Math.Max(peak, (lastSpeed - speed) / dt);
                surfacePeak = System.Math.Max(surfacePeak, (lastSurface - surface) / dt);
            }
            lastSurface = surface;
            lastSpeed = speed; lastTime = b.Universe.CurrentTime;
            if (trace != null && t - lastTrace >= 0.25)
            {
                lastTrace = t;
                var horizontal = relative - up * relative.Dot(up);
                var offset = ship.Position - ship.GetCatchTargetPositionAt(b.Universe.CurrentTime);
                offset -= up * offset.Dot(up);
                var axis = ship.Orientation.Rotate(Vector3d.Up).Normalized;
                var axisH = axis - up * axis.Dot(up);
                double lean = axisH.MagnitudeSquared > 1e-9 && horizontal.MagnitudeSquared > 1e-6
                    ? axisH.Normalized.Dot(horizontal.Normalized) : 0.0;
                trace($"t={t:F2} {b.Burn.Phase} tilt={tilt:F0} leanDotV={lean:F2} vz={relative.Dot(up):F1} vh={horizontal.Magnitude:F1} off={offset.Magnitude:F0} offDotV={(offset.MagnitudeSquared > 1 && horizontal.MagnitudeSquared > 1e-6 ? offset.Normalized.Dot(horizontal.Normalized) : 0):F2} thr={ship.Throttle:F2} roll={TowerCatchBurn.PinRollErrorRad(ship.Orientation, up, ship.CatchTargetRails.ArmAxisWorld) * MathUtils.RAD_TO_DEG:F0} offArms={(offset.MagnitudeSquared > 1 ? System.Math.Acos(System.Math.Abs(offset.Normalized.Dot(ship.CatchTargetRails.ArmAxisWorld.Normalized))) * MathUtils.RAD_TO_DEG : 0):F0} n={b.Burn.EngineSteps.LastOrDefault().EngineCount} w={ship.AngularVelocity.Magnitude * MathUtils.RAD_TO_DEG:F0} h={TowerCatchBurn.UprightPinClearanceM(ship, b.Universe.CurrentTime):F0} ttg={b.Burn.LastTimeToGoS:F1} cmd={b.Burn.LastHorizontalAccelerationCommand.Magnitude:F1}");
            }
        };
        if (capture.StartsWith("ignition", StringComparison.Ordinal)) bench.IgniteNow();
        bench.Run(shipped || capture.StartsWith("chapter", StringComparison.Ordinal) ? 400.0 : 90.0, 1.0 / hz);
        var burn = bench.Burn;
        if (burn == null)
            return new FlownBurn(false, "no-ignition", double.NaN, double.NaN, double.NaN, double.NaN,
                double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, "");
        return new FlownBurn(burn.Phase == TowerCatchBurnPhase.Caught,
            $"{burn.Phase} {burn.BlockReason} miss={burn.MaximumHorizontalMissM:F1}m",
            burn.IgnitionClearanceM, ignitionSpeed, burn.StartHoldEndS, pitchUp, vertical, verticalClearance,
            speedRise, peak, TransitionTime(burn.EngineSteps, 3, 2), burn.CutoffTimeS, tiltAfter,
            string.Join(" ", burn.EngineSteps.Select(s => $"{s.EngineCount}@{s.TimeS:F1}")),
            bench.IgnitionMissM, bench.IgnitionGlideTowardTowerMps, burn.MainstageS, maximumThrow, holdRise, holdTilt,
            TransitionTime(burn.EngineSteps, 2, 1), surfaceRise, surfacePeak);
    }

    /// <summary>
    /// The start hold against the flown starts (Flights 11-15): from the game's own ignition
    /// states, the Raptors light in the belly flop and hold at low thrust for about 3 s; the
    /// ship keeps its belly-flop attitude, the pitch-up waits 3.0-3.75 s, and the speed hardly
    /// changes (overlay: under 1 m/s). The hold ships off (the flip that follows still throws
    /// the ship; see MODEL_COMPARISON item 7b), so this flies it explicitly.
    /// </summary>
    [Theory]
    [InlineData("ignition_50hz", 50.0)]
    [InlineData("ignition_60hz", 60.0)]
    [InlineData("ignition_120hz", 120.0)]
    public void StartHoldMatchesTheFlownLowThrustStart(string capture, double hz)
    {
        output.WriteLine("hold off: " + Fly(capture, hz));
        var flown = Fly(capture, hz, d => { d.IgnitionHoldSeconds = 3.0; d.IgnitionHoldThrottle = 0.1; });
        output.WriteLine("hold on:  " + flown);

        // The hold counts from each engine's light; the start sequence adds about 0.35 s.
        Assert.InRange(flown.HoldEndS, 3.0, 3.75 + 0.4);
        Assert.InRange(flown.PitchUpStartS, 3.0, 6.0);
        // Flown: under 1 m/s on the overlays (0.3 m/s resolution). The model gives 1.2-1.4 m/s,
        // most of it from the 11 m/s sideways push of the held engines along the still
        // horizontal axis; the 10 % hold throttle is an estimate. Bound the gap, do not hide it.
        Assert.InRange(flown.HoldSpeedRiseMps, -5.0, 1.5);
        Assert.InRange(flown.HoldTiltChangeDeg, 0.0, 5.0);
    }

    /// <summary>
    /// A 148 t ship (main tanks empty, landing on the headers) whose three Raptors are held while
    /// the throw exceeds 25 m/s: on release the demand is below two engines' floor, and the
    /// selection skips from three straight to one. With <c>engineStepDownOneAtATime</c> it
    /// steps 3→2→1, as every flown landing burn does.
    /// </summary>
    [Fact]
    public void EnginesStepDownOneAtATimeWhenAsked()
    {
        int[] Steps(bool oneAtATime)
        {
            var flown = Fly("chapter:2000:-6370", 60.0, d =>
                {
                    d.IgnitionLeadM = 600.0;
                    d.BrakingDecelerationMps2 = 10.5;
                    d.TwoEngineMaximumLateralSpeedMps = 25.0;
                    d.EngineStepDownOneAtATime = oneAtATime;
                },
                ship =>
                {
                    foreach (var part in ship.Parts.Parts.Where(p => p.Definition.FuelCapacityLF + p.Definition.FuelCapacityOx > 0.0))
                    { part.LiquidFuel = 0.0; part.Oxidizer = 0.0; }
                });
            output.WriteLine($"oneAtATime={oneAtATime}: {flown.Steps}");
            return flown.Steps.Split(' ').Select(s => int.Parse(s.Split('@')[0], System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        }
        var skipping = Steps(false);
        Assert.Contains(skipping.Zip(skipping.Skip(1)), pair => pair.First - pair.Second > 1 && pair.Second > 0);
        var stepped = Steps(true);
        Assert.All(stepped.Zip(stepped.Skip(1)).Where(pair => pair.Second > 0), pair => Assert.Equal(1, pair.First - pair.Second));
    }

    /// <summary>
    /// The 148 t candidate read off the Flight 15 overlay altitude crossings: three Raptors to
    /// about 0.3 km and 45-50 m/s, two Raptors braking about 6.5 m/s² onto the pins. It holds
    /// three engines while two could not stop the side speed (v²/2d above 0.6 of their side
    /// authority) and needs a 28 % Raptor floor; at 33 % three engines cannot descend as fast
    /// as Flight 15 did between 9 and 11 s. The schedule lands on the flown one: 3→2 near 11 s
    /// (flown 11.0), 2→1 near 18 s (flown 17.25). The last engine still runs for 8-12 s
    /// (flown 1.4 s) while the ship creeps along the arms, so the burn lasts 27-31 s.
    /// </summary>
    [Fact]
    public void CandidateAt148TonnesSchedulesTheEnginesAsFlown()
    {
        var flown = Fly("chapter:2000:-6370", 60.0, d =>
            {
                d.IgnitionLeadM = 450.0;
                d.BrakingDecelerationMps2 = 10.5;
                d.TerminalProfileClearanceM = 150.0;
                d.TerminalDecelerationMps2 = 6.5;
                d.MaximumTiltDegrees = 30.0;
                d.TwoEngineLateralStoppingFraction = 0.6;
                d.EngineStepDownOneAtATime = true;
            },
            ship =>
            {
                foreach (var part in ship.Parts.Parts.Where(p => p.Definition.FuelCapacityLF + p.Definition.FuelCapacityOx > 0.0))
                { part.LiquidFuel = 0.0; part.Oxidizer = 0.0; }
            },
            catalogEdit: catalog =>
            {
                foreach (var part in catalog.Parts.Values.Where(p => p.Id.Contains("starship", StringComparison.Ordinal)
                    && p.Id.Contains("engine", StringComparison.Ordinal)))
                    part.MinThrottle = 0.28;
            },
            alignArms: true);
        output.WriteLine(flown.ToString());
        Assert.True(flown.Caught, flown.Outcome);
        Assert.InRange(flown.IgnitionClearanceM, 900.0, 1100.0);
        Assert.InRange(flown.VerticalS, 4.5, 6.5);
        Assert.InRange(flown.ThreeToTwoS, 10.0, 13.0);
        Assert.InRange(flown.TwoToOneS, 16.5, 19.5);
    }
    [Theory]
    [InlineData(50.0)]
    [InlineData(60.0)]
    [InlineData(120.0)]
    public void RetrogradeFlipCandidateAt148TonnesCatchesAtEveryRate(double rateHz)
    {
        // The retrograde-aimed flip carries its rotation into the lean (drone footage);
        // damping 6.5 neither overshoots (3.5 leans to 40 degrees) nor stalls (7).
        var flown = Fly("chapter:2000:-6370", rateHz, d =>
            {
                d.IgnitionLeadM = 400.0;
                d.BrakingDecelerationMps2 = 10.5;
                d.TerminalProfileClearanceM = 150.0;
                d.TerminalDecelerationMps2 = 6.5;
                d.MaximumTiltDegrees = 30.0;
                d.TwoEngineLateralStoppingFraction = 0.6;
                d.EngineStepDownOneAtATime = true;
                d.FlipAimsRetrograde = true;
                d.FlipAttitudeDampingGain = 6.5;
            },
            ship =>
            {
                foreach (var part in ship.Parts.Parts.Where(p => p.Definition.FuelCapacityLF + p.Definition.FuelCapacityOx > 0.0))
                { part.LiquidFuel = 0.0; part.Oxidizer = 0.0; }
            },
            catalogEdit: catalog =>
            {
                foreach (var part in catalog.Parts.Values.Where(p => p.Id.Contains("starship", StringComparison.Ordinal)
                    && p.Id.Contains("engine", StringComparison.Ordinal)))
                    part.MinThrottle = 0.28;
            },
            alignArms: true);
        output.WriteLine(flown.ToString());
        Assert.True(flown.Caught, flown.Outcome);
        Assert.InRange(flown.IgnitionClearanceM, 900.0, 1100.0);
        Assert.InRange(flown.VerticalS, 4.5, 6.5);
        Assert.InRange(flown.ThreeToTwoS, 9.0, 13.0);
    }
    /// <summary>
    /// The 148 t timeline candidate on the reported ±15° Raptor gimbal: lead 300 m, flip
    /// heading steer, a 0.15 s thrust trim, a 1.2 /s alignment hold that counts the ship
    /// aligned within 6 m (the rails take up the rest) and three engines held only above
    /// 6 m/s of side speed. It catches at every step rate with the flown schedule: burn about
    /// 19 s (flown 18.6), 3→2 at 10.9-11.9 s (flown about 11), 2→1 near 17 s (flown 17.25),
    /// powered peak 13.5-14.1 m/s² (flown 10.6-13.9). The last engine runs about 2.1 s
    /// against 1.4 s flown.
    /// </summary>
    [Theory]
    [InlineData(50.0)]
    [InlineData(60.0)]
    [InlineData(120.0)]
    public void TimelineCandidateAt148TonnesCatchesAsFlownAtEveryRate(double rateHz)
    {
        var flown = Fly("chapter:2000:-6370", rateHz, d =>
            {
                d.IgnitionLeadM = 300.0;
                d.BrakingDecelerationMps2 = 10.5;
                d.TerminalProfileClearanceM = 150.0;
                d.TerminalDecelerationMps2 = 6.5;
                d.MaximumTiltDegrees = 30.0;
                d.TwoEngineLateralStoppingFraction = 0.6;
                d.EngineStepDownOneAtATime = true;
                d.FlipAimsRetrograde = true;
                d.FlipAttitudeDampingGain = 5.0;
                d.FlipHeadingSteerGain = 1.0;
                d.TwoEngineMaximumLateralSpeedMps = 6.0;
                d.LateralMinimumHorizonPerZeroTime = 4.0;
                d.ThrustTrimTimeConstantS = 0.15;
                d.HoldClearanceGainPerSecond = 1.2;
                d.AlignedMissM = 6.0;
            },
            ship =>
            {
                foreach (var part in ship.Parts.Parts.Where(p => p.Definition.FuelCapacityLF + p.Definition.FuelCapacityOx > 0.0))
                { part.LiquidFuel = 0.0; part.Oxidizer = 0.0; }
            },
            catalogEdit: catalog =>
            {
                foreach (var part in catalog.Parts.Values.Where(p => p.Id.Contains("starship", StringComparison.Ordinal)
                    && p.Id.Contains("engine", StringComparison.Ordinal)))
                {
                    part.MinThrottle = 0.28;
                    if (part.ResolvedEngineModels != null)
                        foreach (var model in part.ResolvedEngineModels.Values) model.GimbalRangeDeg = 15.0;
                }
            },
            alignArms: true);
        output.WriteLine(flown.ToString());
        Assert.True(flown.Caught, flown.Outcome);
        Assert.InRange(flown.BurnS, 17.5, 20.5);
        Assert.InRange(flown.ThreeToTwoS, 10.0, 12.5);
        Assert.InRange(flown.PeakDecelerationMps2, 10.6, 14.5);
        Assert.InRange(flown.TwoToOneS, 16.0, 18.5);
        Assert.InRange(flown.BurnS - flown.TwoToOneS, 0.5, 2.5);
    }
    /// <summary>
    /// The same 148 t candidate against the fixed Starbase arms (no bench arm rotation): the
    /// glide hands over to the terminal guidance at 500 m/s on the arm axis and the flip
    /// steers its nose onto that axis, so the ship reaches ignition 1-4° off the arms with the
    /// pins in roll. The braking plan cancels an estimate of the persistent side force on the
    /// hull, and the catch lands on the flown timeline at every rate.
    /// </summary>
    [Theory]
    [InlineData(50.0)]
    [InlineData(60.0)]
    [InlineData(120.0)]
    public void FixedArmCandidateAt148TonnesCatchesAsFlown(double rateHz)
    {
        var flown = Fly("chapter:2000:-6370", rateHz, d =>
            {
                d.IgnitionLeadM = 300.0;
                d.BrakingDecelerationMps2 = 10.5;
                d.TerminalProfileClearanceM = 150.0;
                d.TerminalDecelerationMps2 = 6.5;
                d.MaximumTiltDegrees = 30.0;
                d.TwoEngineLateralStoppingFraction = 0.6;
                d.EngineStepDownOneAtATime = true;
                d.FlipAimsRetrograde = true;
                d.FlipAttitudeDampingGain = 5.0;
                d.FlipHeadingSteerGain = 3.0;
                d.FlipHeadingSteerAlongArms = true;
                d.TwoEngineMaximumLateralSpeedMps = 6.0;
                d.LateralMinimumHorizonPerZeroTime = 4.5;
                d.ThrustTrimTimeConstantS = 0.15;
                d.HoldClearanceGainPerSecond = 1.2;
                d.AlignedMissM = 6.0;
                d.GlideApproachAlongArms = true;
                d.GlideNoseConeDegrees = 60.0;
                d.GlideTerminalHeadingSpeedMps = 500.0;
                d.LateralDisturbanceTimeConstantS = 0.5;
            },
            ship =>
            {
                foreach (var part in ship.Parts.Parts.Where(p => p.Definition.FuelCapacityLF + p.Definition.FuelCapacityOx > 0.0))
                { part.LiquidFuel = 0.0; part.Oxidizer = 0.0; }
            },
            catalogEdit: catalog =>
            {
                foreach (var part in catalog.Parts.Values.Where(p => p.Id.Contains("starship", StringComparison.Ordinal)
                    && p.Id.Contains("engine", StringComparison.Ordinal)))
                {
                    part.MinThrottle = 0.28;
                    if (part.ResolvedEngineModels != null)
                        foreach (var model in part.ResolvedEngineModels.Values) model.GimbalRangeDeg = 15.0;
                }
            });
        output.WriteLine(flown.ToString());
        Assert.True(flown.Caught, flown.Outcome);
        Assert.InRange(flown.BurnS, 17.5, 20.5);
        Assert.InRange(flown.ThreeToTwoS, 10.5, 13.5);
        Assert.InRange(flown.PeakDecelerationMps2, 10.6, 14.5);
        Assert.InRange(flown.TwoToOneS, 16.0, 18.5);
    }

    /// <summary>
    /// The candidate glide from the game's own 70 km entry (Flight 15 vehicle, 148 t). Below the
    /// final alignment altitude the nose holds the arm axis, so the glide has no authority across
    /// it; closing the across-arm miss by then (glideAcrossClosesAtFinalAlignment) and widening
    /// the glide authority to 4 m/s² brings the ship to the ignition gate on the arm line, short
    /// of the cradle by about the lead, for aims 1.2-1.8 km north of the candidate seed and
    /// -350/+700 m upstream (at -700 m it arrives 44 m out). Without them
    /// it reached the gate 654 m out and 18° off the arms.
    /// </summary>
    [Theory]
    [InlineData(1_500.0, 0.0)]
    [InlineData(1_200.0, 0.0)]
    [InlineData(1_800.0, 0.0)]
    [InlineData(1_500.0, -350.0)]
    [InlineData(1_500.0, 700.0)]
    public void CandidateGlideFromTheGameEntryReachesTheIgnitionPointOnTheArmLine(double northShiftM, double upstreamShiftM)
    {
        var definition = TowerCatchBurnTests.Bench.Definition();
        definition.IgnitionLeadM = 300.0;
        definition.GlideApproachAlongArms = true;
        definition.GlideNoseConeDegrees = 60.0;
        definition.GlideTerminalHeadingSpeedMps = 500.0;
        definition.GlideMaximumAccelerationMps2 = 4.0;
        definition.GlideFinalAlignmentAltitudeM = 2_500.0;
        definition.GlideAcrossClosesAtFinalAlignment = true;
        var bench = Flight15CatchBench.FromCandidateEntry(definition,
            upstreamShiftM: upstreamShiftM, northShiftM: northShiftM);
        bench.PhysicalDescent = Flight15CatchBench.Flight15Descent();
        bench.GlideOnly = true;
        double along = double.NaN, across = double.NaN;
        for (int i = 0; i < 50 * 400 && !bench.Ship.IsDestroyed; i++)
        {
            bench.Universe.Tick(0.02);
            var ship = bench.Ship; double t = bench.Universe.CurrentTime;
            if (TowerCatchBurn.UprightPinClearanceM(ship, t) > 1_000.0) continue;
            var up = ship.CatchTargetUpWorld.Normalized;
            var arms = ship.CatchTargetRails.ArmAxisWorld;
            arms = (arms - up * arms.Dot(up)).Normalized;
            var offset = ship.Position - ship.GetCatchTargetPositionAt(t);
            offset -= up * offset.Dot(up);
            along = System.Math.Abs(offset.Dot(arms));
            across = System.Math.Abs(offset.Dot(up.Cross(arms)));
            break;
        }
        output.WriteLine($"at 1 km clearance: {along:F0} m along the arms, {across:F0} m across");
        Assert.InRange(along, 200.0, 400.0);
        Assert.True(across < 0.25 * along, $"{across:F0} m across the arms at {along:F0} m along");
    }

    /// <summary>
    /// The candidate flip from the game arrival at the ignition dispersion of the glide gate
    /// (the aim 1.2 and 1.8 km north and 350 m upstream of the 1.5 km candidate). With the flaps
    /// following the full flip command, the saturated pitch demand gave them an asymmetric
    /// pattern whose lagging roll moment limit-cycled the low roll inertia at ±30°/s; from
    /// 1.8 km and -350 m the ship never turned upright (2026-12-15 sweep). Moving the flaps in
    /// symmetric pairs during the flip (flipFlapsSymmetric) keeps their pitch authority, drops
    /// the roll differential and turns it upright in 4.3-6.3 s from every aim (flown ~5.5 s).
    /// The braking after it still overshoots or runs out of propellant from most aims.
    /// </summary>
    [Theory]
    [InlineData(1_200.0, 0.0)]
    [InlineData(1_800.0, 0.0)]
    [InlineData(1_500.0, -350.0)]
    public void CandidateFlipWithSymmetricFlapsTurnsUprightAcrossTheIgnitionDispersion(double northShiftM, double upstreamShiftM)
    {
        var flown = Fly(FormattableString.Invariant($"game:{northShiftM}:{upstreamShiftM}"), 50.0, d =>
            {
                d.IgnitionLeadM = 300.0; d.BrakingDecelerationMps2 = 10.5; d.TerminalProfileClearanceM = 150.0;
                d.TerminalDecelerationMps2 = 6.5; d.MaximumTiltDegrees = 30.0; d.TwoEngineLateralStoppingFraction = 0.6;
                d.EngineStepDownOneAtATime = true; d.FlipAimsRetrograde = true; d.FlipAttitudeDampingGain = 5.0;
                d.ThrustTrimTimeConstantS = 0.15; d.HoldClearanceGainPerSecond = 1.2; d.TwoEngineMaximumLateralSpeedMps = 6.0;
                d.FlipHeadingSteerAlongArms = true; d.FlipHeadingSteerGain = 0.0; d.LateralMinimumHorizonPerZeroTime = 4.5;
                d.AlignedMissM = 6.0; d.LateralDisturbanceTimeConstantS = 0.5; d.TwoEngineHoldAllowsHover = true;
                d.GlideApproachAlongArms = true; d.GlideNoseConeDegrees = 60.0; d.GlideTerminalHeadingSpeedMps = 500.0;
                d.GlideMaximumAccelerationMps2 = 4.0; d.GlideFinalAlignmentAltitudeM = 2_500.0;
                d.GlideAcrossClosesAtFinalAlignment = true; d.FlipFlapsSymmetric = true;
            },
            ship =>
            {
                foreach (var part in ship.Parts.Parts.Where(p => p.Definition.FuelCapacityLF + p.Definition.FuelCapacityOx > 0.0))
                {
                    part.LiquidFuel = 0.0;
                    part.Oxidizer = 0.0;
                }
            });
        output.WriteLine($"{flown.Outcome}: upright at {flown.VerticalS:F2} s, throw {flown.MaximumThrowMps:F1} m/s");
        Assert.InRange(flown.VerticalS, 4.0, 7.0);
    }

    [Theory]
    [Trait("FidelityGate", "F6")]
    [Trait("GateKind", "historical")]
    [InlineData(50)]
    [InlineData(60)]
    [InlineData(120)]
    public void FixedArmEntryCatchesInsideFlight15Bands(double hz)
    {
        string[] shifts = ["1500:0", "1200:0", "1800:0", "1500:-350", "1500:700"];
        var results = shifts.AsParallel().AsOrdered().Select(shift => Fly("game:" + shift, hz,
            profile: Flight15Mission.LoadCatchEstimate(SaturnVAscentFlight.DataDirectory()))).ToArray();
        for (int i = 0; i < shifts.Length; i++) output.WriteLine($"{shifts[i]} {results[i]}");
        Assert.All(results, AssertFlownBands);
    }

    internal static void AssertFlownBands(FlownBurn burn)
    {
        Assert.True(burn.Caught, burn.Outcome);
        // Remove accumulated floating-point drift at exact control ticks (e.g. 4.50 s).
        Assert.InRange(System.Math.Round(burn.VerticalS, 9), 4.5, 6.5);
        Assert.InRange(burn.PeakDecelerationMps2, 0, 15);
        Assert.InRange(burn.ThreeToTwoS, 9, 14);
        Assert.InRange(burn.TwoToOneS, 16, 18.5);
        Assert.InRange(burn.BurnS, 17.6, 19.6);
    }
}
