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

    /// <summary>Mean-square pressure (Pa²) of the roar for a listener who hears this instant.</summary>
    public double MeanSquarePa2At(Vector3d listener, double listenerDensityKgM3, double soundSpeedMps,
        bool microphoneOnGround = false)
    {
        var path = listener - Position;
        double distance = path.Magnitude;
        double lobe = LaunchAcoustics.Directivity(distance > 0.0 ? path.Dot(Downstream) / distance : 0.0);
        double reflection = microphoneOnGround
            ? LaunchAcoustics.GroundPressureFactor * LaunchAcoustics.GroundPressureFactor
            : 1.0 + Deflection;
        return reflection * LaunchAcoustics.ReceivedMeanSquarePa2(Exhaust.SoundPowerW, distance,
                lobe + (1.0 - lobe) * Deflection, DensityKgM3, listenerDensityKgM3, soundSpeedMps)
            * LaunchAcoustics.AbsorptionShare(
                LaunchAcoustics.PeakFrequencyHz(Exhaust.ExhaustSpeedMps, Exhaust.EffectiveDiameterM),
                LaunchAcoustics.AbsorptionCornerHz(distance));
    }
}
