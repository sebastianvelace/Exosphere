namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;

/// <summary>Outcome of one headless AS-503 ascent.</summary>
internal sealed record SaturnVAscentResult(
    Universe Universe, Vessel Vessel, CelestialBody Earth, bool Inserted, double InsertionElapsedSeconds,
    double SivbPropellantKg, OrbitalElements Orbit);

/// <summary>
/// AS-503 flown from LC-39A the way the historical director flies it: S-IC pitch-over and
/// gravity turn on the historical staging clock, then closed-loop S-II/S-IVB insertion that
/// cuts off on the flown periapsis. Only controls are written; no state is assigned.
/// </summary>
internal static class SaturnVAscentFlight
{
    public const double MinimumParkingPeriapsisM = 180_000.0;

    /// <param name="liftoffEpoch">Simulation time at which the pad sequence starts.</param>
    /// <param name="planeNormal">Target orbit plane; null flies due east with no plane steering.</param>
    /// <param name="separationErrorDeg">Attitude error injected at S-II separation.</param>
    /// <param name="separationRateRadPerS">Body rate injected at S-II separation.</param>
    /// <param name="variantFile">Vehicle variant under data/vehicles (Apollo 8 by default).</param>
    public static SaturnVAscentResult Fly(double liftoffEpoch = 0.0, Vector3d? planeNormal = null,
        double separationErrorDeg = 0.0, double separationRateRadPerS = 0.0,
        string variantFile = "apollo8_saturn5_as503_1968.json", SaturnVAscentSchedule? scheduleOverride = null,
        Action<Vessel, double, bool>? afterTick = null,
        Action<Vessel, CelestialBody, double, bool>? afterTickWithBody = null, double? untilElapsedSeconds = null,
        string? missionFile = null)
    {
        if (untilElapsedSeconds is { } limit && (!double.IsFinite(limit) || limit <= 0))
            throw new ArgumentOutOfRangeException(nameof(untilElapsedSeconds));
        var root = DataDirectory();
        var catalog = PartCatalog.LoadFromDirectory(Path.Combine(root, "parts"));
        var vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(root, "vehicles",
            variantFile)).Build(catalog).ToVessel("Saturn V", "saturn-v");
        var schedule = scheduleOverride ?? (variantFile.Contains("as506", StringComparison.Ordinal)
            ? SaturnVAscentSchedule.As506 : SaturnVAscentSchedule.As503);
        var universe = Universe.LoadFromDataDirectory(root);
        if (missionFile != null)
        {
            // Environment plan E5: the mission's dated environment, the clock at its launch epoch.
            MissionEnvironment.Apply(universe, MissionDefinition.LoadFromJson(Path.Combine(root, "missions", missionFile)), root);
            liftoffEpoch = universe.CurrentTime;
        }
        else
            universe.SetCurrentTime(liftoffEpoch);
        var earth = universe.GetBody("earth")!;
        var site = LaunchSite.LoadFromJson(Path.Combine(root, "launch_sites", "kennedy.json"));
        var pad = site.GetPosition(earth, liftoffEpoch);
        var up = earth.GetGeodeticUp(pad);
        vessel.Position = pad;
        vessel.Velocity = earth.Velocity + earth.GetSurfaceVelocity(pad);
        vessel.Orientation = Quaterniond.FromTo(Vector3d.Up, up);
        vessel.ReferenceBodyId = earth.Id;
        vessel.IsGroundHeld = true;
        vessel.GroundNormal = (pad - earth.Position).Normalized;
        vessel.GroundOffset = site.Altitude;
        vessel.SASEnabled = false;
        vessel.Throttle = 1.0;
        universe.AddVessel(vessel);
        universe.ActiveVessel = vessel;

        var controller = new SaturnVAscentController(schedule, MinimumParkingPeriapsisM, planeNormal);
        bool inserted = false;
        double insertionTime = double.NaN;
        for (int step = 0; step < 50 * 1_200 && !vessel.IsDestroyed && !inserted; step++)
        {
            var events = controller.Step(vessel, earth, universe.CurrentTime, earth.GetEastDirection(vessel.Position));
            if (events.HasFlag(SaturnVAscentEvents.EscapeTowerJettison))
            {
                var tower = vessel.Parts.Parts.First(p => p.Definition.HasVehicleRole("launch_escape_system"));
                universe.AddVessel(vessel.DeployPayload(tower.InstanceId, "LES", new Vector3d(0, 1.5, 0))!);
            }
            if ((events & (SaturnVAscentEvents.FirstStageSeparation | SaturnVAscentEvents.SecondStageSeparation)) != 0)
                universe.AddVessel(vessel.Stage()!);
            if (events.HasFlag(SaturnVAscentEvents.SecondStageSeparation))
            {
                vessel.Orientation = (Quaterniond.FromAxisAngle(vessel.Orientation.Rotate(Vector3d.Right),
                    separationErrorDeg * MathUtils.DEG_TO_RAD) * vessel.Orientation).Normalize();
                vessel.AngularVelocity += vessel.Orientation.Rotate(
                    new Vector3d(separationRateRadPerS, 0.0, 0.5 * separationRateRadPerS));
            }
            if (vessel.TakePartDueToFallOff() is { } interstage)
                universe.AddVessel(vessel.DeployPayload(interstage.InstanceId, "interstage", Vector3d.Zero)!);
            if (vessel.IsGroundHeld || events.HasFlag(SaturnVAscentEvents.Liftoff))
            {
                universe.Tick(0.02);
                continue;
            }
            double liftoff = controller.RangeZeroEpoch;
            bool sicSeparated = controller.Phase != SaturnVAscentPhase.FirstStage;
            if (events.HasFlag(SaturnVAscentEvents.Orbit))
            {
                inserted = true;
                insertionTime = universe.CurrentTime - liftoff;
            }
            universe.Tick(0.02);
            // Elapsed time after the step, and whether the S-IC is still on the stack.
            afterTick?.Invoke(vessel, universe.CurrentTime - liftoff, !sicSeparated);
            afterTickWithBody?.Invoke(vessel, earth, universe.CurrentTime - liftoff, !sicSeparated);
            if (untilElapsedSeconds.HasValue && universe.CurrentTime - liftoff >= untilElapsedSeconds.Value) break;
        }

        var orbit = OrbitalElements.FromStateVector(vessel.Position - earth.Position,
            vessel.Velocity - earth.Velocity, earth.GM, earth.Id, universe.CurrentTime);
        double sivbPropellant = vessel.Parts.Parts.Where(p => p.Definition.HasVehicleRole("sivb_tank"))
            .Sum(p => p.LiquidFuel + p.Oxidizer);
        return new SaturnVAscentResult(universe, vessel, earth, inserted, insertionTime, sivbPropellant, orbit);
    }

    public static string DataDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "data", "bodies")))
            directory = directory.Parent;
        return Path.Combine(directory!.FullName, "data");
    }
}
