namespace Exosphere.Simulation.Propulsion;

/// <summary>
/// Position servo of a gimbal, m₂·β″ + m₁·β′ + β = βc, with a rate limit and mechanical stops
/// (Haeussermann, NASA TN D-5869, figure 28). Each step takes the exact solution for a command
/// held over it, so the response does not depend on the step length.
/// </summary>
public static class GimbalServo
{
    /// <param name="position">Deflection (deg).</param>
    /// <param name="rate">Deflection rate (deg/s).</param>
    /// <param name="command">Commanded deflection (deg).</param>
    /// <param name="m1">Coefficient of p (s).</param>
    /// <param name="m2">Coefficient of p² (s²).</param>
    /// <param name="maximumRate">Rate limit (deg/s).</param>
    /// <param name="stop">Largest deflection either way (deg).</param>
    /// <param name="dt">Step (s).</param>
    public static (double Position, double Rate) Advance(double position, double rate, double command,
        double m1, double m2, double maximumRate, double stop, double dt)
    {
        double sigma = m1 / (2.0 * m2);
        double error = position - command;
        double slope = rate + sigma * error;
        double discriminant = sigma * sigma - 1.0 / m2;
        double root = System.Math.Sqrt(System.Math.Abs(discriminant));
        // c and s·root are cos/sin below critical damping and cosh/sinh above it.
        double c, s;
        if (root * dt < 1e-6) (c, s) = (1.0, dt);
        else if (discriminant < 0.0) (c, s) = (System.Math.Cos(root * dt), System.Math.Sin(root * dt) / root);
        else (c, s) = (System.Math.Cosh(root * dt), System.Math.Sinh(root * dt) / root);
        double decay = System.Math.Exp(-sigma * dt);
        double next = command + decay * (error * c + slope * s);
        double nextRate = decay * (slope * c + error * discriminant * s) - sigma * (next - command);

        double travel = maximumRate * dt;
        next = position + System.Math.Clamp(next - position, -travel, travel);
        nextRate = System.Math.Clamp(nextRate, -maximumRate, maximumRate);
        if (System.Math.Abs(next) < stop) return (next, nextRate);
        next = System.Math.Clamp(next, -stop, stop);
        return (next, next * nextRate > 0.0 ? 0.0 : nextRate);
    }
}
