namespace Exosphere.Simulation.Acoustics;

using System;

/// <summary>Where the microphone is, which decides what can reach it.</summary>
public enum ListenerPlace
{
    /// <summary>Carried through the air beside the vehicle.</summary>
    Outside,
    /// <summary>Standing by the launch site.</summary>
    Ground,
    /// <summary>Fixed to the skin.</summary>
    Hull,
    /// <summary>Inside the pressurised cabin.</summary>
    Cabin,
}

/// <summary>
/// Mean-square pressures (Pa²) of everything a listener hears. Outside only air carries sound, so a vacuum
/// is silent. Aboard, the airframe also conducts the engines, and a cabin adds its own fans and pumps.
/// Sources and estimates are in data/provenance/launch_acoustics_2026.json.
/// </summary>
public readonly record struct Soundscape(double Engine, double Structure, double Airflow, double Plasma,
    double Ambience)
{
    /// <summary>Sound the cabin wall keeps out, dB.</summary>
    public const double HullLossDb = 38.0;
    /// <summary>Sound power level of the plume minus the level its engines shake into the hull, dB.</summary>
    public const double StructurePathLossDb = 106.0;
    /// <summary>Fans and pumps of a running cabin, dB.</summary>
    public const double MachineryDb = 65.0;
    /// <summary>Wind, sea and pad machinery beside a quiet pad, dB.</summary>
    public const double SiteAmbienceDb = 60.0;
    /// <summary>Roar of the hot gas around the vehicle once the fireball saturates, dB.</summary>
    public const double PlasmaRoarDb = 110.0;

    private const double SeaLevelDensityKgM3 = 1.225;
    private const double AmbienceHeightM = 100.0;

    public double Total => Engine + Structure + Airflow + Plasma + Ambience;

    /// <param name="roarPa2">Engine sound the air brings to the listener's place.</param>
    /// <param name="soundPowerW">Sound power of the engines that shake the airframe now.</param>
    /// <param name="plasmaFraction">Heat flux between the onset (0) and saturation (1) of the fireball.</param>
    public static Soundscape Hear(ListenerPlace place, double roarPa2, double soundPowerW,
        double dynamicPressurePa, double mach, double plasmaFraction, double listenerDensityKgM3,
        double listenerHeightM)
    {
        bool aboard = place is ListenerPlace.Hull or ListenerPlace.Cabin;
        double wall = place == ListenerPlace.Cabin ? Math.Pow(10.0, -HullLossDb / 10.0) : 1.0;
        double carried = place == ListenerPlace.Ground ? 0.0 : wall;
        double height = 1.0 + Math.Max(0.0, listenerHeightM) / AmbienceHeightM;
        return new Soundscape(
            roarPa2 * wall,
            aboard && soundPowerW > 0.0
                ? LaunchAcoustics.MeanSquarePa2(10.0 * Math.Log10(soundPowerW / 1e-12) - StructurePathLossDb) : 0.0,
            LaunchAcoustics.AirflowMeanSquarePa2(dynamicPressurePa, mach) * carried,
            plasmaFraction * LaunchAcoustics.MeanSquarePa2(PlasmaRoarDb) * carried,
            place == ListenerPlace.Cabin
                ? LaunchAcoustics.MeanSquarePa2(MachineryDb)
                : LaunchAcoustics.MeanSquarePa2(SiteAmbienceDb) / (height * height)
                    * Math.Min(1.0, listenerDensityKgM3 / SeaLevelDensityKgM3));
    }

    /// <summary>
    /// Share of the roar that catches up with a listener fixed to the vehicle. Flying away from its own
    /// sound at Mach M towards the listener, the wave travels 1/(1-M) times as far; from Mach 1 on it
    /// never arrives.
    /// </summary>
    public static double CaughtUpShare(double machTowardsListener) =>
        machTowardsListener < 1.0 ? (1.0 - machTowardsListener) * (1.0 - machTowardsListener) : 0.0;

    /// <summary>Amplitude in the mix of a unit-rms voice of the given mean square.</summary>
    public double Gain(double voicePa2) => LaunchAcoustics.PlaybackGain(voicePa2, Total);
}
