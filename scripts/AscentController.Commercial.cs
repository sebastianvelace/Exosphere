namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;

/// <summary>[G] and [H] on Falcon 9 and New Glenn: the published sequence of those rockets.</summary>
public partial class AscentController
{
    private CommercialAscentController? _commercial;
    private bool _fairingReady;

    /// <summary>True between first-stage cutoff and second-stage start, when no engine may run.</summary>
    public bool IsCoastingBetweenStages => _active
        && _commercial?.Phase is CommercialAscentPhase.FirstStageCutoff or CommercialAscentPhase.Separated;

    private void PrepareCommercial(SimulationBridge bridge, Vessel vessel, CelestialBody body)
    {
        _fairingReady = false;
        _commercial = CommercialAscentController.CanFly(vessel, body)
            && CommercialAscentDefinition.LoadFor(vessel, GameDataPath.Resolve(bridge.DataDirectory)) is { } sequence
                ? new CommercialAscentController(sequence, _holdAlt, _peTarget) : null;
    }

    private void StepCommercial(SimulationBridge bridge, Vessel vessel, CelestialBody body, Universe universe)
    {
        if (universe.TimeScale > 1.0) universe.TimeScale = 1.0;
        _q = vessel.GetDynamicPressure(body);
        var events = _commercial!.Step(vessel, body, universe.CurrentTime);
        _phase = _commercial.Phase switch
        {
            CommercialAscentPhase.SecondStage => Phase.Insert,
            CommercialAscentPhase.Orbit => Phase.Done,
            _ => Phase.Ascent,
        };
        if (events.HasFlag(CommercialAscentEvents.FirstStageCutoff))
            MissionManager.Instance?.EnterPhase(MissionPhase.MECO);
        if (events.HasFlag(CommercialAscentEvents.StageSeparation)) bridge.TriggerStaging();
        if (events.HasFlag(CommercialAscentEvents.SecondStageStart))
            MissionManager.Instance?.EnterPhase(MissionPhase.ASCENT_SHIP);
        if (events.HasFlag(CommercialAscentEvents.FairingRelease)) bridge.ReleaseFairing();
        if (events.HasFlag(CommercialAscentEvents.Orbit))
        {
            MissionManager.Instance?.EnterPhase(MissionPhase.ORBIT);
            _active = false;
        }
        if (events != CommercialAscentEvents.None)
            GD.Print($"[ASCENT-AP] {events} at {_alt / 1000:F1} km, {_apo / 1000:F0}×{_per / 1000:F0} km");
        QueueRedraw();
    }

    /// <summary>[H]: the same aim, with the throttle, the staging and the fairing left to the player.</summary>
    private void AssistCommercial(Vessel vessel, CelestialBody body, Vector3d up, double epoch)
    {
        _fairingReady = _commercial!.CanReleaseFairing(vessel, body);
        vessel.PitchYawRoll = CommercialAscentProfile.ComputePointingCommand(vessel, body,
            _alt < 200.0 ? up : _commercial.ComputeAim(vessel, body, epoch));
    }
}
