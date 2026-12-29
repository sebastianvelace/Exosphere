namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;

/// <summary>
/// The director on the Mercury and Gemini launchers, and on a Mercury spacecraft from separation to its
/// parachutes. What is flown lives in <see cref="FlownAscentController"/> and
/// <see cref="MercurySpacecraftSequence"/>; here are the vessels, the phases and the warp.
/// </summary>
public partial class HistoricalFlightProfileController
{
    private MercuryFlightPlan MercuryPlan =>
        _atlasProfile ? MercuryAtlasFlightProfile.Spacecraft : MercuryRedstoneFlightProfile.Spacecraft;

    private string FlightName => _geminiProfile ? "Gemini VIII" : _atlasProfile ? "Friendship 7" : "Freedom 7";

    private static Vector3d? OrbitNormal(SimulationBridge bridge, Vessel? target) =>
        target != null && bridge.Universe.GetBody("earth") is { } earth
            ? (target.Position - earth.Position).Cross(target.Velocity - earth.Velocity).Normalized : null;

    /// <summary>Takes the launcher in flight, or none when the spacecraft is already free.</summary>
    private void ResumeLauncher(SimulationBridge bridge, Vessel vessel, Vector3d? targetPlane)
    {
        _launcher = FlownAscentController.LauncherOf(vessel) is { } launcher
            ? new FlownAscentController(launcher, targetPlane) : null;
        if (bridge.Universe.GetBody("earth") is { } earth)
            _launcher?.Resume(vessel, earth, _startTime, bridge.GetLaunchHeadingDirection());
    }

    private void StepLauncher(SimulationBridge bridge, Vessel vessel, CelestialBody earth, double elapsed)
    {
        var events = _launcher!.Step(vessel, earth, bridge.Universe.CurrentTime, bridge.GetLaunchHeadingDirection());
        if (events == FlownAscentEvents.None) return;
        bridge.CarryOut(events, _launcher.Launcher);
        GD.Print($"[HISTORICAL] {FlightName}: {events} at T+{elapsed:F1} s.");
    }

    private void ProcessMercury(SimulationBridge bridge, Vessel vessel, CelestialBody earth, double elapsed)
    {
        var plan = MercuryPlan;
        _mercury ??= new MercurySpacecraftSequence(plan);
        var events = _mercury.Step(vessel, earth, elapsed);
        if (events != MercurySpacecraftEvents.None)
            GD.Print($"[HISTORICAL] {FlightName}: {events} at T+{elapsed:F1} s.");
        if (events.HasFlag(MercurySpacecraftEvents.Retrofire))
            MissionManager.Instance?.EnterPhase(MissionPhase.RETRO_BURN);
        if (events.HasFlag(MercurySpacecraftEvents.RetrofireComplete))
            MissionManager.Instance?.EnterPhase(MissionPhase.COAST);
        if (events.HasFlag(MercurySpacecraftEvents.RetroPackJettison)) bridge.JettisonRetroPack();

        double altitude = vessel.GetAltitude(earth);
        var velocity = vessel.GetSurfaceVelocity(earth);
        WarpTheCoast(bridge, plan, elapsed);
        if (!_entryAnnounced && _mercury.IsRetrofireComplete && altitude < MercuryAtlasFlightProfile.EntryInterfaceAltitudeM
            && velocity.Dot(earth.GetGeodeticUp(vessel.Position)) < 0.0)
        {
            _entryAnnounced = true;
            bridge.SetWarpIndex(0);
            MissionManager.Instance?.EnterPhase(MissionPhase.ENTRY);
        }
        if (_entryAnnounced && altitude < 25_000.0) MissionManager.Instance?.EnterPhase(MissionPhase.AERO_DESCENT);
        if (altitude > 1.1 || vessel.IsDestroyed || velocity.Magnitude >= 1.0) return;
        vessel.PitchYawRoll = Vector3d.Zero;
        MissionManager.Instance?.EnterPhase(MissionPhase.LANDED);
        _active = false;
        bridge.SetWarpIndex(0);
        GD.Print($"[HISTORICAL] {FlightName}: splashdown at T+{elapsed:F1} s.");
    }

    /// <summary>The orbits of Friendship 7 pass at x100, down to real time two minutes before retrofire.</summary>
    private void WarpTheCoast(SimulationBridge bridge, MercuryFlightPlan plan, double elapsed)
    {
        if (!_atlasProfile)
        {
            if (!_entryAnnounced && elapsed > 180.0)
            {
                bridge.SetWarpIndex(2);
                MissionManager.Instance?.EnterPhase(MissionPhase.COAST);
            }
            return;
        }
        double wake = plan.RetrofireSeconds - 120.0;
        if (!_orbitWarpArmed && elapsed >= MercuryAtlasFlightProfile.SpacecraftSeparationSeconds + 60.0 && elapsed < wake)
        {
            bridge.SetWarpIndex(6);
            _orbitWarpArmed = bridge.WarpIndex >= 6;
        }
        else if (_orbitWarpArmed && elapsed >= wake)
        {
            bridge.SetWarpIndex(0);
            _orbitWarpArmed = false;
        }
    }
}
