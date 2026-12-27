namespace Exosphere.Simulation.Acoustics;

using System;

/// <summary>
/// How loud a rocket is and how much of it reaches a listener. The form is McInerny's, as the BYU launch
/// measurements use it: sound power is a small share of the plume's mechanical power, spread over a sphere
/// and weighted by a directivity lobe. Sound is carried as mean-square pressure (Pa²), so paths and voices
/// add. Every constant has its source in data/provenance/launch_acoustics_2026.json.
/// </summary>
public static class LaunchAcoustics
{
    /// <summary>Share of the plume's mechanical power radiated as sound (SLS, Artemis I).</summary>
    public const double DefaultAcousticEfficiency = 0.0033;
    /// <summary>Pressure ratio at a microphone on the ground, where the reflection nearly doubles it.</summary>
    public const double GroundPressureFactor = 1.9;
    /// <summary>Angle between the plume and the loudest direction, degrees.</summary>
    public const double PeakDirectivityAngleDeg = 64.0;

    /// <summary>Peak frequency of the roar times effective nozzle diameter over exhaust speed.</summary>
    public const double PeakStrouhal = 0.02;

    /// <summary>
    /// Corner (Hz) of a loud path per pascal of rms pressure: shocks stay steep where the sound is strong,
    /// because steepening puts back the highs the air takes.
    /// </summary>
    public const double ShockCornerHzPerPa = 12.0;
    /// <summary>Largest share of the steep part of the roar that comes as shocks.</summary>
    public const double MaximumShockShare = 0.6;
    /// <summary>Steepening number under which a plume does not crackle, and from which it crackles fully.</summary>
    public const double CrackleOnset = 0.02, CrackleSaturation = 0.09;

    /// <summary>
    /// Lowest frequency (Hz) that is played. A plume of Starship's size is loudest at 8 Hz, which is felt and
    /// not heard and which loudspeakers do not have; left in, it would only take the headroom of the rest.
    /// </summary>
    public const double AudibleFloorHz = 20.0;

    /// <summary>
    /// Peak frequency over the corner of the decay that shapes the roar. With a high pass at half that corner,
    /// one-third octaves f³/((f² + a²)(f² + a²/4)) have their maximum at 1.30 a.
    /// </summary>
    public const double PeakToDecayRatio = 1.30;

    private const double ReferencePa2 = 20e-6 * 20e-6;
    private const double SeaLevelDensityKgM3 = 1.225, SeaLevelSoundSpeedMps = 340.3;
    private const double LobeHalfWidthDeg = 19.0;
    private const double LobePeak = 3.11;
    private const double LobeFloor = 0.05;

    public static double LevelDb(double meanSquarePa2) =>
        meanSquarePa2 > 0.0 ? 10.0 * Math.Log10(meanSquarePa2 / ReferencePa2) : double.NegativeInfinity;

    public static double MeanSquarePa2(double levelDb) => ReferencePa2 * Math.Pow(10.0, levelDb / 10.0);

    /// <summary>Sound power (W) of a plume at sea level.</summary>
    public static double SoundPowerW(double thrustN, double exhaustSpeedMps,
        double efficiency = DefaultAcousticEfficiency) => efficiency * 0.5 * thrustN * exhaustSpeedMps;

    /// <summary>
    /// Directivity factor: 1 for a source that radiates equally in every direction. The lobe has its peak
    /// 64° from the plume and averages to one over the sphere.
    /// </summary>
    public static double Directivity(double cosineToPlume)
    {
        double angle = Math.Acos(Math.Clamp(cosineToPlume, -1.0, 1.0)) * 180.0 / Math.PI;
        double x = (angle - PeakDirectivityAngleDeg) / LobeHalfWidthDeg;
        return LobeFloor + LobePeak * Math.Exp(-Math.Log(2.0) * x * x);
    }

    /// <summary>
    /// Mean-square pressure at a distance from a source of the given power. Thinner air around the plume
    /// takes less power from the same flow, and thinner air at the listener carries less pressure; with
    /// no air at either end there is no sound.
    /// </summary>
    public static double ReceivedMeanSquarePa2(double powerW, double distanceM, double directivity,
        double sourceDensityKgM3, double listenerDensityKgM3, double soundSpeedMps)
    {
        double radiated = powerW * Math.Min(1.0, sourceDensityKgM3 / SeaLevelDensityKgM3);
        return radiated * directivity * listenerDensityKgM3 * soundSpeedMps
            / (4.0 * Math.PI * Math.Max(1.0, distanceM * distanceM));
    }

    /// <summary>
    /// Pressure fluctuations a turbulent boundary layer leaves on the skin under it, which is what a
    /// microphone carried through the air records: rms = 0.006 q / (1 + 0.14 M²).
    /// </summary>
    public static double AirflowMeanSquarePa2(double dynamicPressurePa, double mach)
    {
        double rms = 0.006 * dynamicPressurePa / (1.0 + 0.14 * mach * mach);
        return rms * rms;
    }

    /// <summary>Frequency (Hz) of the loudest one-third octave of the plume's noise.</summary>
    public static double PeakFrequencyHz(double exhaustSpeedMps, double effectiveDiameterM) =>
        effectiveDiameterM > 0.0 ? PeakStrouhal * exhaustSpeedMps / effectiveDiameterM : 0.0;

    /// <summary>
    /// Nozzle exit diameter (m) of an engine whose data give none, from its thrust: the sea-level engines of
    /// the catalogue have 0.9 to 1.4 mm per root newton.
    /// </summary>
    public static double TypicalExitDiameterM(double thrustN) => 1.1e-3 * Math.Sqrt(thrustN);

    /// <summary>Atmospheric absorption (dB/m) after ISO 9613-1 at 15 °C, 70 % humidity and one atmosphere.</summary>
    public static double AbsorptionDbPerM(double frequencyHz)
    {
        const double temperature = 288.15, reference = 293.15, triplePoint = 273.16, humidityPercent = 70.0;
        const double ratio = temperature / reference;
        double molar = humidityPercent * Math.Pow(10.0, 4.6151 - 6.8346 * Math.Pow(triplePoint / temperature, 1.261));
        double oxygen = 24.0 + 4.04e4 * molar * (0.02 + molar) / (0.391 + molar);
        double nitrogen = Math.Pow(ratio, -0.5)
            * (9.0 + 280.0 * molar * Math.Exp(-4.170 * (Math.Pow(ratio, -1.0 / 3.0) - 1.0)));
        double f2 = frequencyHz * frequencyHz;
        return 8.686 * f2 * (1.84e-11 * Math.Sqrt(ratio) + Math.Pow(ratio, -2.5)
            * (0.01275 * Math.Exp(-2239.1 / temperature) / (oxygen + f2 / oxygen)
                + 0.1068 * Math.Exp(-3352.0 / temperature) / (nitrogen + f2 / nitrogen)));
    }

    /// <summary>Frequency at which the air has taken 3 dB over the path: the corner of its low pass.</summary>
    public static double AbsorptionCornerHz(double distanceM)
    {
        double low = 1.0, high = 20_000.0;
        if (AbsorptionDbPerM(high) * distanceM <= 3.0) return high;
        for (int i = 0; i < 24; i++)
        {
            double middle = Math.Sqrt(low * high);
            if (AbsorptionDbPerM(middle) * distanceM > 3.0) high = middle;
            else low = middle;
        }
        return low;
    }

    /// <summary>
    /// Corner of everything the path takes. Weak sound loses its highs to the air; strong sound keeps them.
    /// </summary>
    public static double PathCornerHz(double distanceM, double rmsPa) =>
        Math.Max(AbsorptionCornerHz(distanceM), ShockCornerHzPerPa * rmsPa);

    /// <summary>Share of the roar's power left by a path with the given corner.</summary>
    public static double AbsorptionShare(double peakHz, double cornerHz) =>
        peakHz > 0.0 ? RoarPower(peakHz, cornerHz, 0.0) / RoarPower(peakHz, double.PositiveInfinity, 0.0) : 1.0;

    /// <summary>
    /// Power of the roar's spectrum between a second-order high pass at the floor and a second-order low pass
    /// at the corner, in units of 1/a². Its density f²/((f² + a²)(f² + a²/4)) falls 10 dB per decade in
    /// one-third octaves above the peak.
    /// </summary>
    public static double RoarPower(double peakHz, double cornerHz, double floorHz)
    {
        double a = peakHz / PeakToDecayRatio, sum = 0.0;
        // One point per third of an octave: exact to 0.01 dB for a curve this smooth.
        const double step = 0.23025850929940458;
        for (double f = 0.02 * a, top = Math.Max(1_000.0 * a, 50_000.0); f < top; f *= 1.2589254117941673)
        {
            double f2 = f * f, low = f / cornerHz, high = floorHz / f;
            sum += f * f2 / ((f2 + a * a) * (f2 + 0.25 * a * a))
                / ((1.0 + low * low * low * low) * (1.0 + high * high * high * high));
        }
        return sum * step * a;
    }

    /// <summary>
    /// Share of the steep part of the roar that comes as shocks. A loud wave steepens as it travels, in
    /// proportion to 2πf β p r/(ρc³) for each factor e of distance, with β = 1.2 in air. That number does not
    /// depend on the size of a plume, only on how fast and how dense it is.
    /// </summary>
    public static double ShockShare(double soundPowerW, double peakHz)
    {
        const double impedance = SeaLevelDensityKgM3 * SeaLevelSoundSpeedMps;
        double pressureTimesDistance = Math.Sqrt(soundPowerW * impedance / (4.0 * Math.PI));
        double steepening = 2.0 * Math.PI * peakHz * 1.2 * pressureTimesDistance
            / (impedance * SeaLevelSoundSpeedMps * SeaLevelSoundSpeedMps);
        double t = Math.Clamp((steepening - CrackleOnset) / (CrackleSaturation - CrackleOnset), 0.0, 1.0);
        return MaximumShockShare * t * t * (3.0 - 2.0 * t);
    }

    /// <summary>
    /// Mixing level (dB full scale, rms) of a sound of the given pressure level. A design choice, not
    /// physics: a launch spans more than 100 dB and a loudspeaker does not, so 10 dB of sound become 4.5 dB
    /// of signal. It only ever rises, and Starship leaving its pad plays near −14 dBFS from the chase camera.
    /// </summary>
    public static double PlaybackDbFs(double levelDb) => -11.0 + 0.45 * (levelDb - 150.0);

    /// <summary>
    /// Amplitude of a unit-rms voice in the mix. The curve acts on the whole sound, so a loud voice masks
    /// a quiet one as it does for a listener.
    /// </summary>
    public static double PlaybackGain(double voicePa2, double totalPa2) =>
        voicePa2 > 0.0 && totalPa2 > 0.0
            ? Math.Sqrt(voicePa2 / totalPa2) * Math.Pow(10.0, PlaybackDbFs(LevelDb(totalPa2)) / 20.0)
            : 0.0;
}
