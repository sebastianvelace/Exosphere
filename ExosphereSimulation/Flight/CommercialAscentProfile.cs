namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;

/// <summary>
/// Pointing loop of the [G] ascent on Falcon 9 and New Glenn. Their upper stages turn at 0.1 to
/// 2 rad/s² under a gimbal that slews at 3 to 4°/s, so gains that suit a booster either leave
/// them underdamped or outrun the gimbal, and a staging transient grows into a tumble that
/// lasts the whole burn. The gains follow the live authority instead, as on Titan stage two.
/// </summary>
public static class CommercialAscentProfile
{
    /// <summary>A full gimbal reversal takes 2.5 to 3.3 s; the loop stays inside that bandwidth.</summary>
    public const double NaturalFrequencyRadPerS = 0.6;
    public const double DampingRatio = 0.8;
    /// <summary>Gain left when the engines are out and only the thrusters turn the vehicle.</summary>
    public const double MaximumProportionalGain = 2.2;

    public static bool Flies(Vessel vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        foreach (var part in vessel.Parts.Parts)
            if (part.Definition.VehicleFamily is "falcon9" or "newglenn") return true;
        return false;
    }

    /// <summary>Pitch and yaw command that points the nose along <paramref name="aimWorld"/>.</summary>
    public static Vector3d ComputePointingCommand(Vessel vessel, CelestialBody body, Vector3d aimWorld)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        double authority = System.Math.Max(1e-6, vessel.GetPitchYawAngularAuthority(body));
        double gain = System.Math.Min(MaximumProportionalGain,
            NaturalFrequencyRadPerS * NaturalFrequencyRadPerS / authority);
        return AttitudeGuidance.ComputeAxisPointingCommand(vessel.Orientation, Vector3d.Up, aimWorld,
            vessel.AngularVelocity, gain, AttitudeGuidance.DampingGainFor(gain, authority, DampingRatio));
    }
}
