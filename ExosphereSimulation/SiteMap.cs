namespace Exosphere.Simulation;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Exosphere.Simulation.Math;

/// <summary>A place on the site in the pad frame of <see cref="LaunchSiteFrame"/>: +X east, +Z south, in metres.</summary>
public readonly record struct SiteMapPoint(double EastM, double SouthM)
{
    public double NorthM => -SouthM;
}

/// <summary>One mapped feature. Sizes are zero where the map gives none.</summary>
public sealed record SiteMapFeature
{
    public string Kind { get; init; } = "";
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Line of a road or shore, or outline of a building, yard or water body.</summary>
    public IReadOnlyList<SiteMapPoint> Points { get; init; } = Array.Empty<SiteMapPoint>();
    public SiteMapPoint Centre { get; init; }
    public double WidthM { get; init; }
    public double HeightM { get; init; }
    public double LengthM { get; init; }
    public double DiameterM { get; init; }
    /// <summary>Compass heading of the long axis of a horizontal tank, degrees clockwise from north.</summary>
    public double LongAxisHeadingDeg { get; init; }
    /// <summary>Launch site whose own pad model already draws this structure; empty for every other feature.</summary>
    public string DrawnBySite { get; init; } = "";

    /// <summary>Shortest distance from the outline to <paramref name="place"/>, zero inside it.</summary>
    public double DistanceFrom(SiteMapPoint place)
    {
        if (Points.Count == 0) return Distance(Centre, place);
        double nearest = double.PositiveInfinity;
        bool inside = false;
        for (int i = 0, j = Points.Count - 1; i < Points.Count; j = i++)
        {
            SiteMapPoint a = Points[j], b = Points[i];
            double de = b.EastM - a.EastM, ds = b.SouthM - a.SouthM, length = de * de + ds * ds;
            double along = length > 0.0
                ? System.Math.Clamp(((place.EastM - a.EastM) * de + (place.SouthM - a.SouthM) * ds) / length, 0.0, 1.0)
                : 0.0;
            nearest = System.Math.Min(nearest, Distance(new(a.EastM + along * de, a.SouthM + along * ds), place));
            if (a.SouthM > place.SouthM != b.SouthM > place.SouthM
                && place.EastM < a.EastM + de * (place.SouthM - a.SouthM) / ds)
                inside = !inside;
        }
        return inside ? 0.0 : nearest;
    }

    private static double Distance(SiteMapPoint a, SiteMapPoint b) =>
        System.Math.Sqrt((a.EastM - b.EastM) * (a.EastM - b.EastM) + (a.SouthM - b.SouthM) * (a.SouthM - b.SouthM));
}

/// <summary>
/// Map of the surroundings of a launch site (<c>data/launch_sites/*_openmap.json</c>) in the pad frame.
/// The file counts z towards the north and the pad frame counts it towards the south; this reader is the only
/// place that turns one into the other, so that no drawing code can put the map in a mirror again.
/// </summary>
public sealed class SiteMap
{
    // Metres per degree the file was exported with.
    private const double MetresPerDegreeLatitude = 111_132.92;
    private const double MetresPerDegreeEquator = 111_412.84;

    private readonly double _sourceLatitude, _sourceLongitude;

    private SiteMap(double sourceLatitude, double sourceLongitude, double latitude, double longitude,
        IReadOnlyList<SiteMapFeature> features)
    {
        _sourceLatitude = sourceLatitude;
        _sourceLongitude = sourceLongitude;
        Latitude = latitude;
        Longitude = longitude;
        Features = features;
    }

    /// <summary>Latitude and longitude of the place the metres are counted from.</summary>
    public double Latitude { get; }
    public double Longitude { get; }
    public IReadOnlyList<SiteMapFeature> Features { get; }
    /// <summary>Origin of the exported file: assets packed in its metres are placed here.</summary>
    public SiteMapPoint SourceOrigin => ToLocal(_sourceLatitude, _sourceLongitude);

    private double MetresPerDegreeLongitude => MetresPerDegreeLongitudeAt(_sourceLatitude);

    private static double MetresPerDegreeLongitudeAt(double latitude) =>
        MetresPerDegreeEquator * System.Math.Cos(latitude * MathUtils.DEG_TO_RAD);

    public SiteMapPoint ToLocal(double latitude, double longitude) => new(
        (longitude - Longitude) * MetresPerDegreeLongitude,
        -(latitude - Latitude) * MetresPerDegreeLatitude);

    /// <summary>Where the origin of a dataset exported with this scale stands, seen from a pad.</summary>
    public static SiteMapPoint OriginSeenFrom(double padLatitude, double padLongitude,
        double originLatitude, double originLongitude) => new(
        (originLongitude - padLongitude) * MetresPerDegreeLongitudeAt(originLatitude),
        -(originLatitude - padLatitude) * MetresPerDegreeLatitude);

    public (double Latitude, double Longitude) ToGeodetic(SiteMapPoint place) => (
        Latitude + place.NorthM / MetresPerDegreeLatitude,
        Longitude + place.EastM / MetresPerDegreeLongitude);

    /// <summary>The same map with its metres counted from another place, normally the pad in use.</summary>
    public SiteMap CentredOn(double latitude, double longitude)
    {
        var shift = ToLocal(latitude, longitude);
        SiteMapPoint Move(SiteMapPoint p) => new(p.EastM - shift.EastM, p.SouthM - shift.SouthM);
        return new SiteMap(_sourceLatitude, _sourceLongitude, latitude, longitude, Features
            .Select(f => f with { Centre = Move(f.Centre), Points = f.Points.Select(Move).ToArray() })
            .ToArray());
    }

    public static SiteMap Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (Text(root.GetProperty("axes"), "x") != "east" || Text(root.GetProperty("axes"), "z") != "north")
            throw new FormatException("SITE_MAP_AXES: expected x east and z north");
        var origin = root.GetProperty("origin");
        double latitude = origin.GetProperty("latitude").GetDouble();
        double longitude = origin.GetProperty("longitude").GetDouble();
        return new SiteMap(latitude, longitude, latitude, longitude,
            root.GetProperty("features").EnumerateArray().Select(ReadFeature).ToArray());
    }

    private static SiteMapFeature ReadFeature(JsonElement feature)
    {
        SiteMapPoint[] points = feature.TryGetProperty("points", out var array)
            ? array.EnumerateArray().Select(p => FromFile(p[0].GetDouble(), p[1].GetDouble())).ToArray()
            : [];
        return new SiteMapFeature
        {
            Kind = Text(feature, "kind"),
            Id = Text(feature, "id"),
            Name = Text(feature, "name"),
            Points = points,
            Centre = feature.TryGetProperty("x", out _)
                ? FromFile(Number(feature, "x"), Number(feature, "z"))
                : points.Length > 0
                    ? new(points.Average(p => p.EastM), points.Average(p => p.SouthM))
                    : default,
            WidthM = Number(feature, "widthM"),
            HeightM = Number(feature, "heightM"),
            LengthM = Number(feature, "lengthM"),
            DiameterM = Number(feature, "diameterM"),
            LongAxisHeadingDeg = Number(feature, "longAxisHeadingDeg"),
            DrawnBySite = Text(feature, "drawnBy"),
        };
    }

    private static SiteMapPoint FromFile(double east, double north) => new(east, -north);

    private static double Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.GetDouble() : 0.0;

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
}
