namespace Exosphere.Simulation.Persistence;

/// <summary>
/// Pad a saved flight belongs to. The scene builds its pad, ground and clouds before the vessels
/// are restored, so this is read from the file first.
/// </summary>
public static class SavedLaunchSite
{
    /// <summary>
    /// The recorded site. Saves older than <see cref="SaveGameV2.LaunchSiteId"/> take it from their
    /// mission, or from the pad nearest to a vessel still held on the ground; null when neither
    /// says. The last case puts <paramref name="universe"/>'s bodies at the save's epoch.
    /// </summary>
    public static string? Resolve(SaveGameV2 save, Universe universe,
        IReadOnlyDictionary<string, LaunchSite> sites, string? missionSiteId)
    {
        ArgumentNullException.ThrowIfNull(save);
        ArgumentNullException.ThrowIfNull(universe);
        ArgumentNullException.ThrowIfNull(sites);
        if (save.LaunchSiteId is { } recorded && sites.ContainsKey(recorded)) return recorded;
        if (missionSiteId is not null && sites.ContainsKey(missionSiteId)) return missionSiteId;

        var held = save.Vessels.Where(vessel => vessel.IsGroundHeld)
            .OrderByDescending(vessel => vessel.Id == save.ActiveVesselId).FirstOrDefault();
        if (held?.ReferenceBodyId is not { } bodyId || universe.GetBody(bodyId) is not { } body) return null;
        universe.SetSimulationTime(save.SimulationTime);
        var position = held.Position.ToVector();
        return sites.Values.Where(site => site.BodyId == bodyId)
            .MinBy(site => (site.GetPosition(body, save.SimulationTime) - position).MagnitudeSquared)?.Id;
    }
}
