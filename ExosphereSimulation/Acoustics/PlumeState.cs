namespace Exosphere.Simulation.Acoustics;

using System;
using Exosphere.Simulation.Math;

/// <summary>The sound source a firing stage makes at one instant.</summary>
/// <param name="Position">Loudest part of the plume, not the nozzles.</param>
/// <param name="Downstream">Unit vector along the exhaust.</param>
/// <param name="Deflection">1 while the ground turns the whole plume aside, 0 once it flows free.</param>
public readonly record struct PlumeState(double Time, Vector3d Position, Vector3d Velocity, Vector3d Downstream,
    double Deflection, double DensityKgM3, EngineExhaust Exhaust)
{
    /// <summary>Distance from the nozzles to the loudest part of a free plume, in effective diameters.</summary>
    public const double SourceRegionDiameters = 17.0;

    /// <summary>
    /// The source of a stage with its nozzles at the given place. A plume that reaches the ground first
    /// radiates from there, and in every direction, which is why a cabin is loudest until the vehicle has
    /// climbed about the height of its tower.
    /// </summary>
    public static PlumeState At(double time, Vector3d nozzles, Vector3d velocity, Vector3d downstream,
        double heightM, double densityKgM3, EngineExhaust exhaust)
    {
        double region = SourceRegionDiameters * exhaust.EffectiveDiameterM;
        double reach = System.Math.Clamp(heightM, 0.0, region);
        return new PlumeState(time, nozzles + downstream * reach, velocity, downstream,
            region > 0.0 ? 1.0 - reach / region : 0.0, densityKgM3, exhaust);
    }

    /// <summary>The roar for a listener who hears this instant.</summary>
    public Roar HeardAt(Vector3d listener, double listenerDensityKgM3, double soundSpeedMps,
        bool microphoneOnGround = false)
    {
        if (Exhaust.SoundPowerW <= 0.0) return default;
        var path = listener - Position;
        double distance = path.Magnitude;
        double lobe = LaunchAcoustics.Directivity(distance > 0.0 ? path.Dot(Downstream) / distance : 0.0);
        double reflection = microphoneOnGround
            ? LaunchAcoustics.GroundPressureFactor * LaunchAcoustics.GroundPressureFactor
            : 1.0 + Deflection;
        double meanSquare = reflection * LaunchAcoustics.ReceivedMeanSquarePa2(Exhaust.SoundPowerW, distance,
            lobe + (1.0 - lobe) * Deflection, DensityKgM3, listenerDensityKgM3, soundSpeedMps);
        double peak = LaunchAcoustics.PeakFrequencyHz(Exhaust.ExhaustSpeedMps, Exhaust.EffectiveDiameterM);
        double corner = LaunchAcoustics.PathCornerHz(distance, System.Math.Sqrt(meanSquare));
        return new Roar(meanSquare * LaunchAcoustics.AbsorptionShare(peak, corner), peak, corner,
            LaunchAcoustics.ShockShare(Exhaust.SoundPowerW, peak));
    }
}

/// <summary>Engine noise at a listener.</summary>
/// <param name="MeanSquarePa2">Mean-square pressure, after what the air took.</param>
/// <param name="PeakHz">Loudest one-third octave.</param>
/// <param name="CornerHz">Frequency at which the path has taken 3 dB.</param>
/// <param name="ShockShare">Share of the steep part of the waveform that is shocks.</param>
public readonly record struct Roar(double MeanSquarePa2, double PeakHz, double CornerHz, double ShockShare)
{
    /// <summary>Mean-square pressure of the part that is played (<see cref="LaunchAcoustics.AudibleFloorHz"/>).</summary>
    public double AudiblePa2 => PeakHz > 0.0
        ? MeanSquarePa2 * LaunchAcoustics.RoarPower(PeakHz, CornerHz, LaunchAcoustics.AudibleFloorHz)
            / LaunchAcoustics.RoarPower(PeakHz, CornerHz, 0.0)
        : 0.0;
}
