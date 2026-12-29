namespace Exosphere.Game;

using System.Linq;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;

public partial class SimulationBridge
{
    /// <summary>
    /// Carries out what the guidance of a Mercury or Gemini launcher reports: the splits, and the mission
    /// phases that follow from them.
    /// </summary>
    public void CarryOut(FlownAscentEvents events, FlownLauncher launcher)
    {
        if (events.HasFlag(FlownAscentEvents.Liftoff)) MissionManager.Instance?.NotifyHoldDownReleased();
        if (events.HasFlag(FlownAscentEvents.StageSeparation))
        {
            // The Atlas drops two engines and keeps its tank; the Titan drops a stage.
            if (launcher == FlownLauncher.MercuryAtlas)
                DeployRole("booster_engine_package", new Vector3d(0.0, -0.8, 0.0));
            else
            {
                TriggerStaging();
                if (ActiveVessel is { } upper) upper.Throttle = 1.0;
                MissionManager.Instance?.EnterPhase(MissionPhase.SEPARATION);
            }
        }
        if (events.HasFlag(FlownAscentEvents.EscapeTowerJettison)) JettisonEscapeTower();
        if (events.HasFlag(FlownAscentEvents.EngineCutoff)) MissionManager.Instance?.EnterPhase(MissionPhase.MECO);
        if (!events.HasFlag(FlownAscentEvents.SpacecraftSeparation)) return;
        TriggerStaging();
        if (ActiveVessel is { } spacecraft) spacecraft.SASEnabled = false;
        MissionManager.Instance?.EnterPhase(launcher == FlownLauncher.MercuryRedstone
            ? MissionPhase.SEPARATION : MissionPhase.ORBIT);
    }

    /// <summary>Lets the retro pack go from the heat shield, as its straps did.</summary>
    public void JettisonRetroPack() => DeployRole("retro_pack", new Vector3d(0.0, -1.5, 0.0));

    private void DeployRole(string role, Vector3d separationVelocityLocal)
    {
        var part = ActiveVessel?.Parts.Parts.FirstOrDefault(part => part.Definition.HasVehicleRole(role));
        if (part != null) DeployPartAsVessel(part.InstanceId, part.Definition.Name, separationVelocityLocal);
    }
}
