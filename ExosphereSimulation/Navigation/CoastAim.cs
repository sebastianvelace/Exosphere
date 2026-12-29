namespace Exosphere.Simulation.Navigation;

using Exosphere.Simulation.Math;

/// <summary>Newton iteration on the velocity that makes a coast under real forces pass a body as asked.</summary>
internal static class CoastAim
{
    private const double ProbeMps = 0.05;
    private const int MaximumIterations = 12;

    /// <param name="velocity">Velocity to start from (m/s).</param>
    /// <param name="fly">The passage a velocity leads to, or null when it leads to none.</param>
    /// <param name="miss">Three misses of a passage in one unit; the third is ignored when it is free.</param>
    /// <param name="closed">True when the passage is as asked.</param>
    /// <param name="thirdIsFree">Take the shortest change of velocity that removes the first two misses.</param>
    /// <exception cref="InvalidOperationException">No passage to start from, or no convergence.</exception>
    public static (Vector3d Velocity, CoastPassage Passage) Close(Vector3d velocity, Func<Vector3d, CoastPassage?> fly,
        Func<CoastPassage, Vector3d> miss, Func<CoastPassage, bool> closed, bool thirdIsFree = false)
    {
        CoastPassage Fly(Vector3d at) => fly(at)
            ?? throw new InvalidOperationException("The burn does not reach its body under real forces.");
        var passage = Fly(velocity);
        for (int iteration = 0; !closed(passage); iteration++)
        {
            if (iteration == MaximumIterations)
                throw new InvalidOperationException(
                    $"The aim did not converge (periapsis radius {passage.Radius:G6} m).");
            var off = miss(passage);
            var byX = (miss(Fly(velocity + new Vector3d(ProbeMps, 0.0, 0.0))) - off) / ProbeMps;
            var byY = (miss(Fly(velocity + new Vector3d(0.0, ProbeMps, 0.0))) - off) / ProbeMps;
            var byZ = (miss(Fly(velocity + new Vector3d(0.0, 0.0, ProbeMps))) - off) / ProbeMps;
            var first = new Vector3d(byX.X, byY.X, byZ.X);
            var second = new Vector3d(byX.Y, byY.Y, byZ.Y);
            var third = thirdIsFree ? first.Cross(second) : new Vector3d(byX.Z, byY.Z, byZ.Z);
            double thirdOff = thirdIsFree ? 0.0 : off.Z;
            var step = (second.Cross(third) * off.X + third.Cross(first) * off.Y + first.Cross(second) * thirdOff)
                / first.Dot(second.Cross(third));
            // Hours of arrival are far from linear in the velocity: shorten a step that loses the
            // body or does not come closer.
            CoastPassage? next;
            while (!((next = fly(velocity - step)) is { } reached && miss(reached).Magnitude < off.Magnitude)
                   && step.Magnitude > 1e-3)
                step *= 0.5;
            passage = next ?? passage;
            velocity -= step;
        }
        return (velocity, passage);
    }
}
