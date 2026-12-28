namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation.Visual;
using System.Text.Json;

/// <summary>Shared presentation georeference for local and orbital site imagery.</summary>
public static class LaunchTerrainImagery
{
    /// <summary>
    /// Area whose photographs cover a launch site, or null. Every pad on the Cape lies inside the
    /// half-degree Cape Canaveral raster.
    /// </summary>
    public static string? AreaOf(string? launchSiteId) => launchSiteId?.ToLowerInvariant() switch
    {
        { } id when id.StartsWith("starbase", System.StringComparison.Ordinal) => "starbase",
        { } id when id == "kennedy" || id.StartsWith("cape_canaveral", System.StringComparison.Ordinal) => "kennedy",
        _ => null,
    };

    /// <summary>File name stem of an area's wide rasters.</summary>
    public static string MacroPrefix(string area) => area == "kennedy" ? "cape_canaveral" : area;

    public static void Bind(ShaderMaterial material, string launchSiteId)
    {
        if (AreaOf(launchSiteId) is not { } area) return;
        string json = FileAccess.GetFileAsString($"res://data/launch_sites/{area}_terrain.json");
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var site = SimulationBridge.Instance?.LaunchSiteOrNull;
        // Pads of one area share its rasters. Changing the active pad must not drag
        // roads/shorelines along with the launch origin.
        Vector2 Place(string layer, string name)
        {
            var raster = SiteRaster.Read(root, layer);
            var size = new Vector2((float)raster.WidthM, (float)raster.HeightM);
            material.SetShaderParameter($"{name}_size_m", size);
            if (site != null)
            {
                var (east, north) = raster.OffsetFromCentre(site.MountLatitude, site.MountLongitude);
                material.SetShaderParameter($"{name}_offset_m", new Vector2((float)east, (float)north));
            }
            return size;
        }
        var regionalSize = Place("ortho", "regional");
        var macroSize = Place("macro_ortho", "macro");
        material.SetShaderParameter("precise_coverage_masks", true);
        Texture2D? texture = null;
        if (root.TryGetProperty("context_ortho", out var context))
        {
            texture = GD.Load<Texture2D>("res://" + context.GetProperty("file").GetString());
            if (texture != null) material.SetShaderParameter("context_ortho_tex", texture);
            Place("context_ortho", "context");
        }
        material.SetShaderParameter("context_ortho_enabled", texture != null);
        GD.Print($"TERRAIN_COVERAGE site={launchSiteId} context={texture != null} " +
            $"regionalSizeM={regionalSize} macroSizeM={macroSize} " +
            "mask=observed_footprint physicsAuthority=False");
    }
}
