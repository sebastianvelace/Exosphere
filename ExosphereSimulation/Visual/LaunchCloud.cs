namespace Exosphere.Simulation.Visual;

/// <summary>
/// The cloud of steam, exhaust and dust a launch leaves round its pad. It stops being visible where the
/// air has thinned it to about the same mixture, so its volume follows the mass let out: the exhaust and
/// the deluge water that exhaust can boil. Shape and growth were set on the frames of Flight 14, whose
/// flow is the unit here. Presentation only: distances are metres from the foot of the mount.
/// </summary>
public static class LaunchCloud
{
    /// <summary>Flow behind the cloud of Flight 14: 33 Raptor 3 and the deluge of Starbase.</summary>
    public const double ReferenceFlowKgS = 51_250.0;
    /// <summary>Heat of the exhaust over the heat that turns water into steam, by mass.</summary>
    public const double WaterBoiledPerExhaustKg = 4.0;
    public const int LobeCount = 12;
    private const double OutflowMps = 33.6;

    /// <summary>Size of the cloud, in lengths of the one of Flight 14.</summary>
    public static double Scale(double exhaustKgS, double waterKgS) => System.Math.Cbrt(
        (exhaustKgS + System.Math.Min(waterKgS, WaterBoiledPerExhaustKg * exhaustKgS)) / ReferenceFlowKgS);

    /// <summary>One bank of the cloud: an ellipsoid standing on the ground.</summary>
    /// <param name="AlongM">Distance of its centre along the way the exhaust leaves the pad.</param>
    /// <param name="Fill">0 until the flow has reached it, 1 once full.</param>
    public readonly record struct Lobe(
        double AlongM, double AcrossM, double LengthM, double HeightM, double WidthM, double Fill);

    /// <summary>Two rows of six leave the mount in opposite directions, never as mirror images.</summary>
    public static Lobe LobeAt(int index, double scale, double ageSeconds)
    {
        int side = index < LobeCount / 2 ? -1 : 1, i = index % (LobeCount / 2);
        double phase = Phase(index);
        double along = scale * side * (39.2 + 25.2 * i + 11.2 * (phase - 0.5));
        double spread = 1.0 - System.Math.Exp(-System.Math.Max(0.0, ageSeconds) / 5.0);
        double grown = scale * (0.32 + 0.68 * spread);
        // The flow reaches the outer lobes over time; none appears far away on the first frame.
        double reached = System.Math.Clamp(
            0.5 * (ageSeconds - 0.35 * System.Math.Abs(along) / OutflowMps), 0.0, 1.0);
        return new Lobe(
            along * (0.2 + 0.8 * spread), scale * 67.2 * (phase - 0.5) * spread,
            grown * (95.2 + 33.6 * phase), grown * (44.8 + 16.8 * i), grown * (84.0 + 39.2 * phase),
            reached * reached * (3.0 - 2.0 * reached));
    }

    /// <summary>Spreads the lobes evenly without repeating a pattern.</summary>
    public static double Phase(int index)
    {
        double turns = index % (LobeCount / 2) * 0.618034 + (index < LobeCount / 2 ? 0.17 : 0.61);
        return turns - System.Math.Floor(turns);
    }
}
