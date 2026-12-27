namespace Exosphere.Simulation.Visual;

/// <summary>
/// Where the glowing shock layer of a blunt capsule is drawn. Presentation only: the heat flux
/// that lights it comes from the thermal model.
/// </summary>
public static class CapsuleShock
{
    /// <summary>
    /// Stagnation-point stand-off over the heat-shield diameter: the middle of the 12 to 27 cm of
    /// Apollo 4 (NASA TM X-58091, figure 9) on its 3.91 m shield, scaled with the size of the body.
    /// </summary>
    public const double StandOffPerDiameter = 0.05;

    /// <summary>Widest point of the drawn layer, in heat-shield radii.</summary>
    public const double RimRadius = 1.15;

    /// <summary>Distance the layer drops behind its apex at the shoulder, in heat-shield radii.</summary>
    private const double ShoulderDrop = 0.20;
    private const double SkirtLength = 0.30;

    public static double StandOffM(double heatShieldDiameterM) => StandOffPerDiameter * heatShieldDiameterM;

    /// <summary>
    /// Section of the layer from the apex (0) to the end of the skirt that turns around the shoulder (1).
    /// Radius from the axis and distance behind the apex, both in heat-shield radii.
    /// </summary>
    public static (double Radius, double Behind) Section(double along)
    {
        along = System.Math.Clamp(along, 0.0, 1.0);
        const double cap = 0.7;
        double radius = RimRadius * System.Math.Sin(0.5 * System.Math.PI * System.Math.Min(along / cap, 1.0));
        double skirt = System.Math.Max(0.0, (along - cap) / (1.0 - cap));
        return (radius, ShoulderDrop * radius * radius + SkirtLength * skirt);
    }
}
