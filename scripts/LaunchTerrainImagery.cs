namespace Exosphere.Game;

using Godot;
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
        static Vector2 Size(JsonElement entry)
        {
            var values = entry.GetProperty("runtime_size_m");
            return new Vector2(values[0].GetSingle(), values[1].GetSingle());
        }
        var regionalSize = Size(root.GetProperty("ortho"));
        material.SetShaderParameter("regional_size_m", regionalSize);
        material.SetShaderParameter("macro_size_m", Size(root.GetProperty("macro_ortho")));
        material.SetShaderParameter("precise_coverage_masks", true);
        Texture2D? texture = null;
        if (root.TryGetProperty("context_ortho", out var context))
        {
            texture = GD.Load<Texture2D>("res://" + context.GetProperty("file").GetString());
            if (texture != null) material.SetShaderParameter("context_ortho_tex", texture);
            material.SetShaderParameter("context_size_m", Size(context));
        }
        material.SetShaderParameter("context_ortho_enabled", texture != null);
        // Pads of one area share the measured raster centre. Changing the active
        // pad must not drag roads/shorelines along with the launch origin.
        var site = SimulationBridge.Instance?.LaunchSiteOrNull;
        if (site != null)
        {
            var centre = root.GetProperty("center");
            var bounds = root.GetProperty("bbox_wgs84");
            material.SetShaderParameter("site_raster_offset_m", new Vector2(
                (float)((site.Longitude - centre.GetProperty("longitude").GetDouble())
                    / (bounds.GetProperty("east").GetDouble() - bounds.GetProperty("west").GetDouble()) * regionalSize.X),
                (float)((site.Latitude - centre.GetProperty("latitude").GetDouble())
                    / (bounds.GetProperty("north").GetDouble() - bounds.GetProperty("south").GetDouble()) * regionalSize.Y)));
        }
        GD.Print($"TERRAIN_COVERAGE site={launchSiteId} context={texture != null} " +
            $"regionalSizeM={regionalSize} macroSizeM={Size(root.GetProperty("macro_ortho"))} " +
            "mask=observed_footprint physicsAuthority=False");
    }
}
