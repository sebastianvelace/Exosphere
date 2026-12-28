namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;

/// <summary>
/// Releases a payload fairing as its two halves: the shell leaves the stage without an impulse
/// and its pushers open it along the split plane, so the stage keeps its velocity.
/// </summary>
public static class FairingSeparation
{
    /// <summary>The closed, deployable fairing the vessel carries, or null.</summary>
    public static Part? Find(Vessel vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        foreach (var part in vessel.Parts.Parts)
            if (part.Definition is { Category: PartCategory.Fairing, Deployable: true } && !part.IsBroken)
                return part;
        return null;
    }

    /// <summary>
    /// Free-molecular heating of a face square to the flow, ½ρv³ (W/m²): the quantity launch
    /// providers limit before they expose a payload.
    /// </summary>
    public static double FreeMolecularHeating(Vessel vessel, CelestialBody body)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(body);
        double speed = vessel.GetAirRelativeVelocity(body).Magnitude;
        return 0.5 * body.AtmosphericDensityAt(vessel.Position, vessel.GetAltitude(body)) * speed * speed * speed;
    }

    /// <summary>
    /// Splits the fairing off <paramref name="carrier"/> and returns its halves, still where they
    /// were and moving apart across the body axis at <paramref name="halfSpeedMps"/> each. Empty
    /// without a fairing. The caller adds them to the universe.
    /// </summary>
    public static IReadOnlyList<Vessel> Release(Vessel carrier, double halfSpeedMps)
    {
        if (Find(carrier) is not { } fairing
            || carrier.DeployPayload(fairing.InstanceId, "Fairing", Vector3d.Zero) is not { } shell)
            return [];
        var definition = fairing.Definition.CreateFairingHalf();
        // The drawn half covers +Z; the other one is the same shell turned about the long axis.
        return [Half("A", Quaterniond.Identity),
            Half("B", Quaterniond.FromAxisAngle(Vector3d.Up, System.Math.PI))];

        Vessel Half(string side, Quaterniond turn)
        {
            var orientation = (shell.Orientation * turn).Normalize();
            var half = new Vessel
            {
                Name = $"{carrier.Name} fairing half {side}",
                Position = shell.Position,
                Velocity = shell.Velocity + orientation.Rotate(new Vector3d(0, 0, 1)) * halfSpeedMps,
                Orientation = orientation,
                AngularVelocity = shell.AngularVelocity,
                ReferenceBodyId = shell.ReferenceBodyId,
            };
            half.Parts.SetRoot(new Part(definition, $"{fairing.InstanceId}:{side}")
            {
                Temperature = fairing.Temperature,
                SkinTemperature = fairing.SkinTemperature,
                ThermalDamage = fairing.ThermalDamage,
            });
            return half;
        }
    }
}
