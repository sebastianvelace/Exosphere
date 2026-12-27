namespace Exosphere.Game;

using Godot;
using System.Linq;
using Exosphere.Simulation;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Visual;

// Frost on the cryogenic tanks of the launchers other than Starship. CryogenicFrost says where it
// grows; it follows the liquid level down and sheds in flight with the Starship bands.
public partial class VesselRenderer
{
    // Far enough off the hull to cover its seams, flags and lettering without sharing a surface.
    private const float FrostProudM = 0.05f;

    private sealed record FrostShell(MeshInstance3D Node, ShaderMaterial Material, Part Part, FrostSpan Span);

    private readonly List<FrostShell> _frostShells = new();

    private void AddFrostShells(Vessel vessel)
    {
        var positions = vessel.Parts.ComputePartLocalPositions();
        if (positions.Count == 0) return;
        double datum = positions.Min(pair => pair.Value.Y - pair.Key.Definition.LengthM * 0.5);
        foreach (var (part, position) in positions)
        {
            foreach (var span in CryogenicFrost.Spans(part.Definition))
            {
                var kit = new HistMeshKit();
                var material = new ShaderMaterial
                {
                    Shader = GD.Load<Shader>("res://assets/shaders/tank_frost.gdshader"),
                };
                kit[material].Lathe(FrostOutline(part.Definition, span), 72);
                material.SetShaderParameter("bottom", (float)span.BottomM);
                material.SetShaderParameter("coverage", (float)span.Coverage);
                material.SetShaderParameter("thin_top", (float)span.ThinTopM);
                var node = new MeshInstance3D
                {
                    Name = "TankFrost",
                    Mesh = kit.Build(),
                    Scale = Vector3.One / MetresPerUnit,
                    Position = new Vector3((float)position.X, (float)(position.Y - datum), (float)position.Z) / MetresPerUnit,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Visible = false,
                };
                AddChild(node);
                _frostShells.Add(new FrostShell(node, material, part, span));
            }
        }
    }

    /// <summary>Skin under the frost as (radius, height), the narrowing Atlas tank included.</summary>
    private static List<Vector2> FrostOutline(PartDefinition part, FrostSpan span)
    {
        float bottom = (float)span.BottomM, top = (float)span.TopM;
        if (!part.HasVehicleRole("atlas_tank"))
        {
            float radius = FrostProudM + (part.HasVehicleRole("sic_tank") || part.HasVehicleRole("sii_tank")
                ? SaturnRadius : (float)part.DiameterM * 0.5f);
            return new List<Vector2> { new(radius, bottom), new(radius, top) };
        }
        float datum = -(float)part.LengthM * 0.5f - AtlasTankStation;
        var outline = new List<Vector2> { new((float)AtlasExterior.TankRadiusM + FrostProudM, bottom) };
        foreach (var (radius, height) in AtlasExterior.TankOutline)
            if (datum + (float)height > bottom)
                outline.Add(new Vector2((float)radius + FrostProudM, datum + (float)height));
        return outline;
    }

    private void UpdateFrostShells(bool frostWeather)
    {
        foreach (var (node, material, part, span) in _frostShells)
        {
            double capacity = span.Oxidizer ? part.Definition.FuelCapacityOx : part.Definition.FuelCapacityLF;
            double fill = capacity > 0.0 ? (span.Oxidizer ? part.Oxidizer : part.LiquidFuel) / capacity : 0.0;
            node.Visible = frostWeather && fill > 0.02;
            if (node.Visible) material.SetShaderParameter("level", (float)span.LevelM(fill));
        }
    }
}
