namespace Exosphere.Game;

using Exosphere.Simulation.Flight;

public partial class SimulationBridge
{
    /// <summary>
    /// Drops the active vehicle's fairing as two halves that fly on by themselves. False when
    /// it carries none.
    /// </summary>
    public bool ReleaseFairing()
    {
        if (ActiveVessel is not { } carrier
            || CommercialAscentDefinition.LoadFor(carrier, GameDataPath.Resolve(DataDirectory)) is not { } sequence)
            return false;
        var halves = FairingSeparation.Release(carrier, sequence.FairingHalfSpeedMps);
        if (halves.Count == 0) return false;
        _vesselRenderer?.BuildFromVessel(carrier);
        foreach (var half in halves)
        {
            Universe.AddVessel(half);
            SpawnDebrisRenderer(half, "Fairing_");
            PublishMissionCallback("VesselStaged", half.Id,
                () => EmitSignal(SignalName.VesselStaged, half.Id), half.Id);
        }
        return true;
    }

    /// <summary>[Space]: the next stage, or the fairing once no stage is left to drop.</summary>
    public void StageOrReleaseFairing()
    {
        if (ActiveVessel is { } vessel && CommercialAscentController.HasFirstStage(vessel)
            || !ReleaseFairing())
            TriggerStaging();
    }
}
