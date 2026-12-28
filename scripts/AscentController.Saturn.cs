namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;

/// <summary>[G], [L] and [H] on a Saturn V: the flown sequence of its stages, due east.</summary>
public partial class AscentController
{
    /// <summary>Periapsis that clears the atmosphere, where the S-IVB cuts off.</summary>
    private const double SaturnMinimumPeriapsisM = 180_000.0;

    private SaturnVAscentController? _saturn;

    /// <summary>Seconds before range zero at which this vehicle lights its engines; null for the default count.</summary>
    public double? IgnitionLeadSeconds => SimulationBridge.Instance?.ActiveVessel is { } vessel
        && SaturnVAscentController.CanFly(vessel) ? -SaturnVAscentSchedule.For(vessel).IgnitionRangeTimeSeconds : null;

    private void PrepareSaturn(Vessel vessel, CelestialBody body, double epoch)
    {
        _saturn = null;
        if (body.Id != "earth" || !SaturnVAscentController.CanFly(vessel)) return;
        var schedule = SaturnVAscentSchedule.For(vessel);
        _holdAlt = Apollo8FlightProfile.ParkingOrbitAltitudeM;
        _saturn = vessel.IsGroundHeld
            ? new SaturnVAscentController(schedule, SaturnMinimumPeriapsisM)
            : SaturnVAscentController.Resume(schedule, SaturnMinimumPeriapsisM, null, vessel, body,
                (MissionManager.Instance?.LiftoffTime ?? epoch) - schedule.HoldDownReleaseRangeTimeSeconds, epoch);
    }

    private void StepSaturn(SimulationBridge bridge, Vessel vessel, CelestialBody body, Universe universe, Vector3d east)
    {
        if (universe.TimeScale > 1.0) universe.TimeScale = 1.0;
        _q = vessel.GetDynamicPressure(body);
        _twr = vessel.GetThrustToWeightRatio(body);
        var events = _saturn!.Step(vessel, body, universe.CurrentTime, east);
        if (vessel.IsGroundHeld) { QueueRedraw(); return; }
        if (events.HasFlag(SaturnVAscentEvents.Liftoff))
        {
            MissionManager.Instance?.NotifyHoldDownReleased();
            GD.Print($"[ASCENT-AP] liftoff — TWR {_twr:F2}");
        }
        _phase = _saturn.Phase switch
        {
            SaturnVAscentPhase.ThirdStage => Phase.Insert,
            SaturnVAscentPhase.Orbit => Phase.Done,
            _ => Phase.Ascent,
        };
        if (events.HasFlag(SaturnVAscentEvents.FirstStageSeparation))
        {
            bridge.TriggerStaging();
            MissionManager.Instance?.EnterPhase(MissionPhase.SEPARATION);
        }
        if (events.HasFlag(SaturnVAscentEvents.EscapeTowerJettison)) bridge.JettisonEscapeTower();
        if (events.HasFlag(SaturnVAscentEvents.SecondStageSeparation)) bridge.TriggerStaging();
        if (events.HasFlag(SaturnVAscentEvents.Orbit))
        {
            MissionManager.Instance?.EnterPhase(MissionPhase.ORBIT);
            _active = false;
        }
        if (events != SaturnVAscentEvents.None)
            GD.Print($"[ASCENT-AP] {events} at {_alt / 1000:F1} km, {_apo / 1000:F0}×{_per / 1000:F0} km");
        QueueRedraw();
    }
}
