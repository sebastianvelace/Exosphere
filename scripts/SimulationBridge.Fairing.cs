namespace Exosphere.Game;

using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;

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

    /// <summary>Lets the launch escape tower go by itself. False when the vessel carries none.</summary>
    public bool JettisonEscapeTower()
    {
        var tower = ActiveVessel?.Parts.Parts.FirstOrDefault(part => part.Definition.HasVehicleRole("launch_escape_system")
            || part.Definition.HasVehicleRole("escape_tower"));
        return tower != null
            && DeployPartAsVessel(tower.InstanceId, tower.Definition.Name, new Vector3d(0.0, 1.5, 0.0)) != null;
    }

    /// <summary>[Space]: the next stage, or the fairing once no stage is left to drop.</summary>
    public void StageOrReleaseFairing()
    {
        if (ActiveVessel is { } vessel && CommercialAscentController.HasFirstStage(vessel)
            || !ReleaseFairing())
            TriggerStaging();
    }
}
