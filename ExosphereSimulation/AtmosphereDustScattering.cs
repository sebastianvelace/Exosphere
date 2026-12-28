using Exosphere.Simulation.Math;

namespace Exosphere.Simulation;

/// <summary>
/// Light scattered more than once by a dusty sky, where most of the light away from the Sun has
/// turned several times. Successive orders on discrete directions, for a plane layer whose
/// sunlight and view paths keep the length they have in the spherical atmosphere. Light turned by
/// the narrow forward lobe of <see cref="MiePhaseLobes"/> keeps its direction inside the solver;
/// the glow it leaves around the Sun is added in the small-angle limit. The ground
/// is black, as in the other tables.
/// </summary>
internal sealed class AtmosphereDustScattering
{
    private const int Polar = 8;       // directions per hemisphere
    private const int Azimuths = 12;   // from towards the Sun to away from it
    private const int Orders = 12;
    private const int Lobes = 6;       // turns inside the forward lobe

    // Gauss-Legendre rule on (0, 1).
    private static readonly double[] Cosines =
        [0.0198550718, 0.1016667613, 0.2372337950, 0.4082826788, 0.5917173212, 0.7627662050, 0.8983332387, 0.9801449282];
    private static readonly double[] Weights =
        [0.0506142681, 0.1111905172, 0.1568533229, 0.1813418917, 0.1813418917, 0.1568533229, 0.1111905172, 0.0506142681];

    private readonly double _forward, _forwardAnisotropy, _wideAnisotropy;
    private readonly double _scattering;   // single-scattering albedo
    private readonly double _reduced;      // extinction left once the forward lobe goes straight on
    private readonly double[] _depth;      // vertical optical depth above each level, ground first
    private readonly double[] _stretch;    // slant path over vertical path, per polar direction
    private readonly double[] _turn;       // wide-lobe redistribution between directions

    private AtmosphereDustScattering(
        double forward, double forwardAnisotropy, double wideAnisotropy,
        double scattering, double[] depth, double[] stretch)
    {
        (_forward, _forwardAnisotropy, _wideAnisotropy) = (forward, forwardAnisotropy, wideAnisotropy);
        (_scattering, _depth, _stretch) = (scattering, depth, stretch);
        _reduced = 1.0 - forward * scattering;
        _turn = BuildTurn(wideAnisotropy);
    }

    /// <summary>
    /// Fills the values of an <see cref="AtmosphereAngularMultipleScatteringLut"/>: radiance over
    /// solar irradiance of the orders above the first.
    /// </summary>
    public static Vector3d[] Build(
        AtmosphereOptics optics,
        Func<double, Vector3d> verticalDepth,
        Func<double, double, Vector3d> slantDepth,
        double planetRadius, double topAltitude,
        int width, int solarHeight, int viewHeight, int muWidth)
    {
        // Every altitude of the table is a level, with one more between each pair.
        int levels = 2 * width - 1;
        var depths = new Vector3d[levels];
        var beams = new Vector3d[levels * solarHeight];
        for (int level = 0; level < levels; level++)
        {
            double altitude = topAltitude * AtmosphereTransmittanceLut.CoordinateValue(level, levels);
            depths[level] = verticalDepth(altitude);
            for (int sun = 0; sun < solarHeight; sun++)
                beams[level * solarHeight + sun] = SunDepth(slantDepth, planetRadius, altitude,
                    AtmosphereTransmittanceLut.SolarElevationSin(sun, solarHeight));
        }
        var slants = new Vector3d[Polar];
        for (int i = 0; i < Polar; i++) slants[i] = slantDepth(0.0, Cosines[i]);

        var values = new Vector3d[width * solarHeight * viewHeight * muWidth];
        var phase = optics.MiePhase!;
        for (int band = 0; band < 3; band++)
        {
            double rayleigh = Band(optics.RayleighScattering, band) * optics.RayleighScaleHeight;
            double mie = Band(optics.MieScattering, band) * optics.MieScaleHeight;
            double lost = Band(optics.MieAbsorption, band) * optics.MieScaleHeight;
            // The little light the gas scatters goes with the wide lobe.
            var solver = new AtmosphereDustScattering(
                Band(phase.ForwardFraction, band) * mie / (mie + rayleigh),
                Band(phase.ForwardAnisotropy, band), Band(phase.WideAnisotropy, band),
                (mie + rayleigh) / (mie + rayleigh + lost),
                depths.Select(d => Band(d, band)).ToArray(),
                slants.Select(s => Band(s, band) / System.Math.Max(Band(depths[0], band), 1e-12)).ToArray());
            for (int sun = 0; sun < solarHeight; sun++)
            {
                double solarSin = AtmosphereTransmittanceLut.SolarElevationSin(sun, solarHeight);
                var beam = new double[levels];
                for (int level = 0; level < levels; level++)
                    beam[level] = Band(beams[level * solarHeight + sun], band);
                var field = solver.Solve(beam, solarSin);
                for (int mu = 0; mu < muWidth; mu++)
                for (int view = 0; view < viewHeight; view++)
                {
                    double cosine = AtmosphereAngularMultipleScatteringLut.ViewCosine(view, viewHeight);
                    double viewSun = AtmosphereAngularMultipleScatteringLut.MuCosine(mu, muWidth);
                    var ray = solver.AlongView(field, beam, solarSin, System.Math.Max(System.Math.Abs(cosine), 0.01), viewSun);
                    // Entries under the horizon only serve to interpolate down to it.
                    var horizon = cosine < 0.0 ? solver.AlongView(field, beam, solarSin, 0.01, viewSun) : ray;
                    for (int x = 0; x < width; x++)
                    {
                        double value = System.Math.Max(2.0 * horizon[2 * x] - ray[2 * x], 0.0);
                        int index = (((mu * viewHeight) + view) * solarHeight + sun) * width + x;
                        values[index] += band == 0 ? new Vector3d(value, 0, 0)
                            : band == 1 ? new Vector3d(0, value, 0) : new Vector3d(0, 0, value);
                    }
                }
            }
        }
        return values;
    }

    /// <summary>Depth of the air towards the Sun, which can stand under the local horizontal.</summary>
    private static Vector3d SunDepth(
        Func<double, double, Vector3d> slantDepth, double planetRadius, double altitude, double solarSin)
    {
        const double level = 1e-6;
        if (solarSin > 0.0) return slantDepth(altitude, solarSin);
        double lowest = (planetRadius + altitude) * System.Math.Sqrt(1.0 - solarSin * solarSin) - planetRadius;
        return lowest < 0.0 ? new Vector3d(1e6, 1e6, 1e6)
            : slantDepth(lowest, level) * 2.0 - slantDepth(altitude, System.Math.Max(-solarSin, level));
    }

    /// <summary>Radiance of scattered light per level and direction, sky directions first, with the
    /// forward lobe taken as light that goes straight on.</summary>
    private double[][] Solve(double[] beam, double solarSin)
    {
        const int directions = 2 * Polar * Azimuths;
        int levels = _depth.Length;
        double albedo = (1.0 - _forward) * _scattering / _reduced;
        var first = new double[levels][];
        var total = new double[levels][];
        for (int level = 0; level < levels; level++)
        {
            double light = System.Math.Exp(-beam[level] * _reduced);
            first[level] = new double[directions];
            for (int d = 0; d < directions; d++)
                first[level][d] = albedo * light * Lobe(_wideAnisotropy,
                    ViewSunCosine(Cosine(d), Azimuth(d), solarSin));
            total[level] = (double[])first[level].Clone();
        }

        var radiance = new double[levels][];
        for (int level = 0; level < levels; level++) radiance[level] = new double[directions];
        for (int order = 0; order < Orders; order++)
        {
            // Directions are those of the view: the sky half carries light coming down.
            for (int d = 0; d < directions / 2; d++)
            {
                radiance[levels - 1][d] = 0.0;
                for (int level = levels - 2; level >= 0; level--)
                    radiance[level][d] = Step(radiance[level + 1][d], total[level + 1][d], total[level][d], level, _stretch[d / Azimuths] * _reduced);
            }
            for (int d = directions / 2; d < directions; d++)
            {
                radiance[0][d] = 0.0;
                for (int level = 1; level < levels; level++)
                    radiance[level][d] = Step(radiance[level - 1][d], total[level - 1][d], total[level][d], level - 1, _stretch[d / Azimuths - Polar] * _reduced);
            }
            for (int level = 0; level < levels; level++)
            for (int d = 0; d < directions; d++)
            {
                double gathered = 0.0;
                for (int from = 0; from < directions; from++)
                    gathered += _turn[d * directions + from] * radiance[level][from];
                total[level][d] = first[level][d] + albedo * gathered;
            }
        }
        return radiance;
    }

    /// <summary>Radiance above the first order seen from every level along one view.</summary>
    private double[] AlongView(double[][] radiance, double[] beam, double solarSin, double cosine, double viewSun)
    {
        const int directions = 2 * Polar * Azimuths;
        int levels = _depth.Length;
        double span = System.Math.Sqrt((1.0 - cosine * cosine) * System.Math.Max(1.0 - solarSin * solarSin, 0.0));
        double azimuth = System.Math.Acos(span > 1e-9
            ? System.Math.Clamp((viewSun - cosine * solarSin) / span, -1.0, 1.0) : 0.0);
        double mu = ViewSunCosine(cosine, azimuth, solarSin);
        double stretch = Stretch(cosine);
        double albedo = (1.0 - _forward) * _scattering / _reduced;

        var turn = new double[directions];
        FillTurn(_wideAnisotropy, cosine, azimuth, turn);
        double wide = Lobe(_wideAnisotropy, mu);
        var diffuse = new double[levels];
        var once = new double[levels];
        var glow = new double[levels];
        for (int level = 0; level < levels; level++)
        {
            double gathered = 0.0;
            for (int from = 0; from < directions; from++) gathered += turn[from] * radiance[level][from];
            diffuse[level] = albedo * (gathered + wide * System.Math.Exp(-beam[level] * _reduced));
            double light = System.Math.Exp(-beam[level]);
            once[level] = (1.0 - _forward) * _scattering * wide * light;
            // The angle of the entry even where no azimuth has it, to interpolate next to the Sun.
            double turns = 1.0, anisotropy = _forwardAnisotropy;
            for (int n = 1; n < Lobes; n++)
            {
                turns *= beam[level] * _forward * _scattering / n;
                anisotropy *= _forwardAnisotropy;
                glow[level] += _forward * _scattering * light * turns * Lobe(anisotropy, viewSun);
            }
        }

        var result = new double[levels];
        double all = 0.0, single = 0.0, forward = 0.0;
        for (int level = levels - 2; level >= 0; level--)
        {
            all = Step(all, diffuse[level + 1], diffuse[level], level, stretch * _reduced);
            single = Step(single, once[level + 1], once[level], level, stretch);
            forward = Step(forward, glow[level + 1], glow[level], level, stretch);
            result[level] = System.Math.Max(all - single, 0.0) + forward;
        }
        return result;
    }

    /// <summary>Radiance after the layer over <paramref name="lower"/>, with a linear source.</summary>
    private double Step(double entering, double sourceIn, double sourceOut, int lower, double stretch)
    {
        double depth = System.Math.Max(_depth[lower] - _depth[lower + 1], 0.0) * stretch;
        if (depth < 1e-9) return entering;
        double through = System.Math.Exp(-depth);
        double tail = (1.0 - through) / depth;
        return entering * through + sourceIn * (tail - through) + sourceOut * (1.0 - tail);
    }

    private double Stretch(double cosine)
    {
        if (cosine <= Cosines[0]) return _stretch[0];
        for (int i = 1; i < Polar; i++)
        {
            if (cosine > Cosines[i]) continue;
            double t = (cosine - Cosines[i - 1]) / (Cosines[i] - Cosines[i - 1]);
            return 1.0 / ((1.0 - t) / _stretch[i - 1] + t / _stretch[i]);
        }
        return 1.0 / cosine;
    }

    private static double[] BuildTurn(double anisotropy)
    {
        const int directions = 2 * Polar * Azimuths;
        var turn = new double[directions * directions];
        var row = new double[directions];
        for (int d = 0; d < directions; d++)
        {
            FillTurn(anisotropy, Cosine(d), Azimuth(d), row);
            row.CopyTo(turn, d * directions);
        }
        return turn;
    }

    /// <summary>Share of the light of every direction that turns into this one. The shares are
    /// scaled so that the discrete directions neither lose light nor make it.</summary>
    private static void FillTurn(double anisotropy, double cosine, double azimuth, double[] row)
    {
        double sum = 0.0, sine = System.Math.Sqrt(1.0 - cosine * cosine);
        for (int from = 0; from < row.Length; from++)
        {
            double other = Cosine(from), across = sine * System.Math.Sqrt(1.0 - other * other);
            // Both halves of the azimuth circle hold the same light.
            row[from] = 0.5 * Weights[from / Azimuths % Polar] * 2.0 * System.Math.PI / Azimuths
                * (Lobe(anisotropy, cosine * other + across * System.Math.Cos(azimuth - Azimuth(from)))
                    + Lobe(anisotropy, cosine * other + across * System.Math.Cos(azimuth + Azimuth(from))));
            sum += row[from];
        }
        for (int from = 0; from < row.Length; from++) row[from] /= sum;
    }

    private static double Cosine(int direction)
    {
        int polar = direction / Azimuths;
        return polar < Polar ? Cosines[polar] : -Cosines[polar - Polar];
    }

    private static double Azimuth(int direction) =>
        (direction % Azimuths + 0.5) * System.Math.PI / Azimuths;

    private static double ViewSunCosine(double cosine, double azimuth, double solarSin) =>
        cosine * solarSin + System.Math.Cos(azimuth)
            * System.Math.Sqrt((1.0 - cosine * cosine) * System.Math.Max(1.0 - solarSin * solarSin, 0.0));

    /// <summary>Phase function of one lobe per steradian.</summary>
    private static double Lobe(double anisotropy, double mu) =>
        AtmosphereOptics.CornetteShanksGain(anisotropy, mu) / (4.0 * System.Math.PI);

    private static double Band(Vector3d v, int band) => band == 0 ? v.X : band == 1 ? v.Y : v.Z;
}
