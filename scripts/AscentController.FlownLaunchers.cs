namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;

/// <summary>[G], [L] and [H] on Redstone, Atlas and Titan: the sequence each of them flew.</summary>
public partial class AscentController
{
    private FlownAscentController? _launcher;

    /// <summary>The spacecraft of a suborbital Mercury, which the autopilot flies until its parachutes.</summary>
    private MercurySpacecraftSequence? _capsule;

    private void PrepareLauncher(SimulationBridge bridge, Vessel vessel, CelestialBody body, double epoch)
    {
        _launcher = null;
        _capsule = null;
        if (body.Id != "earth" || FlownAscentController.LauncherOf(vessel) is not { } launcher) return;
        _launcher = new FlownAscentController(launcher);
        if (!vessel.IsGroundHeld)
            _launcher.Resume(vessel, body, MissionManager.Instance?.LiftoffTime ?? epoch, bridge.GetLaunchHeadingDirection());
    }

    private void StepLauncher(SimulationBridge bridge, Vessel vessel, CelestialBody body, Universe universe)
    {
        _q = vessel.GetDynamicPressure(body);
        _twr = vessel.GetThrustToWeightRatio(body);
        if (_capsule != null)
        {
            StepCapsule(bridge, vessel, body, universe.CurrentTime);
            return;
        }
        if (universe.TimeScale > 1.0) universe.TimeScale = 1.0;
        var events = _launcher!.Step(vessel, body, universe.CurrentTime, bridge.GetLaunchHeadingDirection());
        bridge.CarryOut(events, _launcher.Launcher);
        if (!vessel.IsGroundHeld && _phase == Phase.Ignition) _phase = Phase.Ascent;
        if (events != FlownAscentEvents.None)
            GD.Print($"[ASCENT-AP] {events} at T+{universe.CurrentTime - _launcher.LiftoffEpoch:F1} s, {_alt / 1000:F1} km, {_apo / 1000:F0}×{_per / 1000:F0} km");
        if (_launcher.IsComplete)
        {
            _phase = Phase.Done;
            if (_launcher.Launcher == FlownLauncher.MercuryRedstone)
                _capsule = new MercurySpacecraftSequence(MercuryRedstoneFlightProfile.Spacecraft);
            else
                _active = false;
        }
        QueueRedraw();
    }

    private void StepCapsule(SimulationBridge bridge, Vessel vessel, CelestialBody body, double epoch)
    {
        var events = _capsule!.Step(vessel, body, epoch - _launcher!.LiftoffEpoch);
        if (events.HasFlag(MercurySpacecraftEvents.RetroPackJettison)) bridge.JettisonRetroPack();
        if (events.HasFlag(MercurySpacecraftEvents.ParachutesArmed)) _active = false;
        if (events != MercurySpacecraftEvents.None)
            GD.Print($"[ASCENT-AP] {events} at T+{epoch - _launcher.LiftoffEpoch:F1} s, {_alt / 1000:F1} km");
        QueueRedraw();
    }
}
