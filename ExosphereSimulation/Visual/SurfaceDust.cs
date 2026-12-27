namespace Exosphere.Simulation.Visual;

/// <summary>
/// Dust that an engine blows off an airless ground: how dense the sheet is and how far out the ground
/// erodes. Presentation only: the engine digs no crater and the grains push nothing.
/// The table is what the Apollo 12 cockpit film showed (Lane and Metzger, arXiv 1503.00154, table 2).
/// </summary>
public static class SurfaceDust
{
    /// <summary>Weight of the Apollo 12 lunar module at touchdown (7513 kg), its thrust in the table.</summary>
    public const double ReferenceThrustN = 12_204.0;
    /// <summary>The film shows no dust above this height.</summary>
    public const double OnsetHeightM = 40.0;
    /// <summary>Top of the sheet above the horizontal: the angle the film was measured with.</summary>
    public const double SheetAngleDeg = 3.0;
    /// <summary>Slowest grains. Surveyor 3, 180 m from the same landing, was struck by faster ones.</summary>
    public const double GrainSpeedMps = 100.0;

    // Nozzle height (m), second moment of the grain sizes (1/m) and radius of the eroding ground (m).
    private static readonly (double HeightM, double Moment, double RadiusM)[] Film =
    [
        (1.83, 8.91, 5.0), (5.49, 4.58, 7.0), (9.45, 2.55, 12.0), (12.8, 1.40, 17.0), (14.0, 1.12, 20.0),
        (15.2, 0.891, 28.0), (19.2, 0.637, 25.0), (21.3, 0.297, 43.5), (24.4, 0.206, 54.0),
        (29.3, 0.211, 54.0), (36.6, 0.171, 68.0),
    ];

    /// <summary>
    /// Light lost per metre of dust over the eroding ground, and the radius of that ground. The pressure
    /// of a plume in a vacuum goes with its thrust over the square of the distance, so another engine
    /// raises at a proportionally greater height what the lunar module raised at the height in the table.
    /// </summary>
    public static (double ExtinctionPerM, double RadiusM) Evaluate(double thrustN, double nozzleHeightM, double cosineToGround)
    {
        if (!(thrustN > 0.0) || !(cosineToGround > 0.0) || !double.IsFinite(nozzleHeightM)) return (0.0, 0.0);
        double height = System.Math.Max(nozzleHeightM, 0.1);
        double equivalent = height / (cosineToGround * cosineToGround) * System.Math.Sqrt(ReferenceThrustN / thrustN);
        if (equivalent >= OnsetHeightM) return (0.0, 0.0);

        int next = System.Array.FindIndex(Film, row => row.HeightM > equivalent);
        var (moment, radius) = (Film[^1].Moment, Film[^1].RadiusM);
        if (next == 0) (moment, radius) = (Film[0].Moment, Film[0].RadiusM);
        else if (next > 0)
        {
            var (low, high) = (Film[next - 1], Film[next]);
            double t = (equivalent - low.HeightM) / (high.HeightM - low.HeightM);
            moment = low.Moment * System.Math.Pow(high.Moment / low.Moment, t);
            radius = low.RadiusM + (high.RadiusM - low.RadiusM) * t;
        }
        else moment *= (OnsetHeightM - equivalent) / (OnsetHeightM - Film[^1].HeightM);

        // Grains much larger than the wavelength take twice their cross-section out of the light.
        return (System.Math.PI / 2.0 * moment, radius * height / equivalent);
    }
}
