namespace Exosphere.Simulation.Visual;

using System.Text.Json;

/// <summary>
/// One georeferenced photograph or height raster of a launch area. The rasters of an area do not share a centre,
/// so each one places the pad from its own bounds.
/// </summary>
public readonly record struct SiteRaster(double West, double South, double East, double North, double WidthM, double HeightM)
{
    /// <summary>Reads a layer of a <c>data/launch_sites/*_terrain.json</c> manifest with the bounds it was requested with.</summary>
    public static SiteRaster Read(JsonElement manifest, string layer)
    {
        var entry = manifest.GetProperty(layer);
        var bounds = layer switch
        {
            "ortho" => manifest.GetProperty("bbox_wgs84"),
            "macro_ortho" => manifest.GetProperty("macro_bbox_wgs84"),
            _ => entry.GetProperty("bbox_wgs84"),
        };
        var size = entry.GetProperty("runtime_size_m");
        return new SiteRaster(bounds.GetProperty("west").GetDouble(), bounds.GetProperty("south").GetDouble(),
            bounds.GetProperty("east").GetDouble(), bounds.GetProperty("north").GetDouble(),
            size[0].GetDouble(), size[1].GetDouble());
    }

    /// <summary>Metres east and north from the centre of the raster to a geographic point.</summary>
    public (double EastM, double NorthM) OffsetFromCentre(double latitude, double longitude) =>
        ((longitude - 0.5 * (West + East)) / (East - West) * WidthM,
         (latitude - 0.5 * (South + North)) / (North - South) * HeightM);
}
