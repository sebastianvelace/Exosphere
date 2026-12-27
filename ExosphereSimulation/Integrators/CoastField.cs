namespace Exosphere.Simulation.Integrators;

using Exosphere.Simulation.Environment;
using Exosphere.Simulation.Math;

/// <summary>
/// The gravity a coasting vessel feels relative to a reference body, at any epoch and without
/// moving the live bodies. It is the sum off-rails flight integrates
/// (<see cref="Universe.GetReferenceFrameAcceleration"/>): the reference body's own field, plus
/// every other body's field at the vessel less its pull on the reference centre. A coast
/// integrated with it is the same trajectory at every time warp.
/// </summary>
internal sealed class CoastField
{
    private readonly CelestialBody[] _bodies;
    private readonly IGravityField[] _gravity;
    private readonly IBodyOrientation[] _orientation;
    private readonly IEphemerisProvider _ephemeris;
    private readonly Func<string, CelestialBody?> _resolve;

    /// <summary>
    /// Every body at one instant, positioned relative to the reference body. The bodies are
    /// detached copies: a gravity field reads the position, the epoch and (cached) the dated
    /// frame from the body it is given.
    /// </summary>
    internal sealed class Epoch
    {
        internal readonly CelestialBody[] Bodies;
        internal readonly Vector3d[] Velocity;
        internal readonly Vector3d[] PullOnReference;
        internal int Reference;

        internal Epoch(CelestialBody[] sources)
        {
            Bodies = Array.ConvertAll(sources, body => body.DetachedCopy());
            Velocity = new Vector3d[sources.Length];
            PullOnReference = new Vector3d[sources.Length];
        }
    }

    internal CoastField(IReadOnlyList<CelestialBody> bodies, IEphemerisProvider ephemeris)
    {
        _bodies = bodies.ToArray();
        _gravity = Array.ConvertAll(_bodies, body => body.Gravity);
        _orientation = Array.ConvertAll(_bodies, body => body.Orientation);
        _ephemeris = ephemeris;
        var byId = new Dictionary<string, CelestialBody>(StringComparer.Ordinal);
        foreach (var body in _bodies) byId[body.Id] = body;
        _resolve = id => byId.GetValueOrDefault(id);
    }

    /// <summary>False once a body, a gravity field, an orientation or the ephemeris was replaced.</summary>
    internal bool Describes(IReadOnlyList<CelestialBody> bodies, IEphemerisProvider ephemeris)
    {
        if (!ReferenceEquals(ephemeris, _ephemeris) || bodies.Count != _bodies.Length) return false;
        for (int i = 0; i < _bodies.Length; i++)
            if (!ReferenceEquals(bodies[i], _bodies[i]) || !ReferenceEquals(bodies[i].Gravity, _gravity[i])
                || !ReferenceEquals(bodies[i].Orientation, _orientation[i]))
                return false;
        return true;
    }

    internal int BodyCount => _bodies.Length;

    internal CelestialBody Body(int index) => _bodies[index];

    internal int IndexOf(CelestialBody body) => Array.IndexOf(_bodies, body);

    internal Epoch NewEpoch() => new(_bodies);

    internal (Vector3d Position, Vector3d Velocity) StateAt(int body, double time) =>
        _ephemeris.StateAt(_bodies[body], time, _resolve);

    /// <summary>Moves <paramref name="epoch"/> to an instant, relative to <paramref name="reference"/>.</summary>
    internal void Sample(Epoch epoch, int reference, double time)
    {
        epoch.Reference = reference;
        var (origin, originVelocity) = StateAt(reference, time);
        for (int i = 0; i < _bodies.Length; i++)
        {
            var body = epoch.Bodies[i];
            body.StateTime = time;
            if (i == reference)
            {
                body.Position = epoch.Velocity[i] = Vector3d.Zero;
                continue;
            }
            var (position, velocity) = StateAt(i, time);
            body.Position = position - origin;
            epoch.Velocity[i] = velocity - originVelocity;
            epoch.PullOnReference[i] = body.GetGravityAt(Vector3d.Zero);
        }
    }

    /// <summary>Acceleration (m/s²) relative to the reference centre at a reference-centred position.</summary>
    internal Vector3d Acceleration(Epoch epoch, Vector3d position)
    {
        var acceleration = epoch.Bodies[epoch.Reference].GetGravityAt(position);
        for (int i = 0; i < epoch.Bodies.Length; i++)
            if (i != epoch.Reference)
                acceleration += epoch.Bodies[i].GetGravityAt(position) - epoch.PullOnReference[i];
        return acceleration;
    }

    /// <summary>
    /// Index of the body whose sphere of influence holds a reference-centred position, by the
    /// rule of <see cref="Universe.GetDominantBody"/>: the smallest that contains it, else the
    /// heaviest body.
    /// </summary>
    internal int Dominant(Epoch epoch, Vector3d position)
    {
        int best = -1;
        for (int i = 0; i < _bodies.Length; i++)
            if ((position - epoch.Bodies[i].Position).Magnitude < _bodies[i].SphereOfInfluence
                && (best < 0 || _bodies[i].SphereOfInfluence < _bodies[best].SphereOfInfluence))
                best = i;
        if (best >= 0) return best;
        best = 0;
        for (int i = 1; i < _bodies.Length; i++)
            if (_bodies[i].Mass > _bodies[best].Mass)
                best = i;
        return best;
    }
}
