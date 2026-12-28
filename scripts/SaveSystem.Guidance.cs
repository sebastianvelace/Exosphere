namespace Exosphere.Game;

using System.Text.Json;
using System.Text.Json.Nodes;
using Exosphere.Simulation.Persistence;
using Godot;

/// <summary>A guidance with something to put back beside its own memory once a save has restored it.</summary>
public interface IResumedGuidance
{
    void OnGuidanceResumed();
}

public static partial class SaveSystem
{
    /// <summary>Every guidance of the flight scene whose memory travels in a save, by its key there.</summary>
    private static IEnumerable<(string Key, object? Guidance)> Guidances()
    {
        yield return ("mission", MissionManager.Instance);
        yield return ("ascent", AscentController.Instance);
        yield return (DirectorKey, HistoricalFlightProfileController.Instance);
        yield return ("booster_return", BoosterReturnController.Instance);
        yield return ("sas", SasModeController.Instance);
        yield return ("map_node", MapViewController.Instance?.Planner);
        yield return ("map_burn", AutopilotController.Instance);
        yield return ("transfer", TransferPlanner.Instance);
        yield return ("transfer_burn", ManeuverExecutor.Instance);
    }

    private const string DirectorKey = "director";

    private static Dictionary<string, JsonObject> CaptureGuidance() => Guidances()
        .Where(entry => entry.Guidance != null)
        .ToDictionary(entry => entry.Key, entry => GuidanceMemory.Capture(entry.Guidance!));

    /// <summary>
    /// Hands the flight back to the guidance that was flying it. Without a readable memory the
    /// historical director still resumes from the mission phase, and the crew is told that nobody
    /// else is steering.
    /// </summary>
    private static void RestoreGuidance(SaveGameV2 save)
    {
        bool lost = save.Guidance == null;
        bool directed = false;
        foreach (var (key, guidance) in Guidances())
        {
            if (guidance == null) continue;
            bool restored = false;
            if (save.Guidance?.GetValueOrDefault(key) is { } memory)
            {
                try
                {
                    GuidanceMemory.Restore(guidance, memory);
                    (guidance as IResumedGuidance)?.OnGuidanceResumed();
                    restored = true;
                }
                catch (System.Exception error) when (error is System.IO.InvalidDataException or JsonException)
                {
                    lost = true;
                    GD.PushWarning($"[SaveSystem] Guidance '{key}' not restored: {error.Message}");
                }
            }
            if (key == DirectorKey)
                directed = restored || HistoricalFlightProfileController.Instance!.ResumeFromPhase();
        }
        if (lost && !directed && SimulationBridge.Instance?.ActiveVessel is { IsGroundHeld: false, Throttle: > 0.0 })
            HUDController.Instance?.PushToast(HudText.Get("NO GUIDANCE IN THIS SAVE: THE CREW IS FLYING"));
    }
}
