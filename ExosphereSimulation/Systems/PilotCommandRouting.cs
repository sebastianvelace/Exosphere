namespace Exosphere.Simulation.Systems;

/// <summary>
/// Decides whether player stick/throttle write the onboard FCS directly or
/// travel through the ground-command uplink (light-time + LOS gating).
/// A crewed craft is flown from its own cabin wherever it is; an uncrewed one uses the
/// ground path. Structural dead-stick claims neither — <c>Vessel.Tick</c> zeros
/// the stick via <c>ControlAuthority</c>.
/// </summary>
public static class PilotCommandRouting
{
    /// <summary>
    /// True when the HUD should write <c>PitchYawRoll</c> / throttle deltas
    /// straight to the vessel. Link-down must not block this path.
    /// </summary>
    public static bool UsesOnboardStick(bool crewInControl, bool structuralControlLost)
    {
        if (structuralControlLost) return false;
        return crewInControl;
    }

    /// <summary>
    /// True when a new command can reach the vehicle. Silence stops the ground, not the vehicle: a crew
    /// commands it from the cabin and what the onboard computer already runs goes on, as in the
    /// lunar-orbit insertion and return burns Apollo 8 made behind the Moon.
    /// </summary>
    public static bool AcceptsCommands(bool crewInControl, bool linkUp) => crewInControl || linkUp;

    /// <summary>
    /// True when attitude/throttle samples should go through
    /// <see cref="GroundCommandRelay"/> (may delay or drop on LOS).
    /// </summary>
    public static bool UsesGroundUplink(bool crewInControl, bool structuralControlLost)
    {
        if (structuralControlLost) return false;
        return !crewInControl;
    }
}
