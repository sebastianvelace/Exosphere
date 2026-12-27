namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Math;

/// <summary>
/// An independent reference for coasting flight: RK4 of a point mass with the acceleration that
/// off-rails flight integrates (every body's own gravity at the vessel, less their pull on the
/// reference body), read from the universe's public API with the bodies moved to every stage's
/// epoch. It shares no code with the on-rails propagator.
/// </summary>
internal static class CoastReference
{
    /// <summary>Acceleration (m/s²) relative to the dominant body, at that body-centred position.</summary>
    public static Vector3d Acceleration(Universe universe, CelestialBody reference, Vector3d position, double time)
    {
        universe.SetSimulationTime(time);
        var world = reference.Position + position;
        var sum = Vector3d.Zero;
        foreach (var body in universe.Bodies) sum += body.GetGravityAt(world);
        return sum - universe.GetReferenceFrameAcceleration(reference);
    }

    /// <summary>Time and radius of the first closest passage by a body, flown from an inertial state.</summary>
    public static (double Time, double Radius) Periapsis(Universe universe, string bodyId, Vector3d position,
        Vector3d velocity, double start, double end)
    {
        double passage = double.NaN, radius = double.NaN;
        bool approaching = false;
        Fly(universe, position, velocity, start, end, observe: (time, body, r, v) =>
        {
            if (body.Id != bodyId || !double.IsNaN(passage)) return;
            // The first step past the closest approach: the osculating conic is exact there.
            if (approaching && r.Dot(v) >= 0.0)
            {
                radius = OrbitalElements.FromStateVector(r, v, body.GM, body.Id, time).Periapsis;
                passage = time - r.Dot(v) / v.MagnitudeSquared;
            }
            approaching = r.Dot(v) < 0.0;
        });
        return (passage, radius);
    }

    /// <summary>
    /// Flies from an inertial state at <paramref name="start"/> to <paramref name="end"/>, changing
    /// reference body where the dominant body changes, with steps of at most
    /// <paramref name="fraction"/> of the shortest distance/speed. <paramref name="observe"/> sees
    /// every step as (time, reference, relative position, relative velocity).
    /// </summary>
    public static (Vector3d Position, Vector3d Velocity) Fly(Universe universe, Vector3d position, Vector3d velocity,
        double start, double end, double fraction = 0.004,
        Action<double, CelestialBody, Vector3d, Vector3d>? observe = null)
    {
        universe.SetSimulationTime(start);
        var reference = universe.GetDominantBody(position);
        var r = position - reference.Position;
        var v = velocity - reference.Velocity;
        double t = start;
        observe?.Invoke(t, reference, r, v);
        while (t < end)
        {
            var world = reference.Position + r;
            double step = end - t;
            foreach (var body in universe.Bodies)
            {
                var separation = (world - body.Position).Magnitude;
                var speed = (v + reference.Velocity - body.Velocity).Magnitude;
                step = Math.Min(step, fraction * separation / speed);
            }
            double h = step;
            var k1 = Acceleration(universe, reference, r, t);
            var k2 = Acceleration(universe, reference, r + v * (h / 2), t + h / 2);
            var k3 = Acceleration(universe, reference, r + v * (h / 2) + k1 * (h * h / 4), t + h / 2);
            var k4 = Acceleration(universe, reference, r + v * h + k2 * (h * h / 2), t + h);
            r += v * h + (k1 + k2 + k3) * (h * h / 6);
            v += (k1 + (k2 + k3) * 2 + k4) * (h / 6);
            t = step >= end - t ? end : t + step;
            universe.SetSimulationTime(t);
            var dominant = universe.GetDominantBody(reference.Position + r);
            if (!ReferenceEquals(dominant, reference))
            {
                r += reference.Position - dominant.Position;
                v += reference.Velocity - dominant.Velocity;
                reference = dominant;
            }
            observe?.Invoke(t, reference, r, v);
        }
        return (reference.Position + r, reference.Velocity + v);
    }
}
