namespace Exosphere.Simulation.Integrators;

using Exosphere.Simulation.Math;

/// <summary>
/// The free-fall path of one centre of mass, integrated once with the forces of off-rails flight
/// (<see cref="CoastField"/>) and then read at any instant. It is Encke's method: each arc carries
/// the conic osculating at its start and the small departure from it caused by oblateness,
/// other bodies and any harmonic field, solved on Chebyshev nodes by Picard iteration.
/// </summary>
/// <remarks>
/// Arcs choose their own length from the state and the error estimate, never from the tick, so
/// the path does not depend on the time warp or on how a coast is divided into ticks. Without a
/// perturbation the departure is exactly zero and the path is the conic itself. Changes of
/// sphere of influence, the entry into the force-sensitive altitudes and the surface are located
/// on the path when an arc is built, so no warp can step over them.
/// </remarks>
internal sealed class CoastTrajectory
{
    /// <summary>Chebyshev degree of the acceleration on an arc (one node more than this).</summary>
    private const int Degree = 16;
    private const int NodeCount = Degree + 1;
    private const int MaximumPicardIterations = 40;

    /// <summary>
    /// Truncation error (m) allowed per arc: the displacement that the highest retained harmonics
    /// of the acceleration would cause over one more arc.
    /// </summary>
    private const double ArcErrorToleranceM = 1e-6;

    /// <summary>
    /// Longest arc in units of √(r³/μ) at its lowest node. A periapsis between two nodes would
    /// still leave a node whose √(r³/μ) is about a tenth of the arc, so it cannot be missed.
    /// </summary>
    private const double MaximumArcInDynamicTimes = 1.5;

    /// <summary>
    /// Longest arc in units of (distance / relative speed) to any other body at its nearest node:
    /// a fly-by always spans several nodes.
    /// </summary>
    private const double MaximumArcInPassageTimes = 2.0;

    /// <summary>An osculating conic replaces the start state when it reproduces it to this fraction.</summary>
    private const double ConicRoundTripFraction = 1e-12;

    /// <summary>First arc length (s) tried about a body without gravity, which sets no time scale.</summary>
    private const double MasslessReferenceArcS = 3_600.0;

    private const double EventTimeToleranceS = 1e-3;

    /// <summary>
    /// Smallest tidal gradient 3μ/d³ (s⁻²) kept for the attitude: the angular acceleration it
    /// could cause is 10⁻⁴ of the error the coasting attitude integrator accepts
    /// (<see cref="CoastingAttitudeIntegrator.AngularRateErrorRatePerS"/>). Near Earth or the Moon
    /// it leaves the Earth, the Moon and the Sun; the planets are a hundred times below it.
    /// </summary>
    private const double SmallestTidalGradientPerS2 = 1e-15;

    /// <summary>T_k at the nodes for k ≤ Degree + 2, nodes in increasing time: x_j = −cos(πj/N).</summary>
    private static readonly double[] Basis = BuildBasis();

    private readonly List<CoastArc> _arcs = new();
    private readonly CoastField.Epoch[] _nodes;
    private readonly CoastField.Epoch _probe;
    private double _nextSpan = double.PositiveInfinity;

    internal CoastField Field { get; }

    /// <summary>
    /// The conic last handed out for this path (<see cref="Publish"/>). A vessel's path is valid
    /// while its orbital state is still this object; assigning or clearing it starts a new coast.
    /// </summary>
    internal OrbitalElements Published { get; private set; }

    /// <summary>
    /// Starts a coast from a reference-centred state. <paramref name="conic"/> is the conic that
    /// state came from, or null to osculate it here.
    /// </summary>
    internal CoastTrajectory(CoastField field, int reference, Vector3d position, Vector3d velocity,
        double time, OrbitalElements? conic = null)
    {
        Field = field;
        _nodes = new CoastField.Epoch[NodeCount];
        for (int j = 0; j < NodeCount; j++) _nodes[j] = field.NewEpoch();
        _probe = field.NewEpoch();
        Published = conic ?? OrbitalElements.FromStateVector(
            position, velocity, field.Body(reference).GM, field.Body(reference).Id, time);
        _arcs.Add(BuildArc(reference, position, velocity, time, Published, freshState: true));
    }

    /// <summary>False for the radial and exactly parabolic states whose elements cannot be propagated.</summary>
    internal static bool IsUsable(OrbitalElements conic) => !conic.IsRadial
        && (conic.Eccentricity < 1.0 ? conic.SemiMajorAxis > 0.0 : conic.Eccentricity > 1.0 && conic.SemiMajorAxis < 0.0);

    internal double Start => _arcs[0].Start;

    /// <summary>Time of surface contact, or +∞ when the path so far does not reach a surface.</summary>
    internal double Impact => _arcs[^1].Impact;

    /// <summary>Integrates the path up to <paramref name="time"/>, or to the surface if that comes first.</summary>
    internal void ExtendTo(double time)
    {
        while (_arcs[^1].End < time && double.IsPositiveInfinity(_arcs[^1].Impact)) AddArc();
    }

    private void AddArc()
    {
        var last = _arcs[^1];
        double start = last.End;
        var (position, velocity) = last.StateAt(start);
        int reference = last.Reference;
        OrbitalElements? conic = last.IsConic ? last.Conic : null;
        if (last.NextReference is { } next)
        {
            var (from, fromVelocity) = Field.StateAt(reference, start);
            var (to, toVelocity) = Field.StateAt(next, start);
            position += from - to;
            velocity += fromVelocity - toVelocity;
            reference = next;
            conic = null;
            _nextSpan = double.PositiveInfinity;
        }
        _arcs.Add(BuildArc(reference, position, velocity, start, conic, freshState: false));
    }

    /// <summary>Forgets the arcs that end before <paramref name="time"/>.</summary>
    internal void ForgetBefore(double time)
    {
        int keep = 0;
        while (keep < _arcs.Count - 1 && _arcs[keep].End < time) keep++;
        if (keep > 0) _arcs.RemoveRange(0, keep);
    }

    /// <summary>State relative to the reference body of that instant; the path must reach it.</summary>
    internal (int Reference, Vector3d Position, Vector3d Velocity) StateAt(double time)
    {
        var arc = ArcAt(time);
        var (position, velocity) = arc.StateAt(time);
        return (arc.Reference, position, velocity);
    }

    /// <summary>
    /// Fills <paramref name="sources"/> with the bodies whose tide can turn the vessel and its
    /// position relative to each at <paramref name="time"/>; returns how many there are. The body
    /// positions come from the arc's own nodes, so no ephemeris is read.
    /// </summary>
    internal int TidalSources(double time, Span<TidalSource> sources)
    {
        var arc = ArcAt(time);
        var position = arc.StateAt(time).Position;
        for (int i = 0; i < arc.Attractors.Length; i++)
            sources[i] = new(arc.Attractors[i].GM, position - arc.AttractorAt(i, time));
        return arc.Attractors.Length;
    }

    /// <summary>
    /// First time in [<paramref name="from"/>, <paramref name="to"/>] at which the path is below the
    /// altitude where off-rails forces act, or +∞. The path must reach <paramref name="to"/>.
    /// </summary>
    internal double ForceEnvelopeEntry(double from, double to)
    {
        foreach (var arc in _arcs)
        {
            if (arc.End < from || double.IsPositiveInfinity(arc.EnvelopeEntry)) continue;
            double entry = FirstBelow(arc, ForceEnvelopeAltitude(Field.Body(arc.Reference)),
                System.Math.Max(from, arc.EnvelopeEntry), arc.End);
            if (!double.IsPositiveInfinity(entry)) return entry <= to ? entry : double.PositiveInfinity;
        }
        return double.PositiveInfinity;
    }

    /// <summary>
    /// The first passage closest to <paramref name="body"/> inside its sphere of influence and the
    /// instant at which the path entered the sphere, or null when no approach begins before
    /// <paramref name="until"/>. A path that meets the surface on the way down answers with the
    /// contact.
    /// </summary>
    internal (double Time, double SphereEntry)? NextPeriapsis(int body, double until)
    {
        static double Climb(CoastArc arc, double time)
        {
            var (position, velocity) = arc.StateAt(time);
            return position.Dot(velocity);
        }

        double entry = double.NaN;
        for (int i = 0; ; i++)
        {
            if (i == _arcs.Count)
            {
                var last = _arcs[^1];
                bool approaching = last.Reference == body && Climb(last, last.End) < 0.0;
                if (last.End >= until && !approaching) return null;
                AddArc();
            }
            var arc = _arcs[i];
            if (arc.Reference != body)
            {
                if (!double.IsPositiveInfinity(arc.Impact)) return null;
                entry = double.NaN;
                continue;
            }
            if (double.IsNaN(entry)) entry = arc.Start;
            double falling = arc.Start, climbing = arc.End;
            if (Climb(arc, falling) < 0.0 && Climb(arc, climbing) >= 0.0)
            {
                while (climbing - falling > EventTimeToleranceS)
                {
                    double middle = 0.5 * (falling + climbing);
                    if (middle <= falling || middle >= climbing) break;
                    if (Climb(arc, middle) < 0.0) falling = middle; else climbing = middle;
                }
                return (climbing, entry);
            }
            if (!double.IsPositiveInfinity(arc.Impact)) return (arc.Impact, entry);
        }
    }

    /// <summary>The conic osculating the path at <paramref name="time"/>, which becomes <see cref="Published"/>.</summary>
    internal OrbitalElements Publish(double time)
    {
        var arc = ArcAt(time);
        if (arc.IsConic) return Published = arc.Conic!;
        var (position, velocity) = arc.StateAt(time);
        var body = Field.Body(arc.Reference);
        return Published = OrbitalElements.FromStateVector(position, velocity, body.GM, body.Id, time);
    }

    /// <summary>
    /// Altitude (m) of the centre of mass under which a coast needs off-rails physics
    /// (<see cref="Universe.RequiresOffRailsPhysics"/>): the top of the residual thermosphere, or
    /// 1 km over an airless body. The test there reads the vehicle's lowest point, so the limit
    /// sits inside it by more than a vehicle's length; the drag of that last kilometre of
    /// thermosphere is some 1e-10 m/s².
    /// </summary>
    private static double ForceEnvelopeAltitude(CelestialBody body) => body.Atmosphere is { } atmosphere
        ? System.Math.Max(atmosphere.MaxAltitude, atmosphere.ThermosphereTopAltitude) - 1_000.0
        : 900.0;

    private CoastArc ArcAt(double time)
    {
        for (int i = _arcs.Count - 1; i > 0; i--)
            if (_arcs[i].Start < time)
                return _arcs[i];
        return _arcs[0];
    }

    // ── One arc ───────────────────────────────────────────────────────────

    private CoastArc BuildArc(int reference, Vector3d position, Vector3d velocity, double start,
        OrbitalElements? conic, bool freshState)
    {
        var body = Field.Body(reference);
        bool sameConic = conic != null;
        conic ??= OrbitalElements.FromStateVector(position, velocity, body.GM, body.Id, start);
        var arc = new CoastArc(reference, body.GM, start, position, velocity);

        // A radial or exactly parabolic state has no usable conic: depart from a straight line.
        if (IsUsable(conic))
        {
            var (conicPosition, conicVelocity) = conic.GetStateAtTime(start, body.GM);
            var offset = position - conicPosition;
            var drift = velocity - conicVelocity;
            bool reproduces = offset.Magnitude <= ConicRoundTripFraction * position.Magnitude
                && drift.Magnitude <= ConicRoundTripFraction * velocity.Magnitude;
            if (offset.Magnitude <= 1e-6 * position.Magnitude && drift.Magnitude <= 1e-6 * velocity.Magnitude)
            {
                arc.Conic = conic;
                // The conversion to elements and back is only rounding on a fresh coast; between
                // arcs of a perturbed path the rounding is carried instead of dropped each time.
                if (!(freshState || sameConic) || !reproduces)
                {
                    arc.StartOffset = offset;
                    arc.StartDrift = drift;
                }
            }
        }

        Solve(arc, body);
        FitAttractors(arc);
        LocateEvents(arc, body);
        return arc;
    }

    /// <summary>Picard iteration on Chebyshev nodes, shrinking the arc until the error estimate passes.</summary>
    private void Solve(CoastArc arc, CelestialBody body)
    {
        Span<Vector3d> basePosition = stackalloc Vector3d[NodeCount];
        Span<Vector3d> baseAcceleration = stackalloc Vector3d[NodeCount];
        Span<Vector3d> departure = stackalloc Vector3d[NodeCount];
        Span<Vector3d> force = stackalloc Vector3d[NodeCount];
        Span<Vector3d> coefficients = stackalloc Vector3d[NodeCount];
        var velocitySeries = new Vector3d[NodeCount + 1];
        var positionSeries = new Vector3d[NodeCount + 2];

        double span = System.Math.Min(_nextSpan, MaximumArcInDynamicTimes * DynamicTime(arc.StartPosition, body));
        if (!double.IsFinite(span)) span = MasslessReferenceArcS;
        while (true)
        {
            if (!(span > 1e-3))
                throw new InvalidOperationException(
                    $"The coast near '{body.Id}' cannot be integrated at t = {arc.Start:R} s.");

            // The conic (or line) the arc departs from, and its own acceleration.
            double lowest = double.PositiveInfinity;
            for (int j = 0; j < NodeCount; j++)
            {
                basePosition[j] = arc.BaseAt(arc.Start + NodeTime(j, span)).Position;
                baseAcceleration[j] = arc.Conic == null ? Vector3d.Zero : PointMass(body.GM, basePosition[j]);
                lowest = System.Math.Min(lowest, basePosition[j].Magnitude);
            }
            double longest = MaximumArcInDynamicTimes * DynamicTime(lowest, body);
            if (span > longest * (1.0 + 1e-9))
            {
                span = System.Math.Max(longest, 0.25 * span);
                continue;
            }

            for (int j = 0; j < NodeCount; j++)
                Field.Sample(_nodes[j], arc.Reference, arc.Start + NodeTime(j, span));
            longest = LongestPassage(basePosition, arc, span);
            if (span > longest * (1.0 + 1e-9))
            {
                span = System.Math.Max(longest, 0.1 * span);
                continue;
            }

            for (int j = 0; j < NodeCount; j++)
                departure[j] = arc.StartOffset + arc.StartDrift * NodeTime(j, span);
            bool converged = false, perturbed = false;
            for (int iteration = 0; iteration < MaximumPicardIterations && !converged; iteration++)
            {
                perturbed = arc.StartOffset != Vector3d.Zero || arc.StartDrift != Vector3d.Zero;
                for (int j = 0; j < NodeCount; j++)
                {
                    force[j] = Field.Acceleration(_nodes[j], basePosition[j] + departure[j]) - baseAcceleration[j];
                    perturbed |= force[j] != Vector3d.Zero;
                }
                if (!perturbed) break;
                Fit(force, coefficients);
                Integrate(coefficients, 0.5 * span, arc.StartDrift, velocitySeries);
                Integrate(velocitySeries, 0.5 * span, arc.StartOffset, positionSeries);
                double change = 0.0, size = 0.0;
                for (int j = 0; j < NodeCount; j++)
                {
                    var next = Vector3d.Zero;
                    for (int k = 0; k < positionSeries.Length; k++) next += positionSeries[k] * Basis[k * NodeCount + j];
                    change = System.Math.Max(change, (next - departure[j]).Magnitude);
                    size = System.Math.Max(size, next.Magnitude);
                    departure[j] = next;
                }
                if (!double.IsFinite(change)) break;
                converged = change <= 0.1 * ArcErrorToleranceM + 1e-14 * size;
            }

            if (!perturbed)
            {
                arc.SetSolution(span, null, null);
                _nextSpan = double.PositiveInfinity;
                return;
            }
            if (!converged)
            {
                span *= 0.5;
                continue;
            }
            // The line of a radial fall knows nothing of the body: check the arc on the path itself.
            lowest = double.PositiveInfinity;
            for (int j = 0; j < NodeCount; j++)
                lowest = System.Math.Min(lowest, (basePosition[j] + departure[j]).Magnitude);
            longest = MaximumArcInDynamicTimes * DynamicTime(lowest, body);
            if (arc.Conic == null && span > longest * (1.0 + 1e-9))
            {
                span = System.Math.Max(longest, 0.25 * span);
                continue;
            }

            double tail = System.Math.Max(coefficients[Degree].Magnitude, coefficients[Degree - 1].Magnitude);
            double error = tail * span * span / (4.0 * Degree);
            double scale = 0.9 * System.Math.Pow(ArcErrorToleranceM / System.Math.Max(error, 1e-300), 1.0 / NodeCount);
            if (error > ArcErrorToleranceM)
            {
                span *= System.Math.Clamp(scale, 0.1, 0.9);
                continue;
            }
            arc.SetSolution(span, positionSeries, velocitySeries);
            _nextSpan = span * System.Math.Clamp(scale, 0.5, 2.0);
            return;
        }
    }

    /// <summary>Series of every body that matters to the vessel's attitude, from the nodes just solved.</summary>
    private void FitAttractors(CoastArc arc)
    {
        Span<Vector3d> positions = stackalloc Vector3d[NodeCount];
        var attractors = new List<(double, Vector3d[]?)>(3);
        for (int i = 0; i < Field.BodyCount; i++)
        {
            double gm = Field.Body(i).GM;
            if (i == arc.Reference)
            {
                if (gm != 0.0) attractors.Add((gm, null));
                continue;
            }
            double nearest = double.PositiveInfinity;
            for (int j = 0; j < NodeCount; j++)
            {
                positions[j] = _nodes[j].Bodies[i].Position;
                nearest = System.Math.Min(nearest,
                    (arc.StateAt(arc.Start + NodeTime(j, arc.Span)).Position - positions[j]).Magnitude);
            }
            if (3.0 * gm < SmallestTidalGradientPerS2 * nearest * nearest * nearest) continue;
            var series = new Vector3d[NodeCount];
            Fit(positions, series);
            attractors.Add((gm, series));
        }
        arc.Attractors = attractors.ToArray();
    }

    private double LongestPassage(ReadOnlySpan<Vector3d> path, CoastArc arc, double span)
    {
        double longest = double.PositiveInfinity;
        for (int i = 0; i < Field.BodyCount; i++)
        {
            if (i == arc.Reference || Field.Body(i).GM == 0.0) continue;
            double nearest = double.PositiveInfinity;
            for (int j = 0; j < NodeCount; j++)
                nearest = System.Math.Min(nearest, (path[j] - _nodes[j].Bodies[i].Position).Magnitude);
            var travelled = path[Degree] - path[0] - (_nodes[Degree].Bodies[i].Position - _nodes[0].Bodies[i].Position);
            double speed = System.Math.Max(travelled.Magnitude / span,
                (arc.StartVelocity - _nodes[0].Velocity[i]).Magnitude);
            longest = System.Math.Min(longest, MaximumArcInPassageTimes * nearest / speed);
        }
        return longest;
    }

    // ── Events on an arc ──────────────────────────────────────────────────

    private void LocateEvents(CoastArc arc, CelestialBody body)
    {
        double before = arc.Start;
        for (int j = 1; j < NodeCount; j++)
        {
            double time = arc.Start + NodeTime(j, arc.Span);
            if (Field.Dominant(_nodes[j], arc.StateAt(time).Position) != arc.Reference)
            {
                double inside = before, outside = time;
                while (outside - inside > EventTimeToleranceS)
                {
                    double middle = 0.5 * (inside + outside);
                    if (middle <= inside || middle >= outside) break;
                    if (DominantOn(arc, middle) == arc.Reference) inside = middle; else outside = middle;
                }
                arc.End = outside;
                arc.NextReference = DominantOn(arc, outside);
                break;
            }
            before = time;
        }

        arc.EnvelopeEntry = FirstBelow(arc, ForceEnvelopeAltitude(body), arc.Start, arc.End);
        if (double.IsPositiveInfinity(arc.EnvelopeEntry)) return;
        arc.Impact = FirstBelow(arc, 0.0, arc.EnvelopeEntry, arc.End);
        if (arc.Impact <= arc.End) (arc.End, arc.NextReference) = (arc.Impact, null);
    }

    private int DominantOn(CoastArc arc, double time)
    {
        Field.Sample(_probe, arc.Reference, time);
        return Field.Dominant(_probe, arc.StateAt(time).Position);
    }

    /// <summary>
    /// First time in the interval at which the arc is below an altitude, or +∞. An interval is
    /// skipped only when the arc is too slow to reach that altitude within it.
    /// </summary>
    private double FirstBelow(CoastArc arc, double threshold, double from, double to)
    {
        var body = _probe.Bodies[arc.Reference];
        body.Position = Vector3d.Zero;
        (double Height, double Speed) At(double time)
        {
            body.StateTime = time;
            var (position, velocity) = arc.StateAt(time);
            return (body.GetAltitude(position) - threshold, velocity.Magnitude);
        }

        double Search(double t0, (double Height, double Speed) a, double t1, (double Height, double Speed) b)
        {
            if (a.Height < 0.0) return t0;
            double interval = t1 - t0;
            // Twice the faster end bounds the speed inside: an arc covers at most a radian or so.
            double reach = System.Math.Max(a.Speed, b.Speed) * interval;
            if (System.Math.Min(a.Height, b.Height) > reach) return double.PositiveInfinity;
            double middle = 0.5 * (t0 + t1);
            if (interval <= EventTimeToleranceS || interval <= 1.0 && b.Height >= 0.0 || middle <= t0 || middle >= t1)
                return b.Height < 0.0 ? t1 : double.PositiveInfinity;
            var m = At(middle);
            double first = Search(t0, a, middle, m);
            return first < double.PositiveInfinity ? first : Search(middle, m, t1, b);
        }

        return from > to ? double.PositiveInfinity : Search(from, At(from), to, At(to));
    }

    // ── Chebyshev machinery ───────────────────────────────────────────────

    private static double NodeTime(int j, double span) =>
        j == Degree ? span : 0.5 * span * (1.0 + Basis[NodeCount + j]);

    private static double[] BuildBasis()
    {
        var basis = new double[(NodeCount + 2) * NodeCount];
        for (int k = 0; k < NodeCount + 2; k++)
            for (int j = 0; j < NodeCount; j++)
                basis[k * NodeCount + j] = System.Math.Cos(System.Math.PI * k * (Degree - j) / Degree);
        return basis;
    }

    /// <summary>Chebyshev coefficients of the degree-N interpolant through the node values.</summary>
    private static void Fit(ReadOnlySpan<Vector3d> values, Span<Vector3d> coefficients)
    {
        for (int k = 0; k < NodeCount; k++)
        {
            var sum = (values[0] * Basis[k * NodeCount] + values[Degree] * Basis[k * NodeCount + Degree]) * 0.5;
            for (int j = 1; j < Degree; j++) sum += values[j] * Basis[k * NodeCount + j];
            coefficients[k] = sum * (k == 0 || k == Degree ? 1.0 / Degree : 2.0 / Degree);
        }
    }

    /// <summary>Series of the antiderivative that takes the value <paramref name="initial"/> at x = −1.</summary>
    private static void Integrate(ReadOnlySpan<Vector3d> series, double halfSpan, Vector3d initial, Span<Vector3d> result)
    {
        var atStart = Vector3d.Zero;
        for (int k = 1; k <= series.Length; k++)
        {
            var below = k == 1 ? series[0] * 2.0 : series[k - 1];
            var above = k + 1 < series.Length ? series[k + 1] : Vector3d.Zero;
            result[k] = (below - above) * (halfSpan / (2.0 * k));
            atStart += (k & 1) == 0 ? result[k] : -result[k];
        }
        result[0] = initial - atStart;
    }

    /// <summary>The point-mass term exactly as <see cref="Environment.ZonalJ2Gravity"/> evaluates it.</summary>
    private static Vector3d PointMass(double gm, Vector3d position)
    {
        double distanceSquared = position.MagnitudeSquared;
        return distanceSquared < 1.0 ? Vector3d.Zero : position.Normalized * (-gm / distanceSquared);
    }

    private static double DynamicTime(Vector3d position, CelestialBody body) => DynamicTime(position.Magnitude, body);

    private static double DynamicTime(double radius, CelestialBody body) =>
        System.Math.Sqrt(radius * radius * radius / body.GM);
}

/// <summary>An attracting body and the vessel's centre of mass relative to it, inertial axes.</summary>
internal readonly record struct TidalSource(double GM, Vector3d Separation);

/// <summary>One arc of a <see cref="CoastTrajectory"/>, readable at any instant between its ends.</summary>
internal sealed class CoastArc(int reference, double gm, double start, Vector3d startPosition, Vector3d startVelocity)
{
    private Vector3d[]? _position, _velocity;

    internal int Reference { get; } = reference;
    internal double Start { get; } = start;
    internal Vector3d StartPosition { get; } = startPosition;
    internal Vector3d StartVelocity { get; } = startVelocity;

    /// <summary>The conic the arc departs from, or null when it departs from a straight line.</summary>
    internal OrbitalElements? Conic { get; set; }
    internal Vector3d StartOffset { get; set; }
    internal Vector3d StartDrift { get; set; }

    /// <summary>Length (s) of the solved interval; the arc itself may end earlier at an event.</summary>
    internal double Span { get; private set; }
    internal double End { get; set; }

    /// <summary>Body whose sphere of influence begins at <see cref="End"/>, if one does.</summary>
    internal int? NextReference { get; set; }
    internal double EnvelopeEntry { get; set; } = double.PositiveInfinity;
    internal double Impact { get; set; } = double.PositiveInfinity;

    /// <summary>True when nothing perturbs the arc: the conic is the path.</summary>
    internal bool IsConic => Conic != null && _position == null;

    /// <summary>Bodies whose tide matters here and the series of their positions; the reference has none.</summary>
    internal (double GM, Vector3d[]? Series)[] Attractors { get; set; } = [];

    internal Vector3d AttractorAt(int index, double time) => Attractors[index].Series is { } series
        ? Clenshaw(series, 2.0 * (time - Start) / Span - 1.0)
        : Vector3d.Zero;

    internal void SetSolution(double span, Vector3d[]? position, Vector3d[]? velocity)
    {
        Span = span;
        End = Start + span;
        (_position, _velocity) = (position, velocity);
    }

    internal (Vector3d Position, Vector3d Velocity) BaseAt(double time) => Conic != null
        ? Conic.GetStateAtTime(time, gm)
        : (StartPosition + StartVelocity * (time - Start), StartVelocity);

    internal (Vector3d Position, Vector3d Velocity) StateAt(double time)
    {
        var (position, velocity) = BaseAt(time);
        if (_position == null) return (position, velocity);
        double x = 2.0 * (time - Start) / Span - 1.0;
        return (position + Clenshaw(_position, x), velocity + Clenshaw(_velocity!, x));
    }

    private static Vector3d Clenshaw(Vector3d[] series, double x)
    {
        Vector3d b1 = Vector3d.Zero, b2 = Vector3d.Zero;
        for (int k = series.Length - 1; k >= 1; k--) (b1, b2) = (b1 * (2.0 * x) - b2 + series[k], b1);
        return b1 * x - b2 + series[0];
    }
}
