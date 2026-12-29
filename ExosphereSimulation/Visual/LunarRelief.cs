namespace Exosphere.Simulation.Visual;

using Exosphere.Simulation.Math;
using SysMath = System.Math;

/// <summary>
/// Drawn craters of the Moon below the resolution of its map. Their number per size follows the counts of a
/// mare in small-crater equilibrium, and each one always lies at the same place of the body. The physics keeps
/// its smooth sphere: craters that would reach the ground where a vehicle comes down are left out.
/// </summary>
public static class LunarRelief
{
    // Minton et al. (2019), Icarus 326, 63, https://arxiv.org/abs/1902.07746 : counts at the Apollo 15 mare.
    /// <summary>Craters in equilibrium: more than this over r² per m² are larger than radius r.</summary>
    public const double EquilibriumCoefficient = 0.0084;
    /// <summary>Production of craters since the mare formed: this over r^slope per m².</summary>
    public const double ProductionCoefficient = 4.3;
    public const double ProductionSlope = 3.2;
    // Mahanti et al. (2018), Icarus 299, 475: 99 % of the small craters are this deep per diameter, 0.1 or less on average.
    public const double ShallowestDepthRatio = 0.04;
    public const double DeepestDepthRatio = 0.17;
    /// <summary>Rim above the plain per depth: 0.036 D over 0.196 D, Pike (1977).</summary>
    public const double RimPerDepth = 0.036 / 0.196;
    /// <summary>The blanket around a crater is drawn out to this many radii.</summary>
    public const double BlanketRadii = 2.5;
    /// <summary>The map of the Moon has 2.7 km per pixel at the equator, so it shows what is larger.</summary>
    public const double LargestDiameterM = 4096.0;

    public readonly record struct Crater(double X, double Z, double DiameterM, double DepthRatio);

    /// <summary>Craters wider than a diameter, per square metre.</summary>
    public static double CumulativeDensity(double diameterM)
    {
        double r = 0.5 * diameterM;
        return SysMath.Min(EquilibriumCoefficient / (r * r), ProductionCoefficient * SysMath.Pow(r, -ProductionSlope));
    }

    private static double DiameterForDensity(double density) => 2.0 * SysMath.Min(
        SysMath.Sqrt(EquilibriumCoefficient / density), SysMath.Pow(ProductionCoefficient / density, 1.0 / ProductionSlope));

    /// <summary>Height over the plain at a distance from the centre.</summary>
    public static double ProfileM(double distanceM, double diameterM, double depthRatio)
    {
        double x = 2.0 * distanceM / diameterM;
        double depth = depthRatio * diameterM, rim = RimPerDepth * depth;
        if (x <= 1.0) return rim - depth * (1.0 - x * x);
        return x >= BlanketRadii ? 0.0 : rim / (x * x * x) * (BlanketRadii - x) / (BlanketRadii - 1.0);
    }

    /// <summary>
    /// Craters from a smallest diameter (a power of two) up that touch a square tangent to the body at
    /// <paramref name="centre"/>, in metres along <paramref name="axisX"/> and <paramref name="axisZ"/>.
    /// All directions are body-fixed. Nothing reaches within <paramref name="clearRadiusM"/> of <paramref name="clearing"/>.
    /// </summary>
    public static List<Crater> CratersAround(Vector3d centre, Vector3d axisX, Vector3d axisZ, double halfWidthM,
        double smallestDiameterM, double bodyRadiusM, Vector3d? clearing = null, double clearRadiusM = 0.0)
    {
        var found = new List<Crater>();
        Vector3d origin = centre * bodyRadiusM;
        for (double smallest = smallestDiameterM; smallest < LargestDiameterM; smallest *= 2.0)
        {
            // Points of a space lattice inside a shell as thick as one cell, moved onto the sphere.
            double cell = 8.0 * smallest;
            double most = CumulativeDensity(smallest), least = CumulativeDensity(2.0 * smallest);
            double expected = (most - least) * cell * cell;
            double reach = halfWidthM * SysMath.Sqrt(2.0) + BlanketRadii * smallest;
            int octave = (int)SysMath.Round(SysMath.Log2(smallest));
            // Walk along the axis of space that runs closest to the vertical.
            double ax = SysMath.Abs(centre.X), ay = SysMath.Abs(centre.Y), az = SysMath.Abs(centre.Z);
            int vertical = ax >= ay && ax >= az ? 0 : ay >= az ? 1 : 2;
            double originA = vertical == 0 ? origin.Y : origin.X, originB = vertical == 2 ? origin.Y : origin.Z;
            double sign = SysMath.Sign(vertical == 0 ? origin.X : vertical == 1 ? origin.Y : origin.Z);
            long fromA = (long)SysMath.Floor((originA - reach) / cell), toA = (long)SysMath.Floor((originA + reach) / cell);
            long fromB = (long)SysMath.Floor((originB - reach) / cell), toB = (long)SysMath.Floor((originB + reach) / cell);
            for (long a = fromA; a <= toA; a++)
            for (long b = fromB; b <= toB; b++)
            {
                double midA = (a + 0.5) * cell, midB = (b + 0.5) * cell;
                double squared = bodyRadiusM * bodyRadiusM - midA * midA - midB * midB;
                if (squared <= 0.0) continue;
                long middle = (long)SysMath.Floor(sign * SysMath.Sqrt(squared) / cell);
                for (long c = middle - 4; c <= middle + 4; c++)
                {
                    var (i, j, k) = vertical == 0 ? (c, a, b) : vertical == 1 ? (a, c, b) : (a, b, c);
                    ulong seed = Mix((ulong)(i * 73856093L) ^ (ulong)(j * 19349663L) ^ (ulong)(k * 83492791L)
                        ^ ((ulong)(octave + 64) << 57));
                    // Poisson number of craters in the cell.
                    double limit = SysMath.Exp(-expected), product = Next(ref seed);
                    for (; product > limit; product *= Next(ref seed))
                    {
                        var place = new Vector3d(i + Next(ref seed), j + Next(ref seed), k + Next(ref seed)) * cell;
                        double size = Next(ref seed), age = Next(ref seed);
                        double distance = place.Magnitude;
                        if (SysMath.Abs(distance - bodyRadiusM) > 0.5 * cell) continue;
                        place *= bodyRadiusM / distance;
                        double diameter = DiameterForDensity(least + size * (most - least));
                        double blanket = 0.5 * BlanketRadii * diameter;
                        Vector3d offset = place - origin;
                        double x = offset.Dot(axisX), z = offset.Dot(axisZ);
                        if (SysMath.Abs(x) > halfWidthM + blanket || SysMath.Abs(z) > halfWidthM + blanket) continue;
                        if (clearing is { } site && (place - site * bodyRadiusM).Magnitude < blanket + clearRadiusM) continue;
                        // Few are fresh: squaring puts the mean at 0.083 of the diameter.
                        found.Add(new Crater(x, z, diameter,
                            ShallowestDepthRatio + (DeepestDepthRatio - ShallowestDepthRatio) * age * age));
                    }
                }
            }
        }
        return found;
    }

    /// <summary>Craters of a square that repeats in both directions, for the sizes below those of a level.</summary>
    public static List<Crater> RepeatingCraters(double widthM, double smallestDiameterM, double largestDiameterM, ulong seed)
    {
        double most = CumulativeDensity(smallestDiameterM), least = CumulativeDensity(largestDiameterM);
        var craters = new List<Crater>();
        for (int i = (int)SysMath.Round((most - least) * widthM * widthM); i > 0; i--)
        {
            double x = Next(ref seed) * widthM, z = Next(ref seed) * widthM;
            double diameter = DiameterForDensity(least + Next(ref seed) * (most - least)), age = Next(ref seed);
            craters.Add(new Crater(x, z, diameter,
                ShallowestDepthRatio + (DeepestDepthRatio - ShallowestDepthRatio) * age * age));
        }
        return craters;
    }

    private static ulong Mix(ulong x)
    {
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    /// <summary>SplitMix64, in (0, 1).</summary>
    private static double Next(ref ulong state)
    {
        state += 0x9E3779B97F4A7C15UL;
        return ((Mix(state) >> 11) + 0.5) * (1.0 / (1UL << 53));
    }
}
