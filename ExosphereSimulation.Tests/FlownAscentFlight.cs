namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;

/// <summary>
/// A Mercury or Gemini launcher flown from its pad by the controller the game uses, in the environment of
/// its date. Only controls are written; no state is assigned after liftoff.
/// </summary>
internal sealed class FlownAscentFlight
{
    public const double TickS = 0.02;

    public FlownAscentFlight(string variantFile, string missionFile, Func<FlownAscentFlight, Vector3d>? targetPlane = null)
    {
        string root = SaturnVAscentFlight.DataDirectory();
        var mission = MissionDefinition.LoadFromJson(Path.Combine(root, "missions", missionFile));
        Site = LaunchSite.LoadFromJson(Path.Combine(root, "launch_sites", mission.LaunchSiteId + ".json"));
        Vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(root, "vehicles", variantFile))
            .Build(PartCatalog.LoadFromDirectory(Path.Combine(root, "parts"))).ToVessel(mission.TitleEn);
        Universe = Universe.LoadFromDataDirectory(root);
        MissionEnvironment.Apply(Universe, mission, root);
        Earth = Universe.GetBody("earth")!;
        double epoch = Universe.CurrentTime;
        var pad = Site.GetPosition(Earth, epoch);
        Vessel.Position = pad;
        Vessel.Velocity = Site.GetVelocity(Earth);
        Vessel.Orientation = Quaterniond.FromTo(Vector3d.Up, Earth.GetGeodeticUp(pad));
        Vessel.ReferenceBodyId = Earth.Id;
        Vessel.IsGroundHeld = true;
        Vessel.GroundNormal = (pad - Earth.Position).Normalized;
        Vessel.GroundOffset = Site.Altitude;
        Vessel.SASEnabled = false;
        Universe.AddVessel(Vessel);
        Universe.ActiveVessel = Vessel;
        PadPosition = pad;
        Controller = new FlownAscentController(FlownAscentController.LauncherOf(Vessel)!.Value, targetPlane?.Invoke(this));
    }

    public Universe Universe { get; }
    public CelestialBody Earth { get; }
    public Vessel Vessel { get; }
    public LaunchSite Site { get; }
    public FlownAscentController Controller { get; }
    public Vector3d PadPosition { get; }
    public Dictionary<FlownAscentEvents, double> EventTimes { get; } = [];
    public double MaximumQPa { get; private set; }
    public double MaximumQTime { get; private set; }
    public Dictionary<MercurySpacecraftEvents, double> SpacecraftEventTimes { get; } = [];
    /// <summary>Speed the retro motors gave, summed from their acceleration.</summary>
    public double RetroSpeedMps { get; private set; }
    public double MaximumAltitudeM { get; private set; }
    public double MaximumLoadG { get; private set; }
    public double Elapsed => Universe.CurrentTime - Controller.LiftoffEpoch;

    /// <summary>Flies to the free spacecraft; <paramref name="onEvent"/> sees the vehicle before each split.</summary>
    public void Ascend(Action<FlownAscentEvents>? onEvent = null)
    {
        for (int step = 0; step < 50 * 500 && !Vessel.IsDestroyed && !Controller.IsComplete; step++)
        {
            var events = Controller.Step(Vessel, Earth, Universe.CurrentTime, Heading());
            foreach (var single in Enum.GetValues<FlownAscentEvents>())
                if (single != FlownAscentEvents.None && events.HasFlag(single)) EventTimes[single] = Elapsed;
            if (events != FlownAscentEvents.None) onEvent?.Invoke(events);
            if (events.HasFlag(FlownAscentEvents.EscapeTowerJettison)) Release("escape_tower", 1.5);
            if (events.HasFlag(FlownAscentEvents.StageSeparation))
            {
                if (Vessel.Parts.Parts.Any(part => part.Definition.HasVehicleRole("booster_engine_package")))
                    Release("booster_engine_package", -0.8);
                else Universe.AddVessel(Vessel.Stage()!);
            }
            if (events.HasFlag(FlownAscentEvents.SpacecraftSeparation)) Universe.AddVessel(Vessel.Stage()!);
            Universe.Tick(TickS);
            if (double.IsNaN(Controller.LiftoffEpoch)) continue;
            double q = Vessel.GetDynamicPressure(Earth);
            if (q > MaximumQPa) (MaximumQPa, MaximumQTime) = (q, Elapsed);
            MaximumLoadG = System.Math.Max(MaximumLoadG, Vessel.ComputeThrust(Earth).Magnitude / Vessel.TotalMass / 9.80665);
        }
    }

    /// <summary>
    /// Flies the free spacecraft down to the water; returns the clock of the splash, NaN when it never came.
    /// The orbits pass at x100 on rails, as the director flies them, while the jets rest.
    /// </summary>
    public double Return(MercuryFlightPlan plan, double timeoutS, Action<MercurySpacecraftEvents>? onEvent = null)
    {
        var sequence = new MercurySpacecraftSequence(plan);
        while (Elapsed < timeoutS && !Vessel.IsDestroyed)
        {
            var events = sequence.Step(Vessel, Earth, Elapsed);
            Universe.TimeScale = Vessel.PitchYawRoll == Vector3d.Zero && Elapsed > 400.0 && Elapsed < plan.RetrofireSeconds - 120.0
                ? 100.0 : 1.0;
            foreach (var single in Enum.GetValues<MercurySpacecraftEvents>())
                if (single != MercurySpacecraftEvents.None && events.HasFlag(single)) SpacecraftEventTimes[single] = Elapsed;
            if (events != MercurySpacecraftEvents.None) onEvent?.Invoke(events);
            if (events.HasFlag(MercurySpacecraftEvents.RetroPackJettison)) Release("retro_pack", -1.5);
            Universe.Tick(TickS);
            if (Vessel.Throttle > 0.0) RetroSpeedMps += Vessel.ComputeThrust(Earth).Magnitude / Vessel.TotalMass * TickS;
            MaximumAltitudeM = System.Math.Max(MaximumAltitudeM, Vessel.GetAltitude(Earth));
            if (Vessel.GetAltitude(Earth) < 1.5) return Elapsed;
        }
        return double.NaN;
    }

    /// <summary>Puts the Agena where it was at the launch and returns the normal of its orbit.</summary>
    public Vector3d AddAgena()
    {
        string root = SaturnVAscentFlight.DataDirectory();
        Agena = VehicleVariantDefinition.LoadFromJson(Path.Combine(root, "vehicles", "agena8_target_5003_1966.json"))
            .Build(PartCatalog.LoadFromDirectory(Path.Combine(root, "parts"))).ToVessel("Agena 5003");
        var (position, velocity) = GeminiRendezvous.TargetAtLiftoff(Earth, PadPosition - Earth.Position, Heading());
        Agena.Position = Earth.Position + position;
        Agena.Velocity = Earth.Velocity + velocity;
        Agena.Orientation = Quaterniond.FromTo(Vector3d.Up, velocity.Normalized);
        Agena.ReferenceBodyId = Earth.Id;
        Agena.IsOnRails = true;
        Agena.OrbitalState = Agena.ComputeCenterOfMassOrbit(Earth, Universe.CurrentTime);
        Agena.SASEnabled = true;
        Universe.AddVessel(Agena);
        return position.Cross(velocity).Normalized;
    }

    public Vessel? Agena { get; private set; }

    /// <summary>When the spacecraft first came to rest 30 m ahead of the Agena.</summary>
    public double FormationTime { get; private set; } = double.NaN;

    /// <summary>Flies the rendezvous to the capture and returns its clock, NaN when it does not come.</summary>
    public double ChaseAgena(double timeoutS, Action<GeminiChasePhase, GeminiRendezvous> onPhaseOver)
    {
        var chase = new GeminiRendezvous(Controller.LiftoffEpoch);
        var port = Vessel.Parts.Parts.First(part => part.Definition.HasVehicleRole("gemini_docking_port"));
        var agenaPort = Agena!.Parts.Parts.First(part => part.Definition.HasVehicleRole("agena_target_docking_port"));
        while (Elapsed < timeoutS && !Vessel.IsDestroyed)
        {
            var phase = chase.Phase;
            if (chase.Step(Vessel, port, Agena, agenaPort, Earth, Universe.CurrentTime)) onPhaseOver(phase, chase);
            if (chase.IsHolding && double.IsNaN(FormationTime)) FormationTime = Elapsed;
            if (chase.IsReadyToCapture
                && Universe.TryDock(Agena.Id, agenaPort.InstanceId, Vessel.Id, port.InstanceId, "test-docking").Succeeded)
                return Elapsed;
            Universe.TimeScale = chase.SecondsToNextAction > 200.0 ? 100.0 : chase.SecondsToNextAction > 30.0 ? 10.0 : 1.0;
            Universe.Tick(TickS);
        }
        return double.NaN;
    }

    /// <summary>Great-circle distance in kilometres from the vessel to a place.</summary>
    public double DistanceKm(double latitudeDeg, double longitudeDeg) =>
        GreatCircleKm(Vessel.Position, Earth.GetSurfacePositionAtTime(latitudeDeg, longitudeDeg, Universe.CurrentTime));

    /// <summary>Great-circle distance and first bearing from the pad to the vessel, over the turned Earth.</summary>
    public (double RangeKm, double BearingDeg) FromPad()
    {
        var frame = Site.GetLocalFrame(Earth, Universe.CurrentTime);
        var pad = Site.GetPosition(Earth, Universe.CurrentTime);
        var toward = (Vessel.Position - pad).Normalized;
        return (GreatCircleKm(Vessel.Position, pad),
            (System.Math.Atan2(toward.Dot(frame.East), toward.Dot(frame.North)) * MathUtils.RAD_TO_DEG + 360.0) % 360.0);
    }

    private double GreatCircleKm(Vector3d a, Vector3d b) => 6_371.0 * System.Math.Acos(System.Math.Clamp(
        (a - Earth.Position).Normalized.Dot((b - Earth.Position).Normalized), -1.0, 1.0));

    public void Release(string role, double speed)
    {
        var part = Vessel.Parts.Parts.First(candidate => candidate.Definition.HasVehicleRole(role));
        Universe.AddVessel(Vessel.DeployPayload(part.InstanceId, role, Vector3d.Up * speed)!);
    }

    public Vector3d Heading()
    {
        var frame = Site.GetLocalFrame(Earth, Universe.CurrentTime);
        double heading = Site.Heading * MathUtils.DEG_TO_RAD;
        return (frame.North * System.Math.Cos(heading) + frame.East * System.Math.Sin(heading)).Normalized;
    }

    /// <summary>Apsides over the ellipsoid at the latitude of the vehicle, and inclination in degrees.</summary>
    public (double PerigeeKm, double ApogeeKm, double InclinationDeg) Orbit()
    {
        var r = Vessel.CenterOfMass - Earth.Position;
        var v = Vessel.CenterOfMassVelocity - Earth.Velocity;
        var orbit = OrbitalElements.FromStateVector(r, v, Earth.GM, Earth.Id, Universe.CurrentTime);
        double surface = r.Magnitude - Earth.GetAltitude(Vessel.CenterOfMass);
        double inclination = System.Math.Acos(r.Cross(v).Normalized.Dot(Earth.RotationAxis)) * MathUtils.RAD_TO_DEG;
        return ((orbit.Periapsis - surface) / 1000.0, (orbit.Apoapsis - surface) / 1000.0, inclination);
    }
}
