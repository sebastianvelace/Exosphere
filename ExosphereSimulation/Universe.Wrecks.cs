namespace Exosphere.Simulation;

using Exosphere.Simulation.Math;

public partial class Universe
{
    private const double WreckAirStepSeconds = 0.1, WreckVacuumStepSeconds = 5.0;

    /// <summary>
    /// A destroyed vessel is dead mass: it keeps the velocity and the tumble it had, falls under
    /// gravity and the drag of its hull until it meets the ground, and then lies there.
    /// </summary>
    private void AdvanceWreck(Vessel vessel, double dt)
    {
        if (vessel.IsSurfaceSettled)
        {
            AdvanceSurfaceAnchor(vessel, ResolveSurfaceBody(vessel), dt);
            return;
        }
        if (dt <= 0.0 || _bodies.Count == 0 || !HasFinitePhysicalState(vessel)) return;

        vessel.Throttle = 0.0;
        vessel.PitchYawRoll = Vector3d.Zero;
        vessel.IsOnRails = false;
        vessel.OrbitalState = null;

        // The bodies already stand where the tick ends. In the free-falling frame of the dominant
        // body the fall needs its field alone; the tides of the others are under a microgravity.
        var body = GetDominantBodyAt(vessel.CenterOfMass, CurrentTime);
        var (bodyPosition, bodyVelocity) = BodyStateAt(body, CurrentTime);
        var position = vessel.CenterOfMass - bodyPosition;
        var velocity = vessel.CenterOfMassVelocity - bodyVelocity;
        double mass = vessel.TranslationalMassKg;
        double airTop = body.Atmosphere?.MaxAltitude ?? 0.0;

        for (double left = dt; left > 1e-9;)
        {
            double altitude = body.GetAltitude(body.Position + position);
            double clearance = altitude - airTop, fall = velocity.Magnitude;
            double step = System.Math.Min(left, clearance > fall * WreckVacuumStepSeconds
                ? WreckVacuumStepSeconds : WreckAirStepSeconds);
            var (dx1, dv1) = (velocity, WreckAcceleration(vessel, body, mass, position, velocity));
            var (dx2, dv2) = Derivative(dx1, dv1, 0.5 * step);
            var (dx3, dv3) = Derivative(dx2, dv2, 0.5 * step);
            var (dx4, dv4) = Derivative(dx3, dv3, step);
            position += (dx1 + (dx2 + dx3) * 2.0 + dx4) * (step / 6.0);
            velocity += (dv1 + (dv2 + dv3) * 2.0 + dv4) * (step / 6.0);
            double spin = vessel.AngularVelocity.Magnitude * step;
            if (spin > 0.0)
                vessel.Orientation = (Quaterniond.FromAxisAngle(vessel.AngularVelocity.Normalized, spin)
                    * vessel.Orientation).Normalize();
            left -= step;

            vessel.Position = body.Position + position - vessel.Orientation.Rotate(vessel.CenterOfMassOffsetLocal);
            vessel.Velocity = body.Velocity + velocity
                - vessel.AngularVelocity.Cross(vessel.Orientation.Rotate(vessel.CenterOfMassOffsetLocal));
            if (System.Math.Min(body.GetAltitude(vessel.Position), body.GetAltitude(vessel.CenterOfMass)) > 0.0) continue;

            vessel.CrashSimPosition = vessel.Position;
            AnchorToSurface(vessel, body, (vessel.Position - body.Position).Normalized, 0.5);
            return;

            (Vector3d, Vector3d) Derivative(Vector3d dx, Vector3d dv, double h) =>
                (velocity + dv * h, WreckAcceleration(vessel, body, mass, position + dx * h, velocity + dv * h));
        }
    }

    private static Vector3d WreckAcceleration(
        Vessel vessel, CelestialBody body, double mass, Vector3d position, Vector3d velocity)
    {
        var world = body.Position + position;
        var gravity = body.GetGravityAt(world);
        return mass > 0.0
            ? gravity + vessel.ComputeDragAt(world, body.Velocity + velocity, vessel.Orientation, body) / mass
            : gravity;
    }
}
