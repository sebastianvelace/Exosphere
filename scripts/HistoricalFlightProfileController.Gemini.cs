namespace Exosphere.Game;

using System.Linq;
using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;

/// <summary>The director on the chase of the Agena: <see cref="GeminiRendezvous"/> flies it, here are warp and capture.</summary>
public partial class HistoricalFlightProfileController
{
    private void ChaseTheAgena(SimulationBridge bridge, Vessel gemini, Vessel agena, CelestialBody earth, double elapsed)
    {
        var geminiPort = gemini.Parts.Parts.FirstOrDefault(part => part.Definition.HasVehicleRole("gemini_docking_port"));
        var agenaPort = agena.Parts.Parts.FirstOrDefault(part => part.Definition.HasVehicleRole("agena_target_docking_port"));
        if (geminiPort == null || agenaPort == null) return;
        _geminiChase ??= new GeminiRendezvous(_startTime);
        var flown = _geminiChase.Phase;
        if (_geminiChase.Step(gemini, geminiPort, agena, agenaPort, earth, bridge.Universe.CurrentTime))
        {
            GD.Print($"[HISTORICAL] Gemini VIII: {flown} over at T+{elapsed:F0} s ({_geminiChase.LastDeltaVMps:F1} m/s), "
                + $"{(gemini.Position - agena.Position).Magnitude / 1000.0:F2} km from the Agena.");
            if (_geminiChase.BlockReason is { } reason) GD.PrintErr($"[HISTORICAL] Gemini burn stopped: {reason}");
            MissionManager.Instance?.EnterPhase(MissionPhase.ORBIT);
        }
        double wait = _geminiChase.SecondsToNextAction;
        bridge.SetWarpIndex(_geminiChase.Phase == GeminiChasePhase.StationKeeping && _geminiChase.IsHolding ? BurnWarpIndex
            : wait > 3_600.0 ? 7 : wait > 600.0 ? 5 : wait > 60.0 ? 3 : 0);
        if (!_geminiChase.IsReadyToCapture) return;
        if (!bridge.Universe.TryDock(agena.Id, agenaPort.InstanceId, gemini.Id, geminiPort.InstanceId, "gemini8-agena-docking").Succeeded)
            return;
        _docked = true;
        gemini.TranslationCommand = Vector3d.Zero;
        gemini.PitchYawRoll = Vector3d.Zero;
        GD.Print($"[HISTORICAL] First docking achieved with Agena 5003 at T+{elapsed:F0} s.");
    }
}
