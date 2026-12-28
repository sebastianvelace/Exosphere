namespace Exosphere.Simulation.Visual;

using Exosphere.Simulation.Propulsion;

/// <summary>
/// What the exhaust of an engine looks like: how big the flame is and how much light it stops, from the
/// propellants, the nozzle and the air around it. Sizes come from the nozzle and the expanded jet
/// (<see cref="ExhaustJet"/>); the propellant sets the rest. Presentation only.
/// </summary>
public static class ExhaustFlame
{
    /// <summary>Air pressure at 28 km, up to where the S-IC flame stayed highly luminous (Boeing D5-15796-1).</summary>
    public const double FullGlowPa = 1_616.0;
    /// <summary>Air pressure at 40 km, where the same plume had turned grey and nearly invisible.</summary>
    public const double NoGlowPa = 287.0;
    /// <summary>Visible plume without air, in nozzle exit diameters.</summary>
    public const double VacuumLengthPerDiameter = 12.0;
    /// <summary>Slope of the plume edge at the nozzle in dense air and in vacuum.</summary>
    public const double AirSlope = 0.25, VacuumSlope = 0.45;
    /// <summary>Chamber pressure drawn for an engine whose own is not published (Pa).</summary>
    public const double TypicalChamberPa = 5.0e6;

    /// <summary>How one pair of propellants burns in air.</summary>
    /// <param name="LengthPerDiameter">Flame length in diameters of one nozzle with the exit area of all.</param>
    /// <param name="WidthPerDiameter">Widest flame in the same unit.</param>
    /// <param name="Opacity">Share of the light behind it that the middle of the flame stops, in dense air.</param>
    /// <param name="VacuumOpacity">The same at the nozzle exit without air.</param>
    /// <param name="DiamondContrast">How clearly the shock cells show through the flame, 0 to 1.</param>
    public sealed record Propellant(string Id, double LengthPerDiameter, double WidthPerDiameter,
        double Opacity, double VacuumOpacity, double DiamondContrast);

    /// <summary>Kerosene: hot carbon makes it opaque.</summary>
    public static readonly Propellant Kerosene = new("rp-1", 48.0, 3.8, 0.97, 0.16, 0.15);
    public static readonly Propellant Alcohol = new("alcohol", 20.0, 2.4, 0.60, 0.12, 0.80);
    public static readonly Propellant Methane = new("methane", 13.4, 2.2, 0.50, 0.16, 1.00);
    public static readonly Propellant Hydrogen = new("hydrogen", 15.0, 2.0, 0.10, 0.08, 0.60);
    /// <summary>Nitrogen tetroxide with a hydrazine: no soot, almost clear.</summary>
    public static readonly Propellant Hypergolic = new("hypergolic", 16.0, 2.0, 0.18, 0.10, 1.00);
    public static readonly IReadOnlyList<Propellant> All = [Kerosene, Alcohol, Methane, Hydrogen, Hypergolic];

    public static Propellant PropellantOf(EngineModelDefinition engine) => engine.Fuel switch
    {
        "RP-1" => Kerosene,
        "Ethyl alcohol/water" => Alcohol,
        "CH4" or "LNG" => Methane,
        "LH2" => Hydrogen,
        "Aerozine 50" => Hypergolic,
        _ => throw new ArgumentException($"No flame is known for the fuel '{engine.Fuel}' of '{engine.Id}'."),
    };

    /// <summary>
    /// Share of the sea-level glow left at a pressure: 1 while the air still burns what the engine leaves
    /// and heats the soot, 0 once the plume is only thin cold gas.
    /// </summary>
    public static double Glow(double ambientPa) => ambientPa <= NoGlowPa ? 0.0 : System.Math.Min(1.0,
        System.Math.Log(ambientPa / NoGlowPa) / System.Math.Log(FullGlowPa / NoGlowPa));

    /// <summary>Size and density of one flame, in metres from the nozzle exit along the thrust axis.</summary>
    /// <param name="GrowthM">Distance over which the edge goes from the start radius towards the full one.</param>
    /// <param name="OpticalDepth">Along a diameter near the nozzle: light behind it falls by exp(-depth).</param>
    public readonly record struct Shape(double LengthM, double StartRadiusM, double FullRadiusM,
        double GrowthM, double OpticalDepth, double Glow)
    {
        public double RadiusAt(double distanceM) => StartRadiusM
            + (FullRadiusM - StartRadiusM) * (1.0 - System.Math.Exp(-distanceM / GrowthM));
    }

    /// <summary>Exhaust round the hull: slope of its edge, light it stops and its share of a flame's glow.</summary>
    public const double SeparatedSlope = 0.25, SeparatedOpacity = 0.30, SeparatedGlow = 0.15;

    /// <summary>
    /// Exhaust round the hull, from the point where the air leaves it to below the engines, where
    /// it is lost in the plume.
    /// </summary>
    /// <param name="lengthM">From that point to the nozzle exits.</param>
    public static Shape Separated(double hullRadiusM, double lengthM) => new(2.0 * lengthM, 1.01 * hullRadiusM,
        1.01 * hullRadiusM + 2.0 * SeparatedSlope * lengthM, 2.0 * lengthM,
        -System.Math.Log(1.0 - SeparatedOpacity), SeparatedGlow);

    /// <summary>The flame of some equal engines that burn as one.</summary>
    /// <param name="engines">How many; not whole when a neighbour of another size burns with them.</param>
    /// <param name="exitDiameterM">Nozzle exit of one of them.</param>
    /// <param name="startRadiusM">Radius that holds all their exits.</param>
    public static Shape Of(EngineModelDefinition engine, double engines, double exitDiameterM,
        double startRadiusM, double ambientPa, double throttle)
    {
        var propellant = PropellantOf(engine);
        double glow = Glow(ambientPa);
        // Less flow leaves a thinner jet, and the flame keeps its proportions.
        double diameter = exitDiameterM * System.Math.Sqrt(engines * throttle);
        double jet = ExhaustJet.DiameterM(engine, ambientPa, throttle, TypicalChamberPa) * System.Math.Sqrt(engines);
        double full = 0.5 * System.Math.Sqrt(jet * jet
            + propellant.WidthPerDiameter * propellant.WidthPerDiameter * diameter * diameter);
        full = System.Math.Max(full, startRadiusM * 1.01);
        double slope = VacuumSlope + (AirSlope - VacuumSlope) * System.Math.Min(1.0, ambientPa / 101_325.0);
        double opacity = propellant.VacuumOpacity + (propellant.Opacity - propellant.VacuumOpacity) * glow;
        return new Shape(
            diameter * (VacuumLengthPerDiameter + (propellant.LengthPerDiameter - VacuumLengthPerDiameter) * glow),
            startRadiusM, full, (full - startRadiusM) / slope,
            -System.Math.Log(1.0 - opacity) * System.Math.Pow(throttle, 0.3), glow);
    }
}
