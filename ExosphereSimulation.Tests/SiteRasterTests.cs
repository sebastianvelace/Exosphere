using System;
using System.IO;
using System.Text.Json;
using Exosphere.Simulation.Visual;
using Xunit;

namespace Exosphere.Simulation.Tests;

/// <summary>Every pad stands on its own pixel of every photograph that the ground and globe shaders sample.</summary>
public class SiteRasterTests
{
    private const double RasterPixels = 4096.0;

    [Theory]
    [InlineData("kennedy", "kennedy")]
    [InlineData("kennedy", "cape_canaveral_lc5")]
    [InlineData("kennedy", "cape_canaveral_lc14")]
    [InlineData("kennedy", "cape_canaveral_lc19")]
    [InlineData("kennedy", "cape_canaveral_lc36")]
    [InlineData("starbase", "starbase")]
    [InlineData("starbase", "starbase_pad2")]
    public void PadsAreDrawnOnTheirOwnPixelOfEveryRaster(string area, string siteId)
    {
        using var manifest = Json($"data/launch_sites/{area}_terrain.json");
        using var site = Json($"data/launch_sites/{siteId}.json");
        double latitude = site.RootElement.GetProperty("latitude").GetDouble();
        double longitude = site.RootElement.GetProperty("longitude").GetDouble();
        foreach (string layer in new[] { "ortho", "macro_ortho", "context_ortho" })
        {
            if (!manifest.RootElement.TryGetProperty(layer, out var entry)) continue;
            var bounds = layer switch
            {
                "ortho" => manifest.RootElement.GetProperty("bbox_wgs84"),
                "macro_ortho" => manifest.RootElement.GetProperty("macro_bbox_wgs84"),
                _ => entry.GetProperty("bbox_wgs84"),
            };
            // The Cape manifest also records the rectangle that was asked of the server.
            if (area == "kennedy") bounds = entry.GetProperty("request").GetProperty("bbox_wgs84");
            double west = bounds.GetProperty("west").GetDouble(), east = bounds.GetProperty("east").GetDouble();
            double south = bounds.GetProperty("south").GetDouble(), north = bounds.GetProperty("north").GetDouble();

            var raster = SiteRaster.Read(manifest.RootElement, layer);
            var offset = raster.OffsetFromCentre(latitude, longitude);
            // raster_uv() of earth_ortho.gdshaderinc with the pad under the camera.
            double x = (0.5 + offset.EastM / raster.WidthM) * RasterPixels;
            double y = (0.5 - offset.NorthM / raster.HeightM) * RasterPixels;
            Assert.InRange(x - (longitude - west) / (east - west) * RasterPixels, -1.5, 1.5);
            Assert.InRange(y - (north - latitude) / (north - south) * RasterPixels, -1.5, 1.5);
        }
    }

    [Theory]
    [InlineData("regional")]
    [InlineData("macro")]
    [InlineData("context")]
    public void TheShaderPlacesEachRasterWithItsOwnOffset(string name)
    {
        string shader = File.ReadAllText(PathOf("assets/shaders/earth_ortho.gdshaderinc"));
        Assert.Contains("vec2 offset = patch_m + site_patch_offset_m + raster_offset_m;", shader);
        Assert.Contains("return vec2(0.5 + offset.x / size_m.x, 0.5 - offset.y / size_m.y);", shader);
        Assert.Matches($@"raster_uv\(patch_m, {name}_offset_m, [^;]*{name}_size_m", shader);
        Assert.Matches($@"Place\(""\w+"", ""{name}""\)", File.ReadAllText(PathOf("scripts/LaunchTerrainImagery.cs")));
    }

    private static JsonDocument Json(string path) => JsonDocument.Parse(File.ReadAllText(PathOf(path)));

    private static string PathOf(string relative)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Exosphere.csproj")))
                return Path.Combine(directory.FullName, relative);
        throw new DirectoryNotFoundException("repository root");
    }
}
