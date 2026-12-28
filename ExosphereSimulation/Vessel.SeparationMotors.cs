using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;

namespace Exosphere.Simulation;

/// <summary>Solid motors that part the stages, and the interstage that drops after them.</summary>
public partial class Vessel
{
    /// <summary>Mean force of the separation motors over this step (body frame, N).</summary>
    public Vector3d SeparationMotorForceBody { get; private set; }

    /// <summary>Point of the stack axis where that force acts.</summary>
    internal Vector3d SeparationMotorPointBody { get; private set; }

    internal bool HasRunningStageClock
    {
        get
        {
            foreach (var part in Parts.Parts)
                if (part.StageClockS != null) return true;
            return false;
        }
    }

    /// <summary>
    /// Part whose clock has run out and must leave the vehicle now, handed over once; the owner of the
    /// vessels detaches it with <see cref="DeployPayload"/>.
    /// </summary>
    public Part? TakePartDueToFallOff()
    {
        foreach (var part in Parts.Parts)
        {
            if (!(part.Definition.FallsOffAfterS > 0.0 && part.StageClockS >= part.Definition.FallsOffAfterS)) continue;
            part.StageClockS = null;
            return part;
        }
        return null;
    }

    /// <summary>Lights the separation motors of the part and starts the count to its own release.</summary>
    public static void StartStageClock(Part part)
    {
        if (part.Definition.SeparationMotors != null || part.Definition.FallsOffAfterS > 0.0) part.StageClockS ??= 0.0;
    }

    private void AdvanceStageClocks(double dt)
    {
        SeparationMotorForceBody = Vector3d.Zero;
        SeparationMotorPointBody = Vector3d.Zero;
        double moment = 0.0;
        foreach (var part in Parts.Parts)
        {
            if (part.StageClockS is not { } clock) continue;
            var motors = part.Definition.SeparationMotors;
            // The step that sees the burn end carries only the impulse that was left.
            double burning = System.Math.Clamp(((motors?.BurnS ?? 0.0) - clock) / dt, 0.0, 1.0);
            if (burning > 0.0 && Parts.TryGetPartLocalPosition(part, out var centre))
            {
                double force = motors!.AxialForceN * burning;
                SeparationMotorForceBody += new Vector3d(0.0, force, 0.0);
                moment += force * (centre.Y + motors.PositionYM);
            }
            bool done = clock + dt >= (motors?.BurnS ?? 0.0) && part.Definition.FallsOffAfterS <= 0.0;
            part.StageClockS = done ? null : clock + dt;
        }
        if (SeparationMotorForceBody.Y != 0.0)
            SeparationMotorPointBody = new Vector3d(0.0, moment / SeparationMotorForceBody.Y, 0.0);
    }
}
