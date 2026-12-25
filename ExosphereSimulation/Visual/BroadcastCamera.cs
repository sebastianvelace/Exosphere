namespace Exosphere.Simulation.Visual;

/// <summary>Exterior shots a launch broadcast cuts between.</summary>
public enum BroadcastShot { Chase, Ground, Onboard }

/// <summary>What the automatic director knows about the flight. Presentation only.</summary>
public readonly record struct BroadcastSituation(
    double AltitudeM,
    double VerticalSpeedMps,
    double GroundCameraRangeM,
    double SecondsSinceStaging,
    bool PayloadOperations = false);

/// <summary>Optics and shot selection of the tracking, hull and chase cameras.</summary>
public static class BroadcastCamera
{
    /// <summary>Beyond this the vehicle is a few pixels wide even through the longest lens.</summary>
    public const double GroundRangeLimitM = 60_000.0;
    public const double MinimumShotSeconds = 7.0;
    private const double StagingShotSeconds = 12.0;

    public static bool GroundShotAvailable(double rangeM) =>
        double.IsFinite(rangeM) && rangeM is > 0.0 and <= GroundRangeLimitM;

    /// <summary>
    /// Vertical field of view, degrees, at which a vehicle seen broadside fills the given
    /// fraction of the frame height, within what a real tracking lens can do.
    /// </summary>
    public static double TelephotoFov(double rangeM, double vehicleLengthM, double fill,
        double minimumDegrees = 0.7, double maximumDegrees = 40.0)
    {
        if (!double.IsFinite(rangeM) || !double.IsFinite(vehicleLengthM) || !double.IsFinite(fill)
            || rangeM <= 0.0 || vehicleLengthM <= 0.0 || fill <= 0.0)
            return maximumDegrees;
        double degrees = 2.0 * System.Math.Atan(vehicleLengthM / (2.0 * fill * rangeM)) * 180.0 / System.Math.PI;
        return System.Math.Clamp(degrees, minimumDegrees, maximumDegrees);
    }

    /// <summary>
    /// How tall the vehicle looks from the camera: its full length broadside, little more than
    /// its diameter end on. Framing by the full length would shrink a vehicle flying away.
    /// </summary>
    public static double ApparentLengthM(double lengthM, double diameterM, double cosineToSight)
    {
        double cosine = double.IsFinite(cosineToSight) ? System.Math.Clamp(System.Math.Abs(cosineToSight), 0.0, 1.0) : 0.0;
        return lengthM * System.Math.Sqrt(1.0 - cosine * cosine) + diameterM * cosine;
    }

    /// <summary>The shot to show now. It holds each one long enough to be read.</summary>
    public static BroadcastShot Direct(BroadcastShot current, double secondsInShot, BroadcastSituation s)
    {
        bool lost = current == BroadcastShot.Ground && !GroundShotAvailable(s.GroundCameraRangeM);
        bool staging = s.SecondsSinceStaging < StagingShotSeconds;
        if (s.PayloadOperations || staging) return BroadcastShot.Chase;
        if (secondsInShot < MinimumShotSeconds && !lost) return current;
        var wanted = Wanted(current, secondsInShot, s);
        return wanted == BroadcastShot.Ground && !GroundShotAvailable(s.GroundCameraRangeM)
            ? BroadcastShot.Chase : wanted;
    }

    private static BroadcastShot Wanted(BroadcastShot current, double secondsInShot, BroadcastSituation s)
    {
        if (s.VerticalSpeedMps < -5.0 && s.AltitudeM < 60_000.0)
            return s.AltitudeM switch
            {
                > 25_000.0 => BroadcastShot.Chase,
                > 12_000.0 => BroadcastShot.Onboard,
                > 4_000.0 => BroadcastShot.Chase,
                _ => BroadcastShot.Ground,
            };
        if (s.AltitudeM < 60_000.0)
            return s.AltitudeM switch
            {
                < 450.0 => BroadcastShot.Chase,
                < 1_800.0 => BroadcastShot.Ground,
                < 5_000.0 => BroadcastShot.Onboard,
                < 16_000.0 => BroadcastShot.Ground,
                < 32_000.0 => BroadcastShot.Chase,
                _ => BroadcastShot.Onboard,
            };
        // Coasting and orbital flight have no landmarks: alternate, mostly wide.
        return current switch
        {
            BroadcastShot.Onboard => secondsInShot >= 18.0 ? BroadcastShot.Chase : current,
            BroadcastShot.Chase => secondsInShot >= 32.0 ? BroadcastShot.Onboard : current,
            _ => BroadcastShot.Chase,
        };
    }
}
