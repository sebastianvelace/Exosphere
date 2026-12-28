namespace Exosphere.Simulation.Systems;

/// <summary>Who flies a craft that no mission assigned a crew to, and what their loss leaves on record.</summary>
public static class CabinCrew
{
    /// <summary>
    /// Fills the seats of every cabin with declared life support when nobody is aboard. A Starship
    /// has none declared: its test flights carry no crew, so it stays uncrewed and flies on
    /// ground commands.
    /// </summary>
    public static void Seat(Vessel vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        if (vessel.Crew.Count > 0) return;
        int seats = vessel.Parts.Parts.Sum(part =>
            part.Definition.LifeSupport?.CabinVolumeM3 > 0.0 ? part.Definition.MaxCrew : 0);
        for (int seat = 1; seat <= seats; seat++)
            vessel.Crew.Add(new CrewMember { Id = $"{vessel.Id}-crew-{seat}", FirstName = "Crew", LastName = $"{seat}" });
    }

    /// <summary>
    /// Marks everybody aboard as lost, which is what the mission evidence, the save and the debrief read.
    /// </summary>
    public static void RecordLoss(Vessel vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        foreach (var member in vessel.Crew) member.Status = CrewStatus.Dead;
    }

    /// <summary>
    /// True while every named member lives aboard some intact vessel: a crew may be split, as
    /// Collins in Columbia was from Armstrong and Aldrin in Eagle.
    /// </summary>
    public static bool AreAlive(IReadOnlyCollection<string> crewIds, IReadOnlyList<Vessel> vessels) =>
        crewIds.All(id => vessels.Any(vessel => !vessel.IsDestroyed
            && vessel.Crew.Any(member => string.Equals(member.Id, id, StringComparison.Ordinal)
                && member.Status != CrewStatus.Dead)));
}
