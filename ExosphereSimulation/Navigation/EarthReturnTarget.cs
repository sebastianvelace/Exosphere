namespace Exosphere.Simulation.Navigation;

using Exosphere.Simulation.Math;

/// <summary>
/// What a recovery asks of the return from the Moon: when to meet the atmosphere, which sets the
/// longitude under the path since the Earth turns, how steeply, and in the plane over which place.
/// How far along that plane is not free: a return ends some 25° short of the point opposite the Moon.
/// </summary>
/// <param name="EntryTime">Epoch of the entry interface (s).</param>
/// <param name="EntryPosition">Place of the entry interface from the Earth's centre at that epoch, inertial frame (m).</param>
/// <param name="Pole">Direction of the Earth's axis; the return comes in eastward about it.</param>
/// <param name="PerigeeRadius">Distance from the Earth's centre to the vacuum perigee (m).</param>
public readonly record struct EarthReturnTarget(double EntryTime, Vector3d EntryPosition, Vector3d Pole, double PerigeeRadius)
{
    /// <summary>Miss (m/s of velocity at the departure) at which the plane and the hour are taken as met.</summary>
    private const double ToleranceMps = 0.05;
    /// <summary>Perigee error (m) at which the aim is taken as met.</summary>
    public const double PerigeeToleranceM = 500.0;

    /// <param name="latitudeDeg">Geodetic latitude of the entry interface (deg).</param>
    /// <param name="longitudeDeg">East longitude of the entry interface (deg).</param>
    /// <param name="altitudeM">Altitude of the entry interface (m).</param>
    /// <param name="flightPathAngleDeg">Inertial flight-path angle there, negative going down (deg).</param>
    public static EarthReturnTarget For(CelestialBody earth, double latitudeDeg, double longitudeDeg, double altitudeM,
        double flightPathAngleDeg, double entryTime)
    {
        ArgumentNullException.ThrowIfNull(earth);
        var place = earth.GetSurfacePositionAtTime(latitudeDeg, longitudeDeg, entryTime, altitudeM) - earth.Position;
        var pole = (earth.GetSurfacePositionAtTime(90.0, 0.0, entryTime) - earth.Position).Normalized;
        // A return from the Moon is a parabola here, and that one turns by twice its flight-path angle.
        double cosine = System.Math.Cos(flightPathAngleDeg * MathUtils.DEG_TO_RAD);
        return new(entryTime, place, pole, place.Magnitude * cosine * cosine);
    }

    /// <summary>Plane that holds the entry interface and a place on the way, flown eastward.</summary>
    internal Vector3d PlaneThrough(Vector3d position)
    {
        var normal = position.Cross(EntryPosition).Normalized;
        return normal.Dot(Pole) < 0.0 ? -normal : normal;
    }

    /// <summary>The velocity, relative to <paramref name="from"/>, whose coast meets the target.</summary>
    /// <param name="velocity">Velocity to start from; its coast must already come back to the Earth.</param>
    /// <exception cref="InvalidOperationException">The aim did not converge.</exception>
    internal (Vector3d Velocity, CoastPassage Perigee) Close(CelestialBody from, Vector3d position, Vector3d velocity,
        double epoch, CelestialBody earth)
    {
        var target = this;
        var departure = CoastPrediction.From(from, position, velocity, epoch).RelativeTo(earth, epoch).Position;
        double distance = departure.Magnitude, flight = EntryTime - epoch;
        var plane = PlaneThrough(departure);
        double momentum = System.Math.Sqrt(2.0 * earth.GM * PerigeeRadius);
        // Coming almost straight down, the return has angular momentum only across the line to the
        // departure, and it is linear in the velocity added there: turning the plane by an angle
        // costs that angle of the momentum.
        double lever = departure.Cross(EntryPosition).Magnitude / distance;

        Vector3d Miss(CoastPassage perigee)
        {
            var normal = perigee.Position.Cross(perigee.Velocity).Normalized;
            double root = perigee.SignedRootRadius(plane) * System.Math.Sqrt(2.0 * earth.GM);
            double late = perigee.Time - target.SecondsFromEntryToPerigee(perigee) - target.EntryTime;
            return new Vector3d((root - momentum) / distance,
                momentum * normal.Dot(target.EntryPosition) / lever / distance, late * distance / (flight * flight));
        }

        return CoastAim.Close(velocity,
            at => CoastPrediction.From(from, position, at, epoch).NextPeriapsis(earth, epoch + 2.0 * flight), Miss,
            perigee => System.Math.Abs(perigee.Radius - target.PerigeeRadius) < PerigeeToleranceM
                && Miss(perigee).Magnitude < ToleranceMps);
    }

    /// <summary>Barker's equation, a second or two from the ellipse.</summary>
    private double SecondsFromEntryToPerigee(in CoastPassage perigee)
    {
        double radius = perigee.Radius;
        double tangent = System.Math.Sqrt(System.Math.Max(0.0, EntryPosition.Magnitude / radius - 1.0));
        return System.Math.Sqrt(2.0 * radius * radius * radius / perigee.Gm) * tangent * (1.0 + tangent * tangent / 3.0);
    }
}
