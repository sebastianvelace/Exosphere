namespace Exosphere.Simulation.Visual;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Propulsion;

/// <summary>
/// Pairs the engines of a drawn vehicle with the simulated ones. The drawing follows photographs and the
/// simulated mounts are rounder numbers, so the circles differ in radius and in clocking.
/// </summary>
public static class DrawnEngines
{
    /// <summary>
    /// Index of the simulated mount of each drawn engine. Both sets are read as circles from the axis outward;
    /// inside a circle the order around the axis is kept and the smallest total turn wins. Null when the circles
    /// do not hold the same number of engines.
    /// </summary>
    public static int[]? Match(IReadOnlyList<(double X, double Z)> drawn, IReadOnlyList<(double X, double Z)> mounts)
    {
        if (drawn.Count != mounts.Count) return null;
        var drawnCircles = Circles(drawn);
        var mountCircles = Circles(mounts);
        if (!drawnCircles.Select(c => c.Count).SequenceEqual(mountCircles.Select(c => c.Count))) return null;

        var pairs = new int[drawn.Count];
        for (int c = 0; c < drawnCircles.Count; c++)
        {
            var from = drawnCircles[c];
            var to = mountCircles[c];
            double least = double.PositiveInfinity;
            int shift = 0;
            for (int s = 0; s < from.Count; s++)
            {
                double turn = 0.0;
                for (int i = 0; i < from.Count; i++)
                    turn += System.Math.Abs(Turn(Angle(drawn[from[i]]), Angle(mounts[to[(i + s) % to.Count]])));
                if (turn < least - 1e-9) (least, shift) = (turn, s);
            }
            for (int i = 0; i < from.Count; i++) pairs[from[i]] = to[(i + shift) % to.Count];
        }
        return pairs;
    }

    /// <summary>Direction of the thrust of an upright engine with its present gimbal, in the axes of its part.</summary>
    public static Vector3d ThrustAxis(EngineInstanceState engine) =>
        Part.TiltDirection(Vector3d.Up, engine.GimbalDeg.X, engine.GimbalDeg.Z);

    // Engines whose radii differ by less than 0.2 m share a circle; each circle is sorted around the axis.
    private static List<List<int>> Circles(IReadOnlyList<(double X, double Z)> engines)
    {
        var circles = new List<List<int>>();
        double last = double.NegativeInfinity;
        foreach (int i in Enumerable.Range(0, engines.Count).OrderBy(i => Radius(engines[i])))
        {
            if (Radius(engines[i]) - last > 0.2) circles.Add(new List<int>());
            circles[^1].Add(i);
            last = Radius(engines[i]);
        }
        foreach (var circle in circles) circle.Sort((a, b) => Angle(engines[a]).CompareTo(Angle(engines[b])));
        return circles;
    }

    private static double Radius((double X, double Z) p) => System.Math.Sqrt(p.X * p.X + p.Z * p.Z);
    private static double Angle((double X, double Z) p) => System.Math.Atan2(p.Z, p.X);
    private static double Turn(double a, double b) => System.Math.IEEERemainder(b - a, 2.0 * System.Math.PI);
}
