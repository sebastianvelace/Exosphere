namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;

/// <summary>What the owner of the vessels has to carry out, or show, after a control step.</summary>
[Flags]
public enum FlownAscentEvents
{
    None = 0,
    Liftoff = 1,
    BoosterEngineCutoff = 2,
    StageSeparation = 4,
    EscapeTowerJettison = 8,
    EngineCutoff = 16,
    SpacecraftSeparation = 32,
}

public enum FlownLauncher { MercuryRedstone, MercuryAtlas, GeminiTitan }

/// <summary>
/// The Mercury and Gemini launchers from ignition to the free spacecraft, for whoever flies them: the
/// mission director, [G] and [L] in free flight, and the tests. It commands engines and attitude; the
/// splits are the caller's, because they create vessels.
/// </summary>
public sealed class FlownAscentController
{
    /// <summary>Below this height the stack rises vertically, whatever a late hand-over asks.</summary>
    private const double PitchOverMinimumHeightM = 100.0;

    /// <summary>
    /// Natural frequency of the pointing loop. These gimbals slew at 3 to 4 deg/s over a few degrees, so a
    /// full reversal takes 2.5 s: an upper stage with much authority is held well inside that bandwidth.
    /// </summary>
    private const double PointingFrequencyRadPerS = 0.6;
    private const double MaximumPointingGain = 2.3;

    /// <summary>A cutoff command acts from the next control step of 20 ms.</summary>
    private const double CommandLatencySeconds = 0.03;

    private readonly Vector3d? _targetPlane;
    private Vector3d _launchRadial;
    private Vector3d _launchVertical;
    private Vector3d _launchPlane;
    private double _boosterCutoffElapsed = double.NaN;
    private double _cutoffElapsed = double.NaN;
    private bool _staged;
    private bool _towerReleased;

    /// <param name="targetPlane">Orbital plane to fly into; null flies the plane of the mission's inclination.</param>
    public FlownAscentController(FlownLauncher launcher, Vector3d? targetPlane = null)
    {
        Launcher = launcher;
        _targetPlane = targetPlane;
    }

    public FlownLauncher Launcher { get; }

    /// <summary>Zero of the event times; NaN until the hold-downs let go.</summary>
    public double LiftoffEpoch { get; private set; } = double.NaN;

    /// <summary>True once the spacecraft is free.</summary>
    public bool IsComplete { get; private set; }

    /// <summary>The launcher under a vessel, or null when it is none of these.</summary>
    public static FlownLauncher? LauncherOf(Vessel vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        if (Has(vessel, "mercury", "booster_tank")) return FlownLauncher.MercuryRedstone;
        if (Has(vessel, null, "atlas_tank")) return FlownLauncher.MercuryAtlas;
        return Has(vessel, null, "titan_stage2_engine") ? FlownLauncher.GeminiTitan : null;
    }

    /// <summary>Takes a vehicle that is already flying, with the parts it still carries.</summary>
    /// <param name="heading">Horizontal direction of the launch azimuth at the vessel.</param>
    public void Resume(Vessel vessel, CelestialBody earth, double liftoffEpoch, Vector3d heading)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(earth);
        LeaveThePad(vessel, earth, liftoffEpoch, heading);
        _staged = !Has(vessel, "booster_engine_package") && !Has(vessel, "titan_stage1_engine");
        _towerReleased = !Has(vessel, "escape_tower");
    }

    /// <summary>Commands engines and attitude for one step and reports what is due.</summary>
    /// <param name="heading">Horizontal direction of the launch azimuth, read at liftoff.</param>
    public FlownAscentEvents Step(Vessel vessel, CelestialBody earth, double epoch, Vector3d heading)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(earth);
        if (IsComplete) return FlownAscentEvents.None;
        if (vessel.IsGroundHeld)
        {
            vessel.Throttle = 1.0;
            if (!HoldDownReleasePolicy.CanRelease(vessel.GetThrustToWeightRatio(earth), vessel.Throttle))
                return FlownAscentEvents.None;
            vessel.ReleaseGroundHold();
            LeaveThePad(vessel, earth, epoch, heading);
            return FlownAscentEvents.Liftoff;
        }
        double elapsed = epoch - LiftoffEpoch;
        if (!double.IsNaN(_cutoffElapsed)) return Coast(elapsed);

        Point(vessel, earth, ComputeAim(vessel, earth, epoch));
        vessel.Throttle = 1.0;
        var events = Launcher switch
        {
            FlownLauncher.MercuryRedstone => FlyRedstone(elapsed),
            FlownLauncher.MercuryAtlas => FlyAtlas(vessel, earth, elapsed),
            _ => FlyTitan(vessel, earth, elapsed),
        };
        if (!events.HasFlag(FlownAscentEvents.EngineCutoff)) return events;
        _cutoffElapsed = elapsed;
        vessel.Throttle = 0.0;
        vessel.PitchYawRoll = Vector3d.Zero;
        return events;
    }

    /// <summary>Where the nose should point now, also for a crew that keeps the throttle and the staging.</summary>
    public Vector3d ComputeAim(Vessel vessel, CelestialBody earth, double epoch)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(earth);
        double elapsed = double.IsNaN(LiftoffEpoch) ? 0.0 : epoch - LiftoffEpoch;
        return Launcher switch
        {
            // The gyros of the Redstone kept the vertical of the pad, not the local one.
            FlownLauncher.MercuryRedstone => AttitudeGuidance.AimFromElevation(_launchVertical, Downrange,
                MercuryRedstoneFlightProfile.ElevationDegrees(elapsed) * MathUtils.DEG_TO_RAD),
            FlownLauncher.MercuryAtlas when Has(vessel, "booster_engine_package") => GravityTurn(vessel, earth, elapsed,
                MercuryAtlasFlightProfile.PitchOverStartSeconds, MercuryAtlasFlightProfile.PitchOverEndSeconds,
                MercuryAtlasFlightProfile.PitchOverDegrees),
            FlownLauncher.GeminiTitan when Has(vessel, "titan_stage1_engine") => GravityTurn(vessel, earth, elapsed,
                Gemini8FlightProfile.PitchOverStartSeconds, Gemini8FlightProfile.PitchOverEndSeconds,
                Gemini8FlightProfile.PitchOverDegrees),
            FlownLauncher.MercuryAtlas => Insertion(vessel, earth, MercuryAtlasFlightProfile.HistoricalPerigeeM,
                MercuryAtlasFlightProfile.HistoricalInclinationDeg),
            _ => Insertion(vessel, earth, Gemini8FlightProfile.HistoricalInsertionPerigeeM,
                Gemini8FlightProfile.TargetInclinationDeg),
        };
    }

    /// <summary>Normal of the orbital plane of an inclination that passes over a place, moving to the side of a heading.</summary>
    public static Vector3d OrbitPlane(CelestialBody earth, Vector3d radial, Vector3d heading, double inclinationDeg)
    {
        ArgumentNullException.ThrowIfNull(earth);
        var east = earth.RotationAxis.Cross(radial).Normalized;
        var north = radial.Cross(east).Normalized;
        double cosine = System.Math.Clamp(System.Math.Cos(inclinationDeg * MathUtils.DEG_TO_RAD)
            / north.Dot(earth.RotationAxis), -1.0, 1.0);
        double sine = System.Math.Sqrt(1.0 - cosine * cosine);
        return (north * cosine - east * (heading.Dot(north) >= 0.0 ? sine : -sine)).Normalized;
    }

    private Vector3d Downrange => _launchPlane.Cross(_launchVertical);

    /// <summary>MR-3 cut off on time.</summary>
    private static FlownAscentEvents FlyRedstone(double elapsed) =>
        elapsed >= MercuryRedstoneFlightProfile.MainEngineCutoffSeconds ? FlownAscentEvents.EngineCutoff : FlownAscentEvents.None;

    /// <summary>MA-6: booster package and tower off by the clock, sustainer cut off on speed.</summary>
    private FlownAscentEvents FlyAtlas(Vessel vessel, CelestialBody earth, double elapsed)
    {
        if (!_staged)
        {
            if (elapsed < MercuryAtlasFlightProfile.BoosterEngineCutoffSeconds) return FlownAscentEvents.None;
            _staged = true;
            return FlownAscentEvents.BoosterEngineCutoff | FlownAscentEvents.StageSeparation;
        }
        if (!_towerReleased && elapsed >= MercuryAtlasFlightProfile.TowerJettisonSeconds)
        {
            _towerReleased = true;
            return FlownAscentEvents.EscapeTowerJettison;
        }
        return vessel.ComputeThrust(earth).Magnitude < 1.0
            || IsCutoffDue(vessel, earth, MercuryAtlasFlightProfile.HistoricalPerigeeM,
                MercuryAtlasFlightProfile.HistoricalApogeeM, "sustainer_engine", MercuryAtlasFlightProfile.PosigradeSpeedMps)
            ? FlownAscentEvents.EngineCutoff : FlownAscentEvents.None;
    }

    /// <summary>GLV-8: stage one ran until its propellant was gone, stage two was cut off on speed.</summary>
    private FlownAscentEvents FlyTitan(Vessel vessel, CelestialBody earth, double elapsed)
    {
        if (!_staged)
        {
            if (double.IsNaN(_boosterCutoffElapsed))
            {
                if (!Gemini8FlightProfile.IsStageOneDepleted(vessel, earth, elapsed)) return FlownAscentEvents.None;
                _boosterCutoffElapsed = elapsed;
                return FlownAscentEvents.BoosterEngineCutoff;
            }
            if (elapsed < _boosterCutoffElapsed + Gemini8FlightProfile.StagingDelaySeconds) return FlownAscentEvents.None;
            _staged = true;
            return FlownAscentEvents.StageSeparation;
        }
        double sinceStaging = double.IsNaN(_boosterCutoffElapsed) ? double.PositiveInfinity : elapsed - _boosterCutoffElapsed;
        return Gemini8FlightProfile.IsStageTwoBurnedOut(vessel, earth, sinceStaging)
            || IsCutoffDue(vessel, earth, Gemini8FlightProfile.HistoricalInsertionPerigeeM,
                Gemini8FlightProfile.HistoricalInsertionApogeeM, "titan_stage2_engine")
            ? FlownAscentEvents.EngineCutoff : FlownAscentEvents.None;
    }

    /// <summary>After the cutoff: the Redstone tower, then the spacecraft goes.</summary>
    private FlownAscentEvents Coast(double elapsed)
    {
        if (Launcher == FlownLauncher.MercuryRedstone && !_towerReleased)
        {
            if (elapsed < _cutoffElapsed + MercuryRedstoneFlightProfile.TowerJettisonDelaySeconds) return FlownAscentEvents.None;
            _towerReleased = true;
            return FlownAscentEvents.EscapeTowerJettison;
        }
        double delay = Launcher switch
        {
            FlownLauncher.MercuryRedstone => MercuryRedstoneFlightProfile.SeparationDelaySeconds,
            FlownLauncher.MercuryAtlas => MercuryAtlasFlightProfile.SeparationDelaySeconds,
            _ => Gemini8FlightProfile.SpacecraftSeparationDelaySeconds,
        };
        if (elapsed < _cutoffElapsed + delay) return FlownAscentEvents.None;
        IsComplete = true;
        return FlownAscentEvents.SpacecraftSeparation;
    }

    /// <summary>Commands the attitude that brings the nose to an aim with the gimbals of the burning stage.</summary>
    public static void Point(Vessel vessel, CelestialBody earth, Vector3d aim)
    {
        // The engines give no moment for the instant between two stages.
        double authority = System.Math.Max(1e-3, vessel.GetPitchYawAngularAuthority(earth));
        double gain = System.Math.Min(MaximumPointingGain, PointingFrequencyRadPerS * PointingFrequencyRadPerS / authority);
        vessel.PitchYawRoll = AttitudeGuidance.ComputeAxisPointingCommand(vessel.Orientation, Vector3d.Up, aim,
            vessel.AngularVelocity, gain, System.Math.Max(1.2, AttitudeGuidance.DampingGainFor(gain, authority)));
    }

    /// <summary>Boost aim: vertical, a programmed pitch-over in the launch plane, then along the air-relative velocity.</summary>
    private Vector3d GravityTurn(Vessel vessel, CelestialBody earth, double elapsed, double startS, double endS,
        double pitchOverDegrees)
    {
        var up = earth.GetGeodeticUp(vessel.Position);
        if (vessel.GetAltitude(earth) < PitchOverMinimumHeightM) return up;
        double fraction = System.Math.Clamp((elapsed - startS) / (endS - startS), 0.0, 1.0);
        return GravityTurnGuidance.ComputeAim(vessel, earth, _launchPlane.Cross(up).Normalized, elapsed,
            _ => 90.0 - pitchOverDegrees * fraction, endS);
    }

    private Vector3d Insertion(Vessel vessel, CelestialBody earth, double altitudeM, double inclinationDeg) =>
        ClosedLoopInsertionGuidance.ComputeAim(vessel, earth, altitudeM, Downrange,
            _targetPlane ?? OrbitPlane(earth, _launchRadial, Downrange, inclinationDeg));

    /// <summary>
    /// True when the engine has to stop now for its tail-off, and what the separation adds, to end in the
    /// orbit: the radio guidance of both launchers cut off on speed, not on the clock.
    /// </summary>
    private static bool IsCutoffDue(Vessel vessel, CelestialBody earth, double perigeeM, double apogeeM, string engineRole,
        double separationSpeedMps = 0.0)
    {
        double radius = (vessel.CenterOfMass - earth.Position).Magnitude;
        double surface = radius - earth.GetAltitude(vessel.CenterOfMass);
        double targetSpeed = System.Math.Sqrt(2.0 * earth.GM * (1.0 / radius - 1.0 / (2.0 * surface + perigeeM + apogeeM)));
        double shutdown = vessel.Parts.Parts.First(part => part.Definition.HasVehicleRole(engineRole)).Definition.EngineShutdownSeconds;
        double tailOff = (0.5 * shutdown + CommandLatencySeconds) * vessel.ComputeThrust(earth).Magnitude / vessel.TotalMass;
        return (vessel.CenterOfMassVelocity - earth.Velocity).Magnitude + tailOff + separationSpeedMps >= targetSpeed;
    }

    private void LeaveThePad(Vessel vessel, CelestialBody earth, double liftoffEpoch, Vector3d heading)
    {
        LiftoffEpoch = liftoffEpoch;
        _launchVertical = earth.GetGeodeticUp(vessel.Position);
        _launchRadial = (vessel.Position - earth.Position).Normalized;
        _launchPlane = _launchVertical.Cross(heading).Normalized;
    }

    private static bool Has(Vessel vessel, string? family, string role) => vessel.Parts.Parts.Any(part =>
        part.Definition.HasVehicleRole(role) && (family == null || part.Definition.VehicleFamily == family));

    private static bool Has(Vessel vessel, string role) => Has(vessel, null, role);
}
