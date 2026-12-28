namespace Exosphere.Game;

using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Persistence;
using Exosphere.Simulation.Systems;
using Godot;

/// <summary>
/// Disk adapter for the authoritative, simulation-layer SaveGameV2 codec.
/// Writes are atomic and legacy partial saves are migrated on read.
/// Mission saves live under Godot <c>user://saves</c> (cross-platform).
/// Existing Linux saves under <c>~/.local/share/Exosphere/saves</c> remain readable.
/// </summary>
public static partial class SaveSystem
{
    /// <summary>
    /// Canonical save folder for new writes (Linux + Windows via OS.GetUserDataDir).
    /// </summary>
    private static string PrimarySaveDirectory =>
        ProjectSettings.GlobalizePath("user://saves");

    /// <summary>
    /// Pre-export Linux path kept only so old slots still load.
    /// </summary>
    private static string LegacyLinuxSaveDirectory =>
        System.IO.Path.Combine(
            System.Environment.GetFolderPath(
                System.Environment.SpecialFolder.UserProfile),
            ".local", "share", "Exosphere", "saves");

    public static SaveGameV2? LastLoadedMetadata { get; private set; }

    /// <summary>
    /// Mission phase to apply once the deferred MissionManager child exists.
    /// </summary>
    public static MissionPhase? PendingMissionPhase { get; set; }
    public static VesselSystemsState? PendingSystemsState { get; set; }
    public static Dictionary<string, VesselSystemsState>?
        PendingMaterializedSystemsStates { get; set; }
    public static MissionCallbackQueueState? PendingCallbackState { get; set; }

    public static void SaveGame(string slotName = "quicksave")
    {
        var bridge = SimulationBridge.Instance;
        if (bridge?.Universe == null) return;

        string safeSlot = NormalizeSlotName(slotName);
        System.IO.Directory.CreateDirectory(PrimarySaveDirectory);
        var save = SaveGameV2Codec.Capture(
            bridge.Universe, LastLoadedMetadata);
        save.LaunchSiteId = bridge.LaunchSiteId;
        save.FlightProfileId = bridge.ActiveFlightProfileId;
        save.Guidance = CaptureGuidance();
        save.VesselSystems.Clear();
        // The metadata comes from the last save of the session, which may be of another flight.
        save.Mission = CampaignRuntime.Instance?.CaptureMissionState() ?? new MissionSaveV2();
        if (SystemsController.Instance is { } systemsController)
        {
            foreach (var (vesselId, state) in systemsController
                .CaptureMaterializedSaveStates(bridge.Universe.CurrentTime))
                save.VesselSystems[vesselId] = state;
        }
        if (CampaignRuntime.Instance?.Campaign?.State is { } campaign)
            save.Campaign = campaign;
        save.Mission.Phase =
            MissionManager.Instance?.Phase.ToString()
            ?? save.Mission.Phase;
        if (MissionManager.Instance is { } missionManager)
        {
            MissionCallbackQueueState callbackState =
                missionManager.CaptureCallbackState();
            save.Mission.NextCallbackSequence = callbackState.NextSequence;
            save.Mission.CallbackEvents = callbackState.Events;
        }
        string path = System.IO.Path.Combine(
            PrimarySaveDirectory, $"{safeSlot}.json");
        string temporary = path + ".tmp";
        System.IO.File.WriteAllText(
            temporary, SaveGameV2Json.Serialize(save));
        System.IO.File.Move(temporary, path, overwrite: true);
        LastLoadedMetadata = save;
        GD.Print($"[SaveSystem] Saved V2 to {path}");
    }

    public static bool HasSlot(string slotName) =>
        ResolveExistingSaveFile(NormalizeSlotName(slotName)) is { } path && System.IO.File.Exists(path);

    /// <summary>Removes a slot from the primary save folder (legacy copies are left alone).</summary>
    public static void DeleteSlot(string slotName)
    {
        string path = System.IO.Path.Combine(PrimarySaveDirectory, $"{NormalizeSlotName(slotName)}.json");
        if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
    }

    /// <summary>
    /// Completes a "continue" request with the pad and the profile of the saved flight, which the
    /// scene needs before the save itself is restored.
    /// </summary>
    public static LaunchIntent CompleteContinueIntent(LaunchIntent intent, string dataPath, Universe universe)
    {
        if (ReadSlot(intent.SaveSlot!) is not { } save) return intent;
        string? missionSite = null;
        if (save.LaunchSiteId is null && save.Mission.MissionId is { } missionId)
            missionSite = MissionDefinitionCatalog.LoadFromDirectory(System.IO.Path.Combine(dataPath, "missions"))
                .Definitions.GetValueOrDefault(missionId)?.LaunchSiteId;
        var sites = LaunchSite.LoadAllFromDirectory(System.IO.Path.Combine(dataPath, "launch_sites"));
        return new LaunchIntent
        {
            Mode = intent.Mode,
            SaveSlot = intent.SaveSlot,
            LaunchSiteId = SavedLaunchSite.Resolve(save, universe, sites, missionSite) ?? intent.LaunchSiteId,
            FlightProfileId = save.FlightProfileId ?? intent.FlightProfileId,
        };
    }

    /// <summary>Reopens the flight scene on a saved flight.</summary>
    public static bool ContinueInNewScene(SceneTree tree, string slotName)
    {
        CraftLaunchRequest.Set(new LaunchIntent { Mode = "continue", SaveSlot = slotName });
        return tree.ChangeSceneToFile("res://scenes/flight/Flight.tscn") == Error.Ok;
    }

    /// <summary>
    /// [F9]: loads in place a save of this same free flight. A save from another pad or profile, or
    /// a mission on either side, reopens the scene: the pad, the environment, the director and the
    /// mission evidence are built with it.
    /// </summary>
    public static bool QuickLoad(SceneTree tree, string slotName = "quicksave")
    {
        var bridge = SimulationBridge.Instance;
        if (bridge == null || ReadSlot(slotName) is not { } save) return false;
        bool sameFlight = save.Mission.MissionId == null
            && CampaignRuntime.Instance?.Director == null
            && save.LaunchSiteId == bridge.LaunchSiteId
            && save.FlightProfileId == bridge.ActiveFlightProfileId;
        return sameFlight ? LoadGame(slotName) : ContinueInNewScene(tree, slotName);
    }

    private static SaveGameV2? ReadSlot(string slotName)
    {
        if (ResolveExistingSaveFile(NormalizeSlotName(slotName)) is not { } path) return null;
        try
        {
            return SaveGameV2Json.DeserializeOrMigrate(System.IO.File.ReadAllText(path));
        }
        catch (System.Exception ex)
        {
            GD.PushError($"[SaveSystem] Could not read '{path}': {ex.Message}");
            return null;
        }
    }

    public static bool LoadGame(string slotName = "quicksave")
    {
        PendingSystemsState = null;
        PendingMaterializedSystemsStates = null;
        PendingCallbackState = null;
        string safeSlot = NormalizeSlotName(slotName);
        string? path = ResolveExistingSaveFile(safeSlot);
        if (path == null || !System.IO.File.Exists(path)) return false;

        var bridge = SimulationBridge.Instance;
        if (bridge == null) return false;

        try
        {
            string text = System.IO.File.ReadAllText(path);
            var save = SaveGameV2Json.DeserializeOrMigrate(text);
            string partsPath = GameDataPath.Combine("parts");
            var catalog = PartCatalog.LoadFromDirectory(partsPath);
            // A save made on the dated ephemeris needs its mission's environment before the
            // bodies are put back at its epoch (environment plan E5).
            if (save.EphemerisId == "de440" && bridge.Universe.Environment.Ephemeris.Id != "de440")
                bridge.ApplyMissionEnvironment(save.Mission.MissionId, setLaunchEpoch: false);
            SaveGameV2Codec.Restore(bridge.Universe, save, catalog);
            LastLoadedMetadata = save;
            PendingSystemsState = null;
            PendingMaterializedSystemsStates = null;
            PendingCallbackState = null;

            if (SystemsController.Instance is { } systemsController)
            {
                if (save.VesselSystems.Count > 0)
                    systemsController.RestoreMaterializedSaveStates(
                        save.VesselSystems, save.SimulationTime);
                else
                    systemsController.ResetForLoadedSimulation();
            }
            else
            {
                if (save.VesselSystems.Count > 0)
                    PendingMaterializedSystemsStates = new(
                        save.VesselSystems, StringComparer.Ordinal);
            }

            var callbackState = new MissionCallbackQueueState
            {
                NextSequence = save.Mission.NextCallbackSequence,
                Events = save.Mission.CallbackEvents,
            };
            callbackState.Validate();
            if (MissionManager.Instance is { } missionManager)
                missionManager.RestoreCallbackState(callbackState);
            else
                PendingCallbackState = callbackState;

            int warpIndex = Array.FindIndex(
                SimulationBridge.WarpLevels,
                value => System.Math.Abs(value - save.TimeScale) < 1e-9);
            bridge.SetWarpIndex(warpIndex >= 0 ? warpIndex : 0);
            bridge.RebuildVesselRenderers();

            if (!string.IsNullOrWhiteSpace(save.Mission.Phase)
                && Enum.TryParse(
                    save.Mission.Phase,
                    ignoreCase: true,
                    out MissionPhase phase))
            {
                if (MissionManager.Instance != null)
                    MissionManager.Instance.ResumePhase(phase);
                else
                    PendingMissionPhase = phase;
            }
            // A new scene adds its controllers after this call, in the same deferred queue.
            if (MissionManager.Instance != null) RestoreGuidance(save);
            else Callable.From(() => RestoreGuidance(save)).CallDeferred();

            GD.Print(
                $"[SaveSystem] Loaded schema {save.SchemaVersion} from {path}");
            SunController.Instance?.RestartPadDaylight();
            return true;
        }
        catch (System.Exception ex)
        {
            GD.PushError(
                $"[SaveSystem] Could not load '{path}': {ex.Message}");
            return false;
        }
    }

    public static string[] ListSaveSlots(
        string? saveDirectory = null)
    {
        if (saveDirectory != null)
            return ListSlotsInDirectory(saveDirectory)
                .OrderBy(name => name, System.StringComparer.OrdinalIgnoreCase)
                .ToArray();

        var names = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (string name in ListSlotsInDirectory(PrimarySaveDirectory))
            names.Add(name);
        foreach (string name in ListSlotsInDirectory(LegacyLinuxSaveDirectory))
            names.Add(name);
        return names
            .OrderBy(name => name, System.StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static bool HasSaveSlots(string? saveDirectory = null) =>
        ListSaveSlots(saveDirectory).Length > 0;

    public static CampaignSaveV2 ReadMostRecentCampaignState(
        string? saveDirectory = null)
    {
        IEnumerable<string> candidates = saveDirectory != null
            ? EnumerateSaveFiles(saveDirectory)
            : EnumerateSaveFiles(PrimarySaveDirectory)
                .Concat(EnumerateSaveFiles(LegacyLinuxSaveDirectory));

        foreach (string path in candidates
                     .OrderByDescending(System.IO.File.GetLastWriteTimeUtc))
        {
            try
            {
                var save = SaveGameV2Json.DeserializeOrMigrate(
                    System.IO.File.ReadAllText(path));
                return save.Campaign;
            }
            catch
            {
                // A corrupt unrelated slot must not hide a valid campaign profile.
            }
        }
        return new CampaignSaveV2();
    }

    private static string? ResolveExistingSaveFile(string safeSlot)
    {
        string primary = System.IO.Path.Combine(
            PrimarySaveDirectory, $"{safeSlot}.json");
        if (System.IO.File.Exists(primary))
            return primary;
        string legacy = System.IO.Path.Combine(
            LegacyLinuxSaveDirectory, $"{safeSlot}.json");
        if (System.IO.File.Exists(legacy))
            return legacy;
        return null;
    }

    private static string[] ListSlotsInDirectory(string directory)
    {
        if (!System.IO.Directory.Exists(directory)) return [];
        return System.IO.Directory.GetFiles(directory, "*.json")
            .Select(System.IO.Path.GetFileNameWithoutExtension)
            .Where(name => name != null)
            .Cast<string>()
            .ToArray();
    }

    private static IEnumerable<string> EnumerateSaveFiles(string directory)
    {
        if (!System.IO.Directory.Exists(directory))
            return [];
        return System.IO.Directory.GetFiles(directory, "*.json");
    }

    private static string NormalizeSlotName(string slotName)
    {
        string result =
            System.IO.Path.GetFileNameWithoutExtension(slotName.Trim());
        if (string.IsNullOrWhiteSpace(result)
            || result.IndexOfAny(
                System.IO.Path.GetInvalidFileNameChars()) >= 0)
            throw new System.ArgumentException(
                "Invalid save slot name.", nameof(slotName));
        return result;
    }
}
