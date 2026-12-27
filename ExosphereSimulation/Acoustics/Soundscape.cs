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
    public const double StructurePathLossDb = 110.0;
    /// <summary>
    /// The band of engine noise in a structure, Hz: flat between these two in the random vibration levels
    /// spacecraft hardware is tested to, falling outside them. Nothing brighter comes through a cabin wall.
    /// </summary>
    public const double StructurePeakHz = 80.0, StructureCornerHz = 500.0;
    /// <summary>
    /// Pressure a supersonic boundary layer radiates over the pressure it leaves on the skin. The rest is
    /// carried along by the eddies and stays with them.
    /// </summary>
    public const double RadiatedAirflowRatio = 0.15;
    /// <summary>Fans and pumps of a running cabin, dB.</summary>
    public const double MachineryDb = 65.0;
    /// <summary>Wind, sea and pad machinery beside a quiet pad, dB.</summary>
    public const double SiteAmbienceDb = 60.0;
    /// <summary>Roar of the hot gas around the vehicle once the fireball saturates, dB.</summary>
    public const double PlasmaRoarDb = 110.0;

    private const double SeaLevelDensityKgM3 = 1.225;
    private const double AmbienceHeightM = 100.0;

    public double Total => Engine + Structure + Airflow + Plasma + Ambience;

    /// <param name="roar">Engine sound the air brings to the listener's place.</param>
    /// <param name="soundPowerW">Sound power of the engines that shake the airframe now.</param>
    /// <param name="vehicleLengths">Distance of an outside listener, in lengths of the vehicle.</param>
    /// <param name="plasmaFraction">Heat flux between the onset (0) and saturation (1) of the fireball.</param>
    public static Soundscape Hear(ListenerPlace place, Roar roar, double soundPowerW,
        double dynamicPressurePa, double mach, double plasmaFraction, double listenerDensityKgM3,
        double listenerHeightM, double vehicleLengths = 0.0)
    {
        bool aboard = place is ListenerPlace.Hull or ListenerPlace.Cabin;
        double wall = place == ListenerPlace.Cabin ? Math.Pow(10.0, -HullLossDb / 10.0) : 1.0;
        // The flow makes its noise all along the skin, so it fades with distance beyond the vehicle's own size.
        double carried = place switch
        {
            ListenerPlace.Ground => 0.0,
            ListenerPlace.Outside => 1.0 / ((1.0 + vehicleLengths) * (1.0 + vehicleLengths)),
            _ => wall,
        };
        double height = 1.0 + Math.Max(0.0, listenerHeightM) / AmbienceHeightM;
        return new Soundscape(
            roar.AudiblePa2 * wall,
            aboard && soundPowerW > 0.0
                ? LaunchAcoustics.MeanSquarePa2(10.0 * Math.Log10(soundPowerW / 1e-12) - StructurePathLossDb) : 0.0,
            LaunchAcoustics.AirflowMeanSquarePa2(dynamicPressurePa, mach) * carried
                * (place == ListenerPlace.Outside ? RadiatedAirflowRatio * RadiatedAirflowRatio : 1.0),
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

    /// <summary>The roar as it reaches a listener fixed to the vehicle: what catches up, dulled by a cabin wall.</summary>
    public static Roar Aboard(Roar roar, ListenerPlace place, double machTowardsListener) => roar with
    {
        MeanSquarePa2 = roar.MeanSquarePa2 * CaughtUpShare(machTowardsListener),
        CornerHz = place == ListenerPlace.Cabin ? Math.Min(roar.CornerHz, StructureCornerHz) : roar.CornerHz,
    };

    /// <summary>Amplitude in the mix of a unit-rms voice of the given mean square.</summary>
    public double Gain(double voicePa2) => LaunchAcoustics.PlaybackGain(voicePa2, Total);
}
