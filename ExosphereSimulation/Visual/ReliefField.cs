namespace Exosphere.Simulation.Visual;

using SysMath = System.Math;

/// <summary>
/// Square raster of drawn ground: height, brightness, and what the Sun reaches. Column i and row j are centred at
/// (i + ½ − N/2) and (j + ½ − N/2) texels; a repeating field counts from its corner instead.
/// </summary>
public sealed class ReliefField(int size, double texelM, bool repeats)
{
    public int Size { get; } = size;
    public double TexelM { get; } = texelM;
    public float[] HeightM { get; } = new float[size * size];
    /// <summary>Brightness against the map: young craters lie in bright ejecta.</summary>
    public float[] Albedo { get; } = new float[size * size];
    /// <summary>Share of the Sun that no other ground hides.</summary>
    public float[] Lit { get; } = new float[size * size];

    private double Origin => repeats ? 0.0 : 0.5 * Size * TexelM;

    public void Stamp(IEnumerable<LunarRelief.Crater> craters)
    {
        System.Array.Fill(Albedo, 1f);
        foreach (var crater in craters)
        {
            double radius = 0.5 * crater.DiameterM, reach = LunarRelief.BlanketRadii * radius;
            double column = (crater.X + Origin) / TexelM - 0.5, row = (crater.Z + Origin) / TexelM - 0.5, texels = reach / TexelM;
            // Only the youngest keep their bright rays (Mahanti et al. 2018, class with sharp rims).
            double bright = SysMath.Max(0.0, (crater.DepthRatio - 0.13) / 0.04) * 0.35;
            for (int j = (int)SysMath.Ceiling(row - texels); j <= row + texels; j++)
            {
                if (!repeats && (j < 0 || j >= Size)) continue;
                int line = (j % Size + Size) % Size * Size;
                for (int i = (int)SysMath.Ceiling(column - texels); i <= column + texels; i++)
                {
                    if (!repeats && (i < 0 || i >= Size)) continue;
                    double dx = (i - column) * TexelM, dz = (j - row) * TexelM;
                    double distance = SysMath.Sqrt(dx * dx + dz * dz);
                    if (distance >= reach) continue;
                    int at = line + (i % Size + Size) % Size;
                    HeightM[at] += (float)LunarRelief.ProfileM(distance, crater.DiameterM, crater.DepthRatio);
                    double fade = 1.0 - distance / reach;
                    Albedo[at] += (float)(bright * fade * fade);
                }
            }
        }
    }

    /// <summary>
    /// Shadows for a Sun over (<paramref name="towardX"/>, <paramref name="towardZ"/>) at a slope of
    /// <paramref name="tanElevation"/>. The lower edge of the light is carried from texel to texel away from the
    /// Sun, so a step of height h throws a shadow h / tan(elevation) long. <paramref name="bodyRadiusM"/> bends the
    /// ground away under it.
    /// </summary>
    public void Illuminate(double towardX, double towardZ, double tanElevation, double bodyRadiusM = double.PositiveInfinity)
    {
        double length = SysMath.Sqrt(towardX * towardX + towardZ * towardZ);
        if (length < 1e-9) { System.Array.Fill(Lit, 1f); return; }
        (towardX, towardZ) = (towardX / length, towardZ / length);
        bool alongX = SysMath.Abs(towardX) >= SysMath.Abs(towardZ);
        double main = alongX ? towardX : towardZ, side = (alongX ? towardZ : towardX) / SysMath.Abs(main);
        int back = main > 0.0 ? 1 : -1;
        double step = TexelM / SysMath.Abs(main);
        float drop = (float)(step * tanElevation), width = (float)(0.35 * step * SysMath.Max(tanElevation, 0.02));
        int whole = (int)SysMath.Floor(side);
        float part = (float)(side - whole);
        var edge = new float[Size];
        var next = new float[Size];
        System.Array.Fill(edge, float.NegativeInfinity);
        // A repeating field needs a first lap to know what comes in over its border.
        for (int n = repeats ? -Size : 0; n < Size; n++)
        {
            int line = back > 0 ? Size - 1 - (n + Size) % Size : (n + Size) % Size;
            for (int k = 0; k < Size; k++)
            {
                int near = k + whole, far = near + 1;
                float light;
                if (repeats) light = Mix(edge[(near % Size + Size) % Size], edge[(far % Size + Size) % Size], part);
                else if (near < 0 || far >= Size) light = float.NegativeInfinity;
                else light = Mix(edge[near], edge[far], part);
                light -= drop;
                int at = alongX ? k * Size + line : line * Size + k;
                double x = (line + 0.5) * TexelM - Origin, z = (k + 0.5) * TexelM - Origin;
                float height = HeightM[at] - (float)((x * x + z * z) / (2.0 * bodyRadiusM));
                Lit[at] = SysMath.Clamp((height - light) / width, 0f, 1f);
                next[k] = SysMath.Max(light, height);
            }
            (edge, next) = (next, edge);
        }
    }

    private static float Mix(float a, float b, float t) =>
        float.IsNegativeInfinity(a) || float.IsNegativeInfinity(b) ? SysMath.Max(a, b) : a + (b - a) * t;

    /// <summary>Rise per metre along both axes.</summary>
    public (float X, float Z) SlopeAt(int column, int row)
    {
        int left = column - 1, right = column + 1, up = row - 1, down = row + 1;
        if (repeats)
            (left, right, up, down) = ((left + Size) % Size, right % Size, (up + Size) % Size, down % Size);
        else
            (left, right, up, down) = (SysMath.Max(left, 0), SysMath.Min(right, Size - 1), SysMath.Max(up, 0), SysMath.Min(down, Size - 1));
        float across = (float)(1.0 / (2.0 * TexelM));
        return ((HeightM[row * Size + right] - HeightM[row * Size + left]) * across,
            (HeightM[down * Size + column] - HeightM[up * Size + column]) * across);
    }
}
