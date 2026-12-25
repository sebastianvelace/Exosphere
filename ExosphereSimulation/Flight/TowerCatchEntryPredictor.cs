namespace Exosphere.Simulation.Flight;

using System.Text.Json.Serialization;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Physics;

/// <summary>Settings of the entry predictor–corrector.</summary>
public sealed record TowerCatchEntryPrediction(
    [property: JsonPropertyName("startAltitudeM")] double StartAltitudeM,
    [property: JsonPropertyName("releaseSpeedMps")] double ReleaseSpeedMps,
    [property: JsonPropertyName("handoffAltitudeM")] double HandoffAltitudeM,
    [property: JsonPropertyName("handoffAlongM")] double HandoffAlongM,
    [property: JsonPropertyName("handoffAcrossM")] double HandoffAcrossM,
    [property: JsonPropertyName("updateIntervalS")] double UpdateIntervalS,
    [property: JsonPropertyName("stepS")] double StepS,
    [property: JsonPropertyName("demandRatePerS")] double DemandRatePerS,
    [property: JsonPropertyName("trimMarginDeg")] double TrimMarginDeg,
    [property: JsonPropertyName("minimumAngleDeg")] double MinimumAngleDeg,
    [property: JsonPropertyName("referenceLeadDeg")] double ReferenceLeadDeg,
    [property: JsonPropertyName("headingCommandLimit")] double HeadingCommandLimit,
    [property: JsonPropertyName("angleRateDegPerS")] double AngleRateDegPerS,
    [property: JsonPropertyName("sideWindLayerM")] double SideWindLayerM,
    [property: JsonPropertyName("crossDriftS")] double CrossDriftS,
    [property: JsonPropertyName("crossWindS")] double CrossWindS,
    [property: JsonPropertyName("alongDriftS")] double AlongDriftS,
    [property: JsonPropertyName("outwardDriftMps")] double OutwardDriftMps,
    [property: JsonPropertyName("outwardDriftPerHeadwind")] double OutwardDriftPerHeadwind,
    [property: JsonPropertyName("outwardLiftAltitudeM")] double OutwardLiftAltitudeM,
    [property: JsonPropertyName("maximumLiftDriftMps")] double MaximumLiftDriftMps)
{
    internal void Validate(TowerCatchBurnDefinition d)
    {
        double[] positive = [StartAltitudeM, ReleaseSpeedMps, HandoffAltitudeM, UpdateIntervalS, StepS,
            DemandRatePerS, TrimMarginDeg, MinimumAngleDeg, ReferenceLeadDeg,
            HeadingCommandLimit, AngleRateDegPerS, SideWindLayerM, CrossDriftS, CrossWindS, AlongDriftS,
            OutwardDriftMps, OutwardDriftPerHeadwind, OutwardLiftAltitudeM, MaximumLiftDriftMps];
        if (positive.Any(v => !double.IsFinite(v) || v <= 0.0) || !double.IsFinite(HandoffAlongM)
            || !double.IsFinite(HandoffAcrossM) || HandoffAltitudeM >= StartAltitudeM
            || ReleaseSpeedMps < d.GlideTerminalAttitudeSpeedMps)
            throw new InvalidDataException($"Invalid entryPrediction for {d.Id}.");
    }
}

/// <summary>The terminal glide the entry hands over to: its steering law and its turning rates.</summary>
/// <param name="Steer">Nose heading (horizontal, world) and angle of attack (degrees) the glide asks for from a
/// position, a ground velocity, a nose direction and an altitude.</param>
internal readonly record struct ReleasedGlide(
    System.Func<Vector3d, Vector3d, Vector3d, double, (Vector3d Heading, double AngleDeg)> Steer,
    double AngleRateDegPerS, double AngleAccelerationDegPerS2, double HeadingRateDegPerS, double HeadingAccelerationDegPerS2);

/// <summary>
/// Numerical predictor–corrector for the belly-flop entry to the tower. Every interval it flies
/// the rest of the entry forward with the vehicle's own force coefficients and trim limits, the
/// air column, the wind forecast and the steering law of the glide that follows, and corrects a horizontal lift demand so that the coast
/// after the entry (drag and wind) ends at the requested offset from the ignition point.
///
/// The demand is a vector: its direction is the azimuth the lift leans to and its length the
/// share of the trimmable lift. For a shallow path a demand against the motion is lift down; as
/// the path steepens it becomes a purely horizontal push, so one law covers the whole entry.
/// </summary>
public sealed class TowerCatchEntryPredictor
{
    private const double ColumnStepM = 500.0;
    private const double AngleStepDeg = 5.0, FirstAngleDeg = 45.0;
    private const int Angles = 11;
    private static readonly double[] MachGrid = [0.3, 0.6, 0.8, 0.9, 1.0, 1.1, 1.2, 1.4, 1.7, 2.0, 2.5, 3.0, 4.0, 5.0, 6.0, 8.0];
    // Altitude at which an entry passes each Mach number (Flight 15 profile). The Reynolds number, and with it
    // the crossflow drag, differs by a factor of thirty between the first and the last.
    private static readonly double[] MachAltitudeM =
        [0.0, 13_500.0, 16_000.0, 16_700.0, 17_300.0, 17_800.0, 18_300.0, 19_200.0, 20_600.0, 21_700.0, 23_500.0, 25_400.0, 29_600.0, 36_000.0, 50_000.0, 60_000.0];
    /// <summary>Time constant of the measured over predicted force (s).</summary>
    public const double ScaleTimeConstantS = 5.0;

    private readonly double[] _density, _soundSpeed;
    private readonly Vector3d[] _wind;
    private readonly double[,] _dragArea = new double[MachGrid.Length, Angles];
    private readonly double[,] _liftArea = new double[MachGrid.Length, Angles];
    private readonly double[] _lowAngle = new double[MachGrid.Length], _highAngle = new double[MachGrid.Length];
    private double _demandAlong, _demandAcross, _wantedAlong, _wantedAcross;
    private double _sinceUpdate = double.PositiveInfinity;
    private double _scale = 1.0;
    private (Vector3d Position, Vector3d Velocity) _lastHandoff;

    /// <summary>Predicted miss of the coast endpoint from the requested offset (m), along the approach and across it.</summary>
    public (double Along, double Across) PredictedMissM { get; private set; }

    /// <summary>Lift demand now, along the approach axis and across it (length at most one).</summary>
    public (double Along, double Across) Demand => (_demandAlong, _demandAcross);

    /// <summary>Predicted position relative to the ignition point (m) and ground velocity (m/s) at the handoff, world axes.</summary>
    public (Vector3d Position, Vector3d Velocity) PredictedHandoff { get; private set; }

    /// <summary>Measured over modelled aerodynamic force.</summary>
    public double ForceScale => _scale;

    public TowerCatchEntryPredictor(Vessel ship, CelestialBody body, Vector3d cradle, Vector3d up, double topM,
        double trimMarginRad, double minimumAngleDeg)
    {
        int count = (int)System.Math.Ceiling(topM / ColumnStepM) + 2;
        _density = new double[count]; _soundSpeed = new double[count]; _wind = new Vector3d[count];
        var atmosphere = body.Atmosphere!;
        for (int i = 0; i < count; i++)
        {
            double altitude = i * ColumnStepM;
            var at = cradle + up * (altitude - body.GetAltitude(cradle));
            _density[i] = body.AtmosphericDensityAt(at, altitude);
            _soundSpeed[i] = System.Math.Sqrt(atmosphere.SoundSpeedConstant
                * System.Math.Max(1.0, body.AtmosphericTemperatureAt(at, altitude)));
            _wind[i] = TowerCatchWindEntry.WindAt(body, at);
        }
        BuildCoefficients(ship, body, trimMarginRad, minimumAngleDeg);
    }

    private void BuildCoefficients(Vessel ship, CelestialBody body, double trimMarginRad, double minimumAngleDeg)
    {
        // Force areas (force over dynamic pressure). The measured force scale takes up what the
        // neutral flaps and the nominal altitudes leave.
        var atmosphere = body.Atmosphere!;
        var flaps = ship.Parts.GetBodyFlaps();
        var deflections = flaps.Select(f => f.NeutralDeflectionRad).ToArray();
        var flow = Vector3d.Forward; var lift = Vector3d.Up;
        for (int m = 0; m < MachGrid.Length; m++)
        {
            double altitude = MachAltitudeM[m];
            double density = atmosphere.GetDensity(altitude);
            double temperature = System.Math.Max(1.0, atmosphere.GetTemperature(altitude));
            double viscosity = atmosphere.GetDynamicViscosityAtTemperature(temperature);
            double speed = MachGrid[m] * System.Math.Sqrt(atmosphere.SoundSpeedConstant * temperature);
            var air = flow * speed;
            double pressure = 0.5 * density * speed * speed;
            for (int a = 0; a < Angles; a++)
            {
                var orientation = AerodynamicsModel.ComputeBellyFirstOrientation(
                    AerodynamicsModel.ComputeEntryAxisForLift(flow, lift, FirstAngleDeg + a * AngleStepDeg), flow);
                var force = DistributedAerodynamics.Evaluate(ship.Parts.GetAeroElements(), orientation, Vector3d.Zero,
                    ship.CenterOfMassOffsetLocal, air, density, temperature, ship.MaximumDiameter,
                    ship.Parts.AxialDragCoefficient, atmosphere.SoundSpeedConstant, viscosity).ForceWorld;
                force += BodyFlapAerodynamics.Evaluate(flaps, deflections, orientation, Vector3d.Zero,
                    ship.CenterOfMassOffsetLocal, air, density, temperature, atmosphere.SoundSpeedConstant,
                    atmosphere.HeatCapacityRatio).ForceWorld;
                _dragArea[m, a] = -force.Dot(flow) / pressure;
                _liftArea[m, a] = force.Dot(lift) / pressure;
            }
            // Below the minimum angle the nose-forward hull is directionally unstable beyond what the
            // forward flaps can hold while they also hold the angle.
            _lowAngle[m] = System.Math.Max(minimumAngleDeg, Flight14DescentController.TrimFeasibleAngleOfAttack(ship,
                body, altitude, air, lift, FirstAngleDeg, trimMarginRad));
            _highAngle[m] = System.Math.Max(_lowAngle[m], Flight14DescentController.TrimFeasibleAngleOfAttack(ship, body,
                altitude, air, lift, 90.0, trimMarginRad));
        }
    }

    /// <summary>
    /// Lift direction (horizontal, world) and angle of attack to fly now. <paramref name="axis"/>
    /// is the approach direction, <paramref name="across"/> the horizontal normal to it,
    /// <paramref name="ignitionPoint"/> the ignition point's ground position and
    /// <paramref name="layerWind"/> the mean wind below it. Below the release speed
    /// the glide of <paramref name="released"/> steers, which the prediction flies down to the
    /// handoff altitude.
    /// </summary>
    internal (Vector3d Lift, double AngleDeg) Command(Vessel ship, CelestialBody body, TowerCatchEntryPrediction d,
        Vector3d ignitionPoint, Vector3d axis, Vector3d across, Vector3d layerWind, TowerCatchWindEntry entry,
        ReleasedGlide released, double interval)
    {
        var velocity = ship.GetSurfaceVelocity(body);
        var position = ship.CenterOfMass;
        EstimateScale(ship, body, interval);
        _sinceUpdate += interval;
        if (_sinceUpdate >= d.UpdateIntervalS)
        {
            int passes = double.IsInfinity(_sinceUpdate) ? 12 : 1;
            _sinceUpdate = 0.0;
            for (int i = 0; i < passes; i++) Correct();
            if (passes > 1) (_demandAlong, _demandAcross) = (_wantedAlong, _wantedAcross);
        }
        double step = d.DemandRatePerS * interval;
        double dx = _wantedAlong - _demandAlong, dy = _wantedAcross - _demandAcross;
        double gap = System.Math.Sqrt(dx * dx + dy * dy);
        double share = gap > step ? step / gap : 1.0;
        _demandAlong += dx * share; _demandAcross += dy * share;
        var air = ship.GetAirRelativeVelocity(body);
        double altitude = body.GetAltitude(ship.Position);
        return (Direction(_demandAlong, _demandAcross),
            Angle(air.Magnitude / Interpolate(_soundSpeed, altitude), Length(_demandAlong, _demandAcross)));

        Vector3d Direction(double along, double side)
        {
            var lean = axis * along + across * side;
            return lean.MagnitudeSquared > 1e-12 ? lean.Normalized : -axis;
        }

        (double Along, double Across) Miss(double along, double side)
        {
            var end = Predict(body, position, velocity, ship.TotalMass, Direction(along, side), Length(along, side),
                d.ReleaseSpeedMps, released, d.HandoffAltitudeM, d.StepS);
            _lastHandoff = (end.Position - ignitionPoint, end.Velocity);
            var upNow = axis.Cross(across).Normalized;
            var level = end.Velocity - upNow * end.Velocity.Dot(upNow);
            var coast = end.Position - ignitionPoint + entry.PlanCoast(Wind, d.HandoffAltitudeM, level,
                body.GetGravityAt(end.Position).Magnitude, axis, across, layerWind).Offset;
            return (coast.Dot(axis) - d.HandoffAlongM, coast.Dot(across) - d.HandoffAcrossM);
        }

        void Correct()
        {
            const double probe = 0.05, trust = 0.25;
            var (x, y) = Miss(_wantedAlong, _wantedAcross);
            PredictedMissM = (x, y);
            PredictedHandoff = _lastHandoff;
            var a = Miss(_wantedAlong + probe, _wantedAcross);
            var b = Miss(_wantedAlong, _wantedAcross + probe);
            double xa = (a.Along - x) / probe, ya = (a.Across - y) / probe;
            double xb = (b.Along - x) / probe, yb = (b.Across - y) / probe;
            // Least squares with a little damping: near the handoff the entry has no reach left.
            const double damping = 100.0 * 100.0;
            double aa = xa * xa + ya * ya + damping, bb = xb * xb + yb * yb + damping, ab = xa * xb + ya * yb;
            double ga = -(xa * x + ya * y), gb = -(xb * x + yb * y);
            double determinant = aa * bb - ab * ab;
            double da = (ga * bb - gb * ab) / determinant, db = (gb * aa - ga * ab) / determinant;
            double size = System.Math.Sqrt(da * da + db * db);
            if (size > trust) { da *= trust / size; db *= trust / size; }
            double na = _wantedAlong + da, nb = _wantedAcross + db, length = Length(na, nb);
            if (length > 1.0)
            {
                // The full demand: the direction on the rim with the smallest predicted miss.
                double best = double.PositiveInfinity, centre = System.Math.Atan2(nb, na);
                (na, nb) = (na / length, nb / length);
                for (int i = -30; i <= 30; i++)
                {
                    double angle = centre + i * 0.05;
                    double ra = System.Math.Cos(angle), rb = System.Math.Sin(angle);
                    double ua = ra - _wantedAlong, ub = rb - _wantedAcross;
                    if (ua * ua + ub * ub > 4.0 * trust * trust) continue;
                    double mx = x + xa * ua + xb * ub, my = y + ya * ua + yb * ub;
                    if (mx * mx + my * my < best) { best = mx * mx + my * my; na = ra; nb = rb; }
                }
            }
            _wantedAlong = na; _wantedAcross = nb;
        }
    }

    private void EstimateScale(Vessel ship, CelestialBody body, double interval)
    {
        var modelled = ship.PredictStaticAerodynamics(body, ship.Orientation).ForceWorld;
        var measured = ship.GetProperAcceleration(body) * ship.TotalMass;
        if (modelled.Magnitude < 0.5 * ship.TotalMass) return;
        var air = ship.GetAirRelativeVelocity(body);
        double speed = air.Magnitude, altitude = body.GetAltitude(ship.Position);
        double angle = System.Math.Acos(System.Math.Clamp(ship.Orientation.Rotate(Vector3d.Up).Dot(air / speed), -1.0, 1.0))
            * MathUtils.RAD_TO_DEG;
        var (drag, lift) = Areas(speed / Interpolate(_soundSpeed, altitude), angle);
        double table = System.Math.Sqrt(drag * drag + lift * lift) * 0.5 * Interpolate(_density, altitude) * speed * speed;
        if (table <= 0.0) return;
        double ratio = System.Math.Clamp(measured.Magnitude / table, 0.7, 1.4);
        _scale += (ratio - _scale) * System.Math.Min(1.0, interval / ScaleTimeConstantS);
    }

    /// <summary>Flies the entry to the handoff altitude in the rotating frame (midpoint steps).</summary>
    private (Vector3d Position, Vector3d Velocity) Predict(CelestialBody body, Vector3d position, Vector3d velocity,
        double mass, Vector3d lean, double share, double releaseSpeed, ReleasedGlide released,
        double handoffM, double step)
    {
        var up = (position - body.Position).Normalized;
        bool turning = false;
        double angle = 0.0, angleRate = 0.0, heading = 0.0, headingRate = 0.0;
        for (int i = 0; i < 2000; i++)
        {
            double altitude = body.GetAltitude(position);
            if (altitude <= handoffM) break;
            var airNow = velocity - Wind(altitude);
            double machNow = airNow.Magnitude / Interpolate(_soundSpeed, altitude);
            turning |= airNow.Magnitude <= releaseSpeed;
            if (!turning) angle = Angle(machNow, share);
            else
            {
                // After the release the terminal loop turns the hull to the attitude the glide asks
                // for on its own bounded profiles.
                var (toward, wantedAngle) = released.Steer(position, velocity, Nose(), altitude);
                double turn = System.Math.Atan2(lean.Cross(toward).Dot(up), lean.Dot(toward)) * MathUtils.RAD_TO_DEG;
                turn = heading + System.Math.IEEERemainder(turn - heading, 360.0);
                TowerCatchPhysicalGlide.ShapeStep(wantedAngle, ref angle, ref angleRate,
                    released.AngleAccelerationDegPerS2, released.AngleRateDegPerS, step);
                TowerCatchPhysicalGlide.ShapeStep(turn, ref heading, ref headingRate,
                    released.HeadingAccelerationDegPerS2, released.HeadingRateDegPerS, step);
            }
            var first = Acceleration(position, velocity, altitude);
            var middle = position + velocity * (0.5 * step);
            var middleVelocity = velocity + first * (0.5 * step);
            var second = Acceleration(middle, middleVelocity, body.GetAltitude(middle));
            position += middleVelocity * step;
            velocity += second * step;
        }
        return (position, velocity);

        Vector3d Nose() => heading == 0.0 ? lean : Quaterniond.FromAxisAngle(up, heading * MathUtils.DEG_TO_RAD).Rotate(lean);

        Vector3d Acceleration(Vector3d at, Vector3d v, double altitude)
        {
            // ω × x is the surface velocity of a point at x from the centre.
            Vector3d Spin(Vector3d x) => body.GetSurfaceVelocity(body.Position + x);
            var inertial = body.GetGravityAt(at) - Spin(v) * 2.0 - Spin(Spin(at - body.Position));
            var air = v - Wind(altitude);
            double speed = air.Magnitude;
            var flow = air / speed;
            double mach = speed / Interpolate(_soundSpeed, altitude);
            var (drag, liftArea) = Areas(mach, angle);
            double force = 0.5 * Interpolate(_density, altitude) * speed * speed * _scale / mass;
            var toward = Nose();
            var lift = toward - flow * toward.Dot(flow);
            var side = lift.MagnitudeSquared > 1e-9 ? lift.Normalized : Vector3d.Zero;
            return inertial - flow * (force * drag) + side * (force * liftArea);
        }
    }

    private (int Index, double Share) Mach(double mach)
    {
        int i = 0;
        while (i < MachGrid.Length - 2 && mach > MachGrid[i + 1]) i++;
        return (i, System.Math.Clamp((mach - MachGrid[i]) / (MachGrid[i + 1] - MachGrid[i]), 0.0, 1.0));
    }

    /// <summary>Angle of attack for a share of the trimmable lift at this Mach number.</summary>
    private double Angle(double mach, double share)
    {
        var (i, s) = Mach(mach);
        double low = _lowAngle[i] + (_lowAngle[i + 1] - _lowAngle[i]) * s;
        double high = _highAngle[i] + (_highAngle[i + 1] - _highAngle[i]) * s;
        return high + (low - high) * System.Math.Min(1.0, share);
    }

    private (double Drag, double Lift) Areas(double mach, double angleDeg)
    {
        var (i, s) = Mach(mach);
        double at = System.Math.Clamp((angleDeg - FirstAngleDeg) / AngleStepDeg, 0.0, Angles - 1.001);
        int a = (int)at; double r = at - a;
        double Read(double[,] table) =>
            (table[i, a] * (1 - r) + table[i, a + 1] * r) * (1 - s) + (table[i + 1, a] * (1 - r) + table[i + 1, a + 1] * r) * s;
        return (Read(_dragArea), Read(_liftArea));
    }

    private double Interpolate(double[] column, double altitude)
    {
        double at = System.Math.Clamp(altitude / ColumnStepM, 0.0, column.Length - 1.001);
        int i = (int)at;
        return column[i] + (column[i + 1] - column[i]) * (at - i);
    }

    /// <summary>Wind (world, m/s) of the column at an altitude.</summary>
    internal Vector3d Wind(double altitude)
    {
        double at = System.Math.Clamp(altitude / ColumnStepM, 0.0, _wind.Length - 1.001);
        int i = (int)at;
        return _wind[i] + (_wind[i + 1] - _wind[i]) * (at - i);
    }

    private static double Length(double a, double b) => System.Math.Sqrt(a * a + b * b);
}
