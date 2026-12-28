using Exosphere.Simulation.Math;

namespace Exosphere.Simulation.Visual;

/// <summary>
/// Decorative hills of the low-altitude Mars terrain, a function of the place on Mars alone. The
/// vertices belong to a grid fixed to the body, so a hill keeps its latitude, longitude and shape
/// when the drawn patch moves on. The hills are not surveyed topography: they rise from the
/// reference sphere, where contact happens, and never go below it.
/// </summary>
public static class MarsRelief
{
    /// <summary>Distance between grid lines at the centre of a cube face.</summary>
    public const double CellSizeM = 1_250.0;

    private const double CellAngle = CellSizeM / 3_389_500.0;

    /// <summary>Grid point: a cube face and equal-angle steps from its centre.</summary>
    public readonly record struct Cell(int Face, int Column, int Row);

    /// <summary>Grid point nearest to a body-fixed direction.</summary>
    public static Cell CellAt(Vector3d bodyDirection)
    {
        double x = System.Math.Abs(bodyDirection.X);
        double y = System.Math.Abs(bodyDirection.Y);
        double z = System.Math.Abs(bodyDirection.Z);
        int face = x >= y && x >= z ? (bodyDirection.X >= 0.0 ? 0 : 1)
            : y >= z ? (bodyDirection.Y >= 0.0 ? 2 : 3)
            : bodyDirection.Z >= 0.0 ? 4 : 5;
        FaceAxes(face, out var axis, out var u, out var v);
        double depth = bodyDirection.Dot(axis);
        return new Cell(face,
            (int)System.Math.Round(System.Math.Atan(bodyDirection.Dot(u) / depth) / CellAngle),
            (int)System.Math.Round(System.Math.Atan(bodyDirection.Dot(v) / depth) / CellAngle));
    }

    /// <summary>Body-fixed unit direction of a grid point. Seen from outside, rows grow to the
    /// left of the direction in which columns grow.</summary>
    public static Vector3d DirectionOf(Cell cell)
    {
        FaceAxes(cell.Face, out var axis, out var u, out var v);
        return (axis + u * System.Math.Tan(cell.Column * CellAngle)
            + v * System.Math.Tan(cell.Row * CellAngle)).Normalized;
    }

    /// <summary>Height of the hills over the reference sphere, in metres.</summary>
    public static double HeightM(Vector3d bodyDirection, double radius)
    {
        var p = bodyDirection * (radius / 12_500.0);
        double rise = 0.0;
        double amplitude = 520.0;
        for (int octave = 0; octave < 3; octave++)
        {
            rise += amplitude * Noise(p);
            p *= 2.0;
            amplitude *= 0.5;
        }
        // Plains at the reference surface, with hills that leave them without a crease.
        return rise > 0.0 ? rise * rise / (rise + 80.0) : 0.0;
    }

    private static void FaceAxes(int face, out Vector3d axis, out Vector3d u, out Vector3d v)
    {
        double sign = (face & 1) == 0 ? 1.0 : -1.0;
        (axis, u) = (face >> 1) switch
        {
            0 => (new Vector3d(sign, 0, 0), new Vector3d(0, 1, 0)),
            1 => (new Vector3d(0, sign, 0), new Vector3d(0, 0, 1)),
            _ => (new Vector3d(0, 0, sign), new Vector3d(1, 0, 0)),
        };
        v = axis.Cross(u);
    }

    /// <summary>Smooth value noise in [-1, 1].</summary>
    private static double Noise(Vector3d p)
    {
        int x = (int)System.Math.Floor(p.X), y = (int)System.Math.Floor(p.Y), z = (int)System.Math.Floor(p.Z);
        double fx = Fade(p.X - x), fy = Fade(p.Y - y), fz = Fade(p.Z - z);
        double Edge(int dy, int dz) => Lerp(Lattice(x, y + dy, z + dz), Lattice(x + 1, y + dy, z + dz), fx);
        return Lerp(Lerp(Edge(0, 0), Edge(1, 0), fy), Lerp(Edge(0, 1), Edge(1, 1), fy), fz);
    }

    private static double Fade(double t) => t * t * t * (t * (t * 6.0 - 15.0) + 10.0);

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static double Lattice(int x, int y, int z)
    {
        unchecked
        {
            uint h = (uint)x * 0x8DA6B343u ^ (uint)y * 0xD8163841u ^ (uint)z * 0xCB1AB31Fu;
            h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
            h = (h ^ (h >> 12)) * 0x297A2D39u;
            h ^= h >> 15;
            return h / (double)uint.MaxValue * 2.0 - 1.0;
        }
    }
}
