namespace Exosphere.Simulation.Navigation;

using Exosphere.Simulation.Environment;
using Exosphere.Simulation.Integrators;
using Exosphere.Simulation.Math;

/// <summary>
/// Where a coast from a given state really goes: the path the simulation itself flies at any
/// warp, under the oblateness of the Earth and the pull of the Moon, the Sun and the planets.
/// Conics give a planner its first guess; this closes the aim, which they miss by some
/// 1 600 km at the Moon for the published Apollo 11 injection.
/// </summary>
public sealed class CoastPrediction
{
    private readonly CoastTrajectory _path;

    private CoastPrediction(CoastTrajectory path) => _path = path;

    /// <param name="body">Body the state is relative to; its universe supplies the forces. A body
    /// outside any universe attracts alone.</param>
    /// <param name="position">Body-relative position of the centre of mass at <paramref name="epoch"/> (m).</param>
    /// <param name="velocity">Body-relative velocity (m/s).</param>
    public static CoastPrediction From(CelestialBody body, Vector3d position, Vector3d velocity, double epoch)
    {
        ArgumentNullException.ThrowIfNull(body);
        var field = body.CoastFieldSource?.Invoke() ?? new CoastField([body], new KeplerEphemeris());
        return new CoastPrediction(new CoastTrajectory(field, field.IndexOf(body), position, velocity, epoch));
    }

    /// <summary>
    /// First closest passage inside the sphere of influence of <paramref name="body"/>, or null when
    /// no approach begins before <paramref name="until"/>. A path that hits the surface first answers
    /// with the state of the contact, so an aim can still be moved off it.
    /// </summary>
    public CoastPassage? NextPeriapsis(CelestialBody body, double until)
    {
        ArgumentNullException.ThrowIfNull(body);
        int index = _path.Field.IndexOf(body);
        if (index < 0 || _path.NextPeriapsis(index, until) is not { } passage) return null;
        var (_, position, velocity) = _path.StateAt(passage.Time);
        return new CoastPassage(passage.Time, passage.SphereEntry, position, velocity, body.GM);
    }

    /// <summary>
    /// Smallest distance to <paramref name="body"/> until <paramref name="until"/> and its epoch,
    /// wherever the path is; for a path that never enters its sphere of influence.
    /// </summary>
    public (double Time, double Distance) ClosestApproach(CelestialBody body, double until)
    {
        const int samples = 512;
        double start = _path.Start, step = (until - start) / samples;
        double Distance(double time) => RelativeTo(body, time).Position.Magnitude;
        int nearest = 0;
        double best = double.PositiveInfinity;
        for (int i = 0; i <= samples; i++)
        {
            double distance = Distance(start + step * i);
            if (distance < best) (nearest, best) = (i, distance);
        }
        double lower = start + step * System.Math.Max(0, nearest - 1);
        double upper = start + step * System.Math.Min(samples, nearest + 1);
        while (upper - lower > 1.0)
        {
            double third = (upper - lower) / 3.0;
            if (Distance(lower + third) < Distance(upper - third)) upper -= third; else lower += third;
        }
        double time = 0.5 * (lower + upper);
        return (time, Distance(time));
    }

    /// <summary>
    /// State relative to <paramref name="body"/> at <paramref name="time"/>, or at the surface contact
    /// if the path ends there first.
    /// </summary>
    public (Vector3d Position, Vector3d Velocity) RelativeTo(CelestialBody body, double time)
    {
        ArgumentNullException.ThrowIfNull(body);
        _path.ExtendTo(time);
        time = System.Math.Min(time, _path.Impact);
        var (reference, position, velocity) = _path.StateAt(time);
        int index = _path.Field.IndexOf(body);
        if (index == reference) return (position, velocity);
        var (from, fromVelocity) = _path.Field.StateAt(reference, time);
        var (to, toVelocity) = _path.Field.StateAt(index, time);
        return (position + from - to, velocity + fromVelocity - toVelocity);
    }
}

/// <summary>Closest passage of a coast by a body, from the state it has there.</summary>
/// <param name="Time">Epoch of the periapsis, or of the surface contact before it (s).</param>
/// <param name="SphereEntry">Epoch at which the path entered the body's sphere of influence, or its start (s).</param>
/// <param name="Position">Body-relative position at <paramref name="Time"/> (m).</param>
/// <param name="Velocity">Body-relative velocity at <paramref name="Time"/> (m/s).</param>
/// <param name="Gm">Gravitational parameter of the body (m³/s²).</param>
public readonly record struct CoastPassage(
    double Time, double SphereEntry, Vector3d Position, Vector3d Velocity, double Gm)
{
    /// <summary>Periapsis distance from the body centre (m), below the surface after a contact.</summary>
    public double Radius => OrbitalElements.FromStateVector(Position, Velocity, Gm, "", Time).Periapsis;

    /// <summary>Hyperbolic excess speed (m/s); zero when the passage is bound to the body.</summary>
    public double ExcessSpeed =>
        System.Math.Sqrt(System.Math.Max(0.0, Velocity.MagnitudeSquared - 2.0 * Gm / Position.Magnitude));

    /// <summary>
    /// Where the approach asymptote pierces the B-plane: the miss vector the path would have without
    /// the body's own attraction (m), which follows an aim point one to one where the periapsis does
    /// not. <c>InPlane</c> lies in the plane of <paramref name="normal"/> and is positive when the
    /// passage turns about it, negative when it turns the other way; <c>OutOfPlane</c> is across it.
    /// </summary>
    public (double InPlane, double OutOfPlane) MissVector(Vector3d normal)
    {
        var miss = Asymptote.Cross(Position.Cross(Velocity)) / ExcessSpeed;
        var (inPlane, outOfPlane) = MissAxes(normal);
        return (miss.Dot(inPlane), miss.Dot(outOfPlane));
    }

    /// <summary>Directions of the two parts of <see cref="MissVector"/>.</summary>
    public (Vector3d InPlane, Vector3d OutOfPlane) MissAxes(Vector3d normal)
    {
        var incoming = Asymptote;
        var inPlane = incoming.Cross(normal).Normalized;
        return (inPlane, incoming.Cross(inPlane));
    }

    /// <summary>Direction of flight of the approach, far from the body.</summary>
    private Vector3d Asymptote
    {
        get
        {
            var angularMomentum = Position.Cross(Velocity);
            var eccentricity = Velocity.Cross(angularMomentum) / Gm - Position.Normalized;
            double e = eccentricity.Magnitude;
            var axis = eccentricity / e;
            return axis / e + angularMomentum.Normalized.Cross(axis) * System.Math.Sqrt(1.0 - 1.0 / (e * e));
        }
    }

    /// <summary>Impact parameter (m) that gives a periapsis radius at this passage's excess speed.</summary>
    public double ImpactParameterFor(double periapsisRadius)
    {
        double excess = ExcessSpeed;
        return System.Math.Sqrt(periapsisRadius * (periapsisRadius + 2.0 * Gm / (excess * excess)));
    }

    /// <summary>√ of the periapsis radius, signed like the passage about <paramref name="normal"/>.</summary>
    public double SignedRootRadius(Vector3d normal) =>
        System.Math.Sqrt(Radius) * (Position.Cross(Velocity).Dot(normal) < 0.0 ? -1.0 : 1.0);
}
