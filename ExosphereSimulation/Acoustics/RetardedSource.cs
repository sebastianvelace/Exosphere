namespace Exosphere.Simulation.Acoustics;

using System;
using Exosphere.Simulation.Math;

/// <summary>
/// What a listener who stands still hears of a moving plume: every sound left it earlier, from where it was
/// then, so ignition arrives late, the roar outlasts the cutoff and a vehicle that flies away sounds lower.
/// Positions and velocities are in a frame where air and listener are at rest, the rotating one of the body.
/// </summary>
public sealed class RetardedSource
{
    // The ground camera follows a vehicle to 60 km, about 200 s of sound at 20 samples per second.
    private const int Capacity = 4096;

    private readonly Emission[] _history = new Emission[Capacity];
    private int _newest = -1, _count;

    private readonly record struct Emission(PlumeState State, double SoundSpeedMps, double SecondsPerMetre);

    public void Clear() => _count = 0;

    /// <summary>
    /// Stores the plume of this instant. Time running backwards means another flight, and drops the past.
    /// </summary>
    /// <param name="soundSpeedMps">Speed of sound at the plume.</param>
    /// <param name="secondsPerMetre">Mean travel time from the plume to the ground
    /// (<see cref="SecondsPerMetre"/>).</param>
    public void Record(in PlumeState state, double soundSpeedMps, double secondsPerMetre)
    {
        if (_count > 0)
        {
            double last = _history[_newest].State.Time;
            if (state.Time == last) return;
            if (state.Time < last) Clear();
        }
        _newest = (_newest + 1) % Capacity;
        _history[_newest] = new Emission(state, soundSpeedMps, secondsPerMetre);
        _count = System.Math.Min(_count + 1, Capacity);
    }

    /// <summary>
    /// The plume as it was when the sound that arrives now left it: t = tₑ + r(tₑ)/c. False while nothing has
    /// arrived. A source that approaches faster than sound is heard from its latest arrival.
    /// </summary>
    /// <param name="doppler">Heard frequency over emitted frequency, 1/(1 + M) for a receding source.</param>
    public bool TryHear(double now, Vector3d listener, out PlumeState heard, out double doppler)
    {
        for (int i = 0; i < _count; i++)
        {
            ref readonly var emission = ref _history[(_newest - i + Capacity) % Capacity];
            var path = emission.State.Position - listener;
            double distance = path.Magnitude;
            if (emission.State.Time + distance * emission.SecondsPerMetre > now) continue;
            heard = emission.State;
            double recedingMach = distance > 0.0 && emission.SoundSpeedMps > 0.0
                ? heard.Velocity.Dot(path) / (distance * emission.SoundSpeedMps) : 0.0;
            // At Mach 1 towards the listener the whole flight arrives at once; two octaves are the limit here.
            doppler = 1.0 / System.Math.Max(0.25, 1.0 + recedingMach);
            return true;
        }
        heard = default;
        doppler = 1.0;
        return false;
    }

    /// <summary>Mean slowness of sound (s/m) between the ground and a height, from the air's temperature.</summary>
    public static double SecondsPerMetre(CelestialBody body, Vector3d position, double heightM)
    {
        if (body.Atmosphere is not { } atmosphere) return 0.0;
        double top = System.Math.Clamp(heightM, 0.0, atmosphere.MaxAltitude);
        double Slowness(double height) =>
            1.0 / System.Math.Sqrt(atmosphere.SoundSpeedConstant * body.AtmosphericTemperatureAt(position, height));
        // Simpson over eight layers.
        const int layers = 8;
        double sum = Slowness(0.0) + Slowness(top);
        for (int i = 1; i < layers; i++) sum += (i % 2 == 1 ? 4.0 : 2.0) * Slowness(top * i / layers);
        return sum / (3.0 * layers);
    }
}
