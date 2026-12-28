namespace ExosphereSimulation.Tests;

using System.Collections.Concurrent;
using System.Text.Json;
using Exosphere.Simulation;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Physics;

/// <summary>
/// Falcon 9 and New Glenn from the pad to orbit under the controllers [G] and [H] use, against
/// the published sequence of those rockets.
/// </summary>
public sealed class CommercialAscentTests
{
    private const double Step = 0.02, TargetAltitudeM = 150_000.0, MinimumPeriapsisM = 143_000.0;
    private const string Falcon = "falcon9_block5_standard_2025", FalconLong = "falcon9_block5_extended_2025",
        Glenn = "newglenn_7x2_public_2026";

    [Theory]
    [InlineData(Falcon)]
    [InlineData(FalconLong)]
    [InlineData(Glenn)]
    public void ReachesOrbitWithoutLosingAPart(string variant)
    {
        var flight = Fly(variant);
        var orbit = flight.Orbit();

        Assert.True(orbit.Periapsis - flight.Earth.Radius >= 140_000.0);
        Assert.InRange(orbit.Apoapsis - flight.Earth.Radius, 143_000.0, 165_000.0);
        Assert.False(flight.Vessel.IsDestroyed);
        Assert.Equal(0.0, flight.WorstThermalDamage);
        Assert.Equal(3, flight.Vessel.Parts.Parts.Count);
        Assert.DoesNotContain(flight.Vessel.Parts.Parts, part =>
            part.IsBroken || part.Definition.Category is PartCategory.Fairing or PartCategory.Decoupler);
    }

    /// <summary>
    /// Falcon: 195 s in the user's guide. New Glenn flies here with a higher engine rating than
    /// NG-2 did, so its 45 s from first-stage cutoff to fairing are the comparison.
    /// </summary>
    [Theory]
    [InlineData(Falcon, 195.0, 145.0)]
    [InlineData(FalconLong, 195.0, 145.0)]
    [InlineData(Glenn, 230.0, 185.0)]
    public void FairingLeavesAtThePublishedHeatingLimitAsTwoRealHalves(string variant,
        double publishedReleaseS, double publishedCutoffS)
    {
        var flight = Fly(variant);
        double release = flight.At[CommercialAscentEvents.FairingRelease];

        Assert.True(flight.HeatingBeforeRelease >= flight.Definition.FairingHeatingLimitWPerM2);
        Assert.True(flight.HeatingAtRelease < flight.Definition.FairingHeatingLimitWPerM2);
        Assert.InRange(release - flight.At[CommercialAscentEvents.FirstStageCutoff]
            - (publishedReleaseS - publishedCutoffS), -30.0, 30.0);
        if (variant != Glenn) Assert.InRange(release - publishedReleaseS, -30.0, 30.0);

        Assert.Equal(2, flight.Halves.Count);
        Assert.All(flight.Halves, half => Assert.Equal(PartCategory.Fairing, Assert.Single(half.Parts.Parts).Definition.Category));
        Assert.Equal(2.0 * flight.Definition.FairingHalfSpeedMps, flight.HalfOpeningMps, 6);
        Assert.True(flight.MomentumErrorMps < 1e-6, $"{flight.MomentumErrorMps} m/s");
        Assert.Equal(0.0, flight.SplitMassErrorKg, 6);
        Assert.True(flight.PayloadWarmingEnclosedK < 1e-9, $"{flight.PayloadWarmingEnclosedK} K");
    }

    [Theory]
    [InlineData(Falcon)]
    [InlineData(FalconLong)]
    [InlineData(Glenn)]
    public void StagesPartAfterCutoffWithTheReserveAboard(string variant)
    {
        var flight = Fly(variant);
        double cutoff = flight.At[CommercialAscentEvents.FirstStageCutoff];
        double separation = flight.At[CommercialAscentEvents.StageSeparation];

        Assert.InRange(separation - cutoff, 0.0, 10.0);
        Assert.InRange(flight.SecondStageThrustS - separation, 0.0, 15.0);
        Assert.False(flight.FirstStageRelit);
        Assert.True(flight.PeakAxialLoadG <= flight.Definition.MaximumAxialLoadG, $"{flight.PeakAxialLoadG} g");
        // The engines burn a little below the cutoff mark while they shut down.
        Assert.InRange(flight.BoosterPropellantFraction,
            flight.Definition.FirstStageReserveFraction - 0.01, flight.Definition.FirstStageReserveFraction);
        // Nothing tumbles between the stages: only thrusters hold the second one until it lights.
        Assert.True(flight.WorstCoastAngleDeg < 8.0, $"{flight.WorstCoastAngleDeg} deg off the velocity");
    }

    /// <summary>
    /// [H] with the throttle held open, the first stage dropped by hand when its engines go out
    /// and the fairing when the display allows it. The old pitch program sank both second stages
    /// back into the air at 5 degrees above the horizon.
    /// </summary>
    [Theory]
    [InlineData(Falcon)]
    [InlineData(Glenn)]
    public void AssistCarriesTheSecondStageToOrbit(string variant)
    {
        var flight = new Flight(variant);
        flight.LiftOff();
        var controller = flight.Controller;
        double separation = double.NaN;
        var errors = new List<(double Time, double Deg)>();
        for (int i = 0; i < 45_000 && !flight.Vessel.IsDestroyed
            && !ClosedLoopInsertionGuidance.IsInserted(flight.Vessel, flight.Earth, MinimumPeriapsisM, flight.Universe.CurrentTime); i++)
        {
            var vessel = flight.Vessel;
            vessel.Throttle = 1.0;
            var aim = controller.ComputeAim(vessel, flight.Earth, flight.Universe.CurrentTime);
            vessel.PitchYawRoll = CommercialAscentProfile.ComputePointingCommand(vessel, flight.Earth, aim);
            if (flight.Time > separation + 30.0)
                errors.Add((flight.Time, AngleDeg(vessel.Orientation.Rotate(Vector3d.Up), aim)));
            if (CommercialAscentController.HasFirstStage(vessel) && vessel.ActiveEngineCount == 0)
            {
                flight.Universe.AddVessel(vessel.Stage()!);
                separation = flight.Time;
            }
            if (controller.CanReleaseFairing(vessel, flight.Earth))
                Assert.Equal(2, FairingSeparation.Release(vessel, flight.Definition.FairingHalfSpeedMps).Count);
            flight.Universe.Tick(Step);
        }

        Assert.False(flight.Vessel.IsDestroyed);
        Assert.True(flight.Orbit().Periapsis - flight.Earth.Radius >= MinimumPeriapsisM);
        Assert.InRange(flight.Vessel.GetAltitude(flight.Earth), 140_000.0, 165_000.0);
        // In its last seconds the insertion law no longer shortens its time to go and swings the aim.
        double worstErrorDeg = errors.Where(e => e.Time < flight.Time
            - ClosedLoopInsertionGuidance.MinimumTimeToGoSeconds).Max(e => e.Deg);
        Assert.True(worstErrorDeg < 3.0, $"{worstErrorDeg} deg off the aim");
        Assert.DoesNotContain(flight.Vessel.Parts.Parts, part =>
            part.IsBroken || part.Definition.Category == PartCategory.Fairing);
    }

    [Theory]
    [InlineData("falcon9_ascent_2025.json", 7)]
    [InlineData("newglenn_ascent_2026.json", 7)]
    public void EveryValueOfTheSequenceMatchesItsRecord(string file, int values)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(DataPath, "flight_profiles", file)));
        string id = json.RootElement.GetProperty("id").GetString()!;
        var registry = DataProvenanceRegistry.LoadFromDirectory(Path.Combine(DataPath, "provenance"));
        var numbers = json.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number).ToList();

        Assert.Equal(values, numbers.Count);
        Assert.All(numbers, p => Assert.Equal(registry.Require(id, p.Name).Value, p.Value.GetDouble()));
        Assert.Equal(registry.Require("commercial-ascent", "alignmentPropellantFraction").Value,
            CommercialAscentController.AlignmentPropellantFraction);
    }

    private static readonly ConcurrentDictionary<string, Lazy<Flight>> Flights = new();

    private static Flight Fly(string variant) => Flights.GetOrAdd(variant, id => new Lazy<Flight>(() =>
    {
        var flight = new Flight(id);
        flight.LiftOff();
        flight.FlyToOrbit();
        return flight;
    })).Value;

    private static double AngleDeg(Vector3d a, Vector3d b) =>
        System.Math.Acos(System.Math.Clamp(a.Normalized.Dot(b.Normalized), -1.0, 1.0)) * MathUtils.RAD_TO_DEG;

    /// <summary>One vehicle on its pad and what its owner does with it, as the game does.</summary>
    private sealed class Flight
    {
        private double _liftoff;

        public Universe Universe { get; } = Universe.LoadFromDataDirectory(DataPath);
        public CelestialBody Earth { get; }
        public Vessel Vessel { get; }
        public CommercialAscentDefinition Definition { get; }
        public CommercialAscentController Controller { get; }
        public double Time => Universe.CurrentTime - _liftoff;

        public Dictionary<CommercialAscentEvents, double> At { get; } = [];
        public List<Vessel> Halves { get; } = [];
        public double HeatingBeforeRelease, HeatingAtRelease, HalfOpeningMps, MomentumErrorMps, SplitMassErrorKg;
        public double PayloadWarmingEnclosedK, WorstThermalDamage, PeakAxialLoadG, BoosterPropellantFraction;
        public double WorstCoastAngleDeg, SecondStageThrustS = double.NaN;
        public bool FirstStageRelit;

        public Flight(string variantId)
        {
            Earth = Universe.GetBody("earth")!;
            Vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(DataPath, "vehicles", variantId + ".json"))
                .Build(PartCatalog.LoadFromDirectory(Path.Combine(DataPath, "parts"))).ToVessel(variantId, "active");
            var site = LaunchSite.LoadFromJson(Path.Combine(DataPath, "launch_sites",
                variantId == Glenn ? "cape_canaveral_lc36.json" : "kennedy.json"));
            var pad = site.GetPosition(Earth, Universe.CurrentTime);
            Vessel.Position = pad;
            Vessel.Velocity = Earth.Velocity + Earth.GetSurfaceVelocity(pad);
            Vessel.Orientation = Quaterniond.FromTo(Vector3d.Up, Earth.GetGeodeticUp(pad));
            Vessel.ReferenceBodyId = Earth.Id;
            Vessel.IsGroundHeld = true;
            Vessel.GroundNormal = (pad - Earth.Position).Normalized;
            Vessel.GroundOffset = site.Altitude;
            Vessel.SASEnabled = false;
            Universe.AddVessel(Vessel);
            Universe.ActiveVessel = Vessel;
            Definition = CommercialAscentDefinition.LoadFor(Vessel, DataPath)!;
            Assert.True(CommercialAscentController.CanFly(Vessel, Earth));
            Controller = new CommercialAscentController(Definition, TargetAltitudeM, MinimumPeriapsisM);
        }

        public OrbitalElements Orbit() => OrbitalElements.FromStateVector(
            Vessel.CenterOfMass - Earth.Position, Vessel.CenterOfMassVelocity - Earth.Velocity,
            Earth.GM, Earth.Id, Universe.CurrentTime);

        public void LiftOff()
        {
            for (double elapsed = Step; Vessel.IsGroundHeld || Vessel.GetAltitude(Earth) < 40.0; elapsed += Step)
            {
                Assert.True(elapsed < 30.0, "The vehicle did not leave its pad.");
                if (AscentProgram.StepIgnition(Vessel, Earth, elapsed, out _))
                {
                    Vessel.ReleaseGroundHold();
                    _liftoff = Universe.CurrentTime;
                }
                Universe.Tick(Step);
            }
        }

        public void FlyToOrbit()
        {
            var payload = Vessel.Parts.Parts.Single(Vessel.Parts.IsEnclosedPayload);
            double payloadTemperature = payload.Temperature, heating = 0.0;
            for (int i = 0; i < 45_000 && !Vessel.IsDestroyed; i++)
            {
                double heatingBefore = heating;
                heating = FairingSeparation.FreeMolecularHeating(Vessel, Earth);
                var events = Controller.Step(Vessel, Earth, Universe.CurrentTime);
                foreach (var one in Enum.GetValues<CommercialAscentEvents>())
                    if (one != CommercialAscentEvents.None && events.HasFlag(one)) At.Add(one, Time);
                if (events.HasFlag(CommercialAscentEvents.StageSeparation)) DropFirstStage();
                if (events.HasFlag(CommercialAscentEvents.FairingRelease)) ReleaseFairing(heatingBefore);
                if (events.HasFlag(CommercialAscentEvents.Orbit)) return;

                bool attached = CommercialAscentController.HasFirstStage(Vessel);
                bool idle = attached && Vessel.ActiveEngineCount == 0;
                Universe.Tick(Step);

                FirstStageRelit |= idle && Vessel.ActiveEngineCount > 0;
                if (!attached && double.IsNaN(SecondStageThrustS) && Vessel.ActiveEngineCount > 0) SecondStageThrustS = Time;
                if (Controller.Phase is CommercialAscentPhase.FirstStageCutoff or CommercialAscentPhase.Separated)
                    WorstCoastAngleDeg = System.Math.Max(WorstCoastAngleDeg,
                        AngleDeg(Vessel.Orientation.Rotate(Vector3d.Up), Vessel.GetAirRelativeVelocity(Earth)));
                PeakAxialLoadG = System.Math.Max(PeakAxialLoadG, Vessel.GetProperAcceleration(Earth).Magnitude / 9.80665);
                foreach (var part in Vessel.Parts.Parts)
                    WorstThermalDamage = System.Math.Max(WorstThermalDamage, part.ThermalDamage);
                if (Vessel.Parts.IsEnclosedPayload(payload))
                    PayloadWarmingEnclosedK = System.Math.Max(PayloadWarmingEnclosedK, payload.Temperature - payloadTemperature);
            }
            Assert.Fail($"No orbit after {Time:F0} s: destroyed {Vessel.IsDestroyed} {Vessel.DestructionCause}.");
        }

        private void DropFirstStage()
        {
            var booster = Vessel.Stage()!;
            BoosterPropellantFraction = booster.Parts.Parts.Sum(part => part.LiquidFuel + part.Oxidizer)
                / booster.Parts.Parts.Sum(part => part.Definition.FuelCapacityLF + part.Definition.FuelCapacityOx);
            Universe.AddVessel(booster);
        }

        private void ReleaseFairing(double heatingBefore)
        {
            HeatingBeforeRelease = heatingBefore;
            HeatingAtRelease = FairingSeparation.FreeMolecularHeating(Vessel, Earth);
            double mass = Vessel.TotalMass;
            var momentum = RigidBodyTestKinematics.Momentum(Vessel);
            Halves.AddRange(FairingSeparation.Release(Vessel, Definition.FairingHalfSpeedMps));
            SplitMassErrorKg = Vessel.TotalMass + Halves.Sum(half => half.TotalMass) - mass;
            MomentumErrorMps = (Halves.Aggregate(RigidBodyTestKinematics.Momentum(Vessel),
                (sum, half) => sum + RigidBodyTestKinematics.Momentum(half)) - momentum).Magnitude / mass;
            HalfOpeningMps = (RigidBodyTestKinematics.CenterOfMassVelocity(Halves[0])
                - RigidBodyTestKinematics.CenterOfMassVelocity(Halves[1])).Magnitude;
            foreach (var half in Halves) Universe.AddVessel(half);
        }
    }

    private static readonly string DataPath = FindDataPath();

    private static string FindDataPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "project.godot"))) return Path.Combine(dir.FullName, "data");
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
