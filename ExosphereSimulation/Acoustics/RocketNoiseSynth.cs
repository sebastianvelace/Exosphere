namespace Exosphere.Simulation.Acoustics;

using System;

/// <summary>
/// The waveform of rocket noise. Above its peak the sound of a plume falls 10 dB per decade in one-third
/// octaves, which is the spectrum of sudden pressure rises that decay slowly, so both halves of the roar run
/// through one decay: turbulence, which has no preferred sign, and shocks, which only ever rise. The shocks
/// are what is heard as crackle. The air then takes the highs with a second-order low pass.
/// </summary>
public sealed class RocketNoiseSynth
{
    /// <summary>Shocks in one period of the peak frequency.</summary>
    public const double ShocksPerPeakPeriod = 10.0;

    private readonly double _sampleRate, _floorHz;
    private readonly Biquad _floor;
    private NoiseSource _noise;

    // Set by Tune.
    private float _decay, _highPass, _turbulence, _shock, _meanWait;
    private Biquad _path;

    // Filter memories, kept between buffers so they join without clicks.
    private float _pressure, _slow, _path1, _path2, _floor1, _floor2, _wait, _gain;

    /// <param name="floorHz">Lowest frequency to play, 0 for all of it.</param>
    public RocketNoiseSynth(double sampleRate, uint seed, double floorHz = 0.0)
    {
        _sampleRate = sampleRate;
        _floorHz = floorHz;
        _floor = Biquad.HighPass(floorHz / sampleRate);
        _noise = new NoiseSource(seed);
        Tune(50.0, sampleRate, 0.0);
    }

    /// <param name="peakHz">Loudest one-third octave.</param>
    /// <param name="cornerHz">Frequency at which the path to the listener has taken 3 dB.</param>
    /// <param name="shockShare">Share of the steep part of the waveform that is shocks, 0 to 1.</param>
    public void Tune(double peakHz, double cornerHz, double shockShare)
    {
        peakHz = Math.Clamp(peakHz, 1.0, 0.1 * _sampleRate);
        double angular = 2.0 * Math.PI * peakHz / LaunchAcoustics.PeakToDecayRatio / _sampleRate;
        _decay = (float)(1.0 - Math.Exp(-angular));
        _highPass = (float)(1.0 - Math.Exp(-0.5 * angular));

        // White steps of this power leave the filters with unit rms: with nothing taken, the decay sums them to
        // step / (2 angular), and the filters keep their part of π/2.
        double stepPower = Math.PI * angular / LaunchAcoustics.RoarPower(peakHz, cornerHz, _floorHz);
        double shocksPerSample = ShocksPerPeakPeriod * peakHz / _sampleRate;
        _turbulence = (float)Math.Sqrt(3.0 * (1.0 - shockShare) * stepPower);       // uniform noise: power 1/3
        _shock = (float)Math.Sqrt(shockShare * stepPower / (2.0 * shocksPerSample)); // exponential sizes: power 2
        _meanWait = (float)(1.0 / shocksPerSample);
        _path = Biquad.LowPass(cornerHz / _sampleRate);
    }

    /// <summary>Writes the next samples at the given rms, gliding from the level of the last buffer.</summary>
    public void Fill(Span<float> samples, float rms)
    {
        if (samples.IsEmpty) return;
        if (rms == 0f && _gain == 0f)
        {
            samples.Clear();
            return;
        }
        float gain = _gain, glide = (rms - gain) / samples.Length;
        for (int i = 0; i < samples.Length; i++)
        {
            float step = _turbulence * _noise.Next();
            if (--_wait <= 0f)
            {
                step += _shock * _noise.NextExponential();
                _wait += _meanWait * _noise.NextExponential();
            }
            _pressure += step - _decay * _pressure;
            _slow += _highPass * (_pressure - _slow);

            float x = _path.Run(_pressure - _slow, ref _path1, ref _path2);
            x = _floor.Run(x, ref _floor1, ref _floor2);

            gain += glide;
            samples[i] = x * gain;
        }
        _gain = rms;
    }

    /// <summary>Second-order Butterworth filter in transposed form.</summary>
    private readonly record struct Biquad(float B0, float B1, float B2, float A1, float A2)
    {
        private static readonly Biquad Open = new(1f, 0f, 0f, 0f, 0f);

        /// <param name="corner">Corner over sample rate. Above 0.45 there is nothing left to take.</param>
        public static Biquad LowPass(double corner)
        {
            if (corner >= 0.45) return Open;
            double k = Math.Tan(Math.PI * corner), norm = Norm(k);
            return With(k, norm, k * k * norm, 2.0 * k * k * norm);
        }

        public static Biquad HighPass(double corner)
        {
            if (corner <= 0.0) return Open;
            double k = Math.Tan(Math.PI * corner), norm = Norm(k);
            return With(k, norm, norm, -2.0 * norm);
        }

        private static double Norm(double k) => 1.0 / (1.0 + Math.Sqrt(2.0) * k + k * k);

        private static Biquad With(double k, double norm, double outer, double middle) =>
            new((float)outer, (float)middle, (float)outer, (float)(2.0 * (k * k - 1.0) * norm),
                (float)((1.0 - Math.Sqrt(2.0) * k + k * k) * norm));

        public float Run(float x, ref float z1, ref float z2)
        {
            float y = B0 * x + z1;
            z1 = B1 * x - A1 * y + z2;
            z2 = B2 * x - A2 * y;
            return y;
        }
    }
}
