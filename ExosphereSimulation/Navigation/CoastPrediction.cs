namespace Exosphere.Simulation.Navigation;

using Exosphere.Simulation.Environment;
using Exosphere.Simulation.Integrators;
using Exosphere.Simulation.Math;

/// <summary>
/// Where a coast from a given state really goes: the path the simulation itself will fly at any
/// warp, under the oblateness of the Earth and the pull of the Moon, the Sun and the planets. A
/// planner that aims with conics alone misses by that difference (some 1 600 km at the Moon for a
/// published Apollo 11 injection), so conics give the first guess and this closes the aim.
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
    /// First closest passage inside the sphere of influence of <paramref name="body"/> before
    /// <paramref name="until"/>, or null without one. On a path that hits the surface first the
    /// radius is that of the conic osculating at the contact, so an aim can be moved off it.
    /// </summary>
    public (double Time, double Radius)? NextPeriapsis(CelestialBody body, double until)
    {
        ArgumentNullException.ThrowIfNull(body);
        int index = _path.Field.IndexOf(body);
        return index < 0 ? null : _path.NextPeriapsis(index, until);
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
