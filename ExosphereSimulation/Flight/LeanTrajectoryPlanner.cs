namespace Exosphere.Simulation.Flight;

/// <summary>State of one horizontal axis of an upright ship on gimballed engines.</summary>
/// <param name="Position">Offset of the centre of percussion from the target (m).</param>
/// <param name="Velocity">Its speed (m/s).</param>
/// <param name="Lean">Horizontal over vertical part of the vehicle axis.</param>
/// <param name="LeanRate">Rate of the lean (1/s).</param>
/// <param name="LeanAcceleration">Lean acceleration the gimbals give now (1/s²).</param>
public readonly record struct LeanState(double Position, double Velocity, double Lean, double LeanRate, double LeanAcceleration);

/// <summary>Limits of the plan: lean, gimbal lean acceleration (deflection) and its rate (slew).</summary>
/// <param name="ReductionS">Time from now at which an engine shuts down and the gimbals lose part of their moment (s).</param>
/// <param name="ReducedFraction">Share of the deflection and slew limits left after it.</param>
/// <param name="SlewChange">Rate at which the gimbal actuators change the slew (1/s⁴).</param>
/// <param name="LastSlew">Slew flown up to now (1/s³), from which the change starts.</param>
public readonly record struct LeanLimits(double Lean, double Acceleration, double AccelerationRate,
    double ReductionS = double.PositiveInfinity, double ReducedFraction = 1.0,
    double SlewChange = double.PositiveInfinity, double LastSlew = 0.0);

/// <summary>
/// What moves the axis over the horizon. The descent speed follows from the vertical thrust,
/// which runs linearly in time. The air pushes a finless hull away from the retrograde
/// direction: moment and side force are proportional to the lean off retrograde and to the
/// square of the descent speed.
/// </summary>
/// <param name="ThrustNow">Vertical thrust acceleration now (m/s²).</param>
/// <param name="ThrustEnd">Vertical thrust acceleration at the end of the horizon (m/s²).</param>
/// <param name="Gravity">Gravity (m/s²).</param>
/// <param name="DescentSpeed">Descent speed now, at least zero (m/s).</param>
/// <param name="PercussionHeight">Height of the steered point over the centre of mass (m).</param>
/// <param name="AirMoment">Lean acceleration per unit lean off retrograde now (1/s²); positive is unstable.</param>
/// <param name="AirForce">Side acceleration per unit lean off retrograde now (m/s²).</param>
/// <param name="Wind">Wind along the axis (m/s).</param>
/// <param name="ResidualMoment">Lean acceleration neither the gimbals nor that model explain (1/s²).</param>
/// <param name="ResidualForce">Side acceleration neither the lean nor that model explains (m/s²).</param>
/// <param name="ThrustOffset">Side acceleration of the steered point per unit thrust acceleration while the
/// gimbals hold the moment of engines off the axis: the lean that would balance it, reversed.</param>
/// <param name="ShutdownThrustOffset">Change of it when the engine of <see cref="LeanLimits.ReductionS"/> shuts down.</param>
public readonly record struct LeanDynamics(double ThrustNow, double ThrustEnd, double Gravity, double DescentSpeed,
    double PercussionHeight, double AirMoment = 0.0, double AirForce = 0.0, double Wind = 0.0,
    double ResidualMoment = 0.0, double ResidualForce = 0.0,
    double ThrustOffset = 0.0, double ShutdownThrustOffset = 0.0);

/// <summary>
/// Weights of the plan, each the inverse square of an acceptable value. The first four hold the
/// state at rest, per second of the rest window (growing from zero to twice the weight, so that a
/// late ship may still close when the window opens) and once more at the end of the horizon, where
/// the fifth releases the gimbals; the running ones act over the whole horizon.
/// </summary>
public readonly record struct LeanWeights(double Position, double Velocity, double Lean, double LeanRate,
    double LeanAcceleration, double RunningLean, double RunningAcceleration, double RunningRate);

/// <summary>
/// Constrained predictive plan for one horizontal axis. The centre of percussion moves with the
/// thrust acceleration times the lean, the gimbals and the air turn the lean, and the gimbals
/// slew at a finite rate, so the axis is a linear chain driven by the slew. The plan is the
/// quadratic programme that brings the chain to rest at the target and keeps it there to the end
/// of the horizon, leaning just enough to balance the steady side force, without exceeding the
/// slew, deflection or lean the ship has. The slew limit is hard; lean and deflection limits are steep penalties, because a disturbance may leave the ship outside them
/// and the plan must still bring it back. Solved by a primal–dual interior-point method.
/// </summary>
public sealed class LeanTrajectoryPlanner
{
    private const int Knots = 24;
    private const int Rows = 3 * Knots;
    private const int Substeps = 4;
    private const int MaximumIterations = 40;
    private const double Tolerance = 1e-7;
    /// <summary>Compliance of the lean and deflection limits in the scaled programme.</summary>
    public const double LimitCompliance = 1e-3;
    /// <summary>Largest lean the plan accepts at rest to balance a steady side force.</summary>
    public const double MaximumBalanceLean = 0.08;

    private readonly double[] _u = new double[Knots];
    private readonly double[] _step = new double[Knots];
    // Upper and lower side of each row: multiplier and distance to the limit.
    private readonly double[] _multiplier = new double[2 * Rows];
    private readonly double[] _slack = new double[2 * Rows];
    private readonly double[] _multiplierStep = new double[2 * Rows];
    private readonly double[] _slackStep = new double[2 * Rows];
    private readonly double[] _rowResidual = new double[2 * Rows];
    private readonly double[] _factorWeight = new double[2 * Rows];
    private readonly double[] _limit = new double[2 * Rows];
    private readonly double[] _dualResidual = new double[Knots];
    private readonly double[,] _factor = new double[Knots, Knots];
    private readonly double[,] _hessian = new double[Knots, Knots];
    private readonly double[,] _constraint = new double[Rows, Knots];
    private readonly double[,] _terminal = new double[5, Knots];
    // Position, velocity, lean and lean rate at the end of each knot: free, and per unit slew.
    private readonly double[,] _freeState = new double[Knots, 4];
    private readonly double[,,] _response = new double[Knots, 4, Knots];
    private readonly double[] _restWeight = new double[Knots];
    private readonly double[] _free = new double[Rows];
    private readonly double[] _gradient = new double[Knots];

    /// <summary>Position the plan expects at the end of the horizon (m).</summary>
    public double PredictedPosition { get; private set; }
    /// <summary>Speed the plan expects at the end of the horizon (m/s).</summary>
    public double PredictedVelocity { get; private set; }

    /// <summary>Slew (1/s³) of the gimbal lean acceleration to fly until the next plan.</summary>
    /// <param name="restS">Time from now at which the axis should be at rest; the rest of the horizon holds it there (s).</param>
    public double Plan(in LeanState state, double horizonS, double restS, in LeanDynamics dynamics,
        in LeanLimits limits, in LeanWeights weights)
    {
        if (!(horizonS > 0.0) || !double.IsFinite(horizonS)) throw new ArgumentOutOfRangeException(nameof(horizonS));
        if (!(limits.Lean > 0.0) || !(limits.Acceleration > 0.0) || !(limits.AccelerationRate > 0.0))
            throw new ArgumentOutOfRangeException(nameof(limits));
        if (!(limits.ReducedFraction > 0.0)) throw new ArgumentOutOfRangeException(nameof(limits));
        if (!(dynamics.DescentSpeed >= 0.0) || !(dynamics.ThrustEnd > 0.0)) throw new ArgumentOutOfRangeException(nameof(dynamics));
        double step = horizonS / Knots, dt = step / Substeps, reduction = limits.ReductionS;

        // Free response, and the response to a unit slew held over each knot.
        Span<double> end = stackalloc double[5];
        double drift = state.Velocity - dynamics.Wind;
        Simulate(dynamics, drift, state, -1, 1.0, end, null);
        Span<double> response = stackalloc double[5];
        for (int k = 0; k < Knots; k++)
        {
            Simulate(dynamics, drift, default, k, 0.0, response, k);
            for (int i = 0; i < 5; i++) _terminal[i, k] = response[i];
        }

        // Scale the slew to its limit so that the programme is well conditioned.
        double unit = limits.AccelerationRate;
        Span<double> terminalWeight = [weights.Position, weights.Velocity, weights.Lean, weights.LeanRate, weights.LeanAcceleration];
        double finalOffset = dynamics.ThrustOffset + (reduction < horizonS ? dynamics.ShutdownThrustOffset : 0.0);
        double balance = System.Math.Clamp(-dynamics.ResidualForce / dynamics.ThrustEnd - finalOffset,
            -MaximumBalanceLean, MaximumBalanceLean);
        double change = 1.0 / (step * limits.SlewChange * limits.SlewChange);
        end[2] -= balance;
        for (int k = 0; k < Knots; k++)
        {
            // The state may still be closing when the rest begins and must be at rest when it ends: a
            // full weight from its first moment made a late ship keep its speed and brake too hard.
            double into = (k + 1) * step - restS;
            _restWeight[k] = System.Math.Clamp(into, 0.0, step) * 2.0 * System.Math.Clamp(into / System.Math.Max(step, horizonS - restS), 0.0, 1.0);
            _freeState[k, 2] -= balance;
        }
        for (int a = 0; a < Knots; a++)
        {
            double g = 0.0;
            for (int i = 0; i < 5; i++) g += terminalWeight[i] * _terminal[i, a] * end[i];
            for (int k = 0; k < Knots; k++)
                g += step * (weights.RunningLean * _constraint[Knots + k, a] * _free[Knots + k]
                    + weights.RunningAcceleration * _constraint[2 * Knots + k, a] * _free[2 * Knots + k]);
            for (int k = a; k < Knots; k++)
                for (int i = 0; i < 4 && _restWeight[k] > 0.0; i++)
                    g += _restWeight[k] * terminalWeight[i] * _response[k, i, a] * _freeState[k, i];
            if (a == 0) g -= change * limits.LastSlew;
            _gradient[a] = g * unit;
            for (int b = a; b < Knots; b++)
            {
                double h = 0.0;
                for (int i = 0; i < 5; i++) h += terminalWeight[i] * _terminal[i, a] * _terminal[i, b];
                for (int k = b; k < Knots; k++)
                    h += step * (weights.RunningLean * _constraint[Knots + k, a] * _constraint[Knots + k, b]
                        + weights.RunningAcceleration * _constraint[2 * Knots + k, a] * _constraint[2 * Knots + k, b]);
                for (int k = b; k < Knots; k++)
                    for (int i = 0; i < 4 && _restWeight[k] > 0.0; i++)
                        h += _restWeight[k] * terminalWeight[i] * _response[k, i, a] * _response[k, i, b];
                if (a == b) h += step * weights.RunningRate + (a == Knots - 1 ? change : 2.0 * change);
                else if (b == a + 1) h -= change;
                _hessian[a, b] = _hessian[b, a] = h * unit * unit;
            }
        }

        // Normalised rows, slew, lean and deflection, each inside ±1 (less after a shutdown); objective of unit curvature.
        double scale = 0.0;
        for (int a = 0; a < Knots; a++) scale += _hessian[a, a] / Knots;
        for (int a = 0; a < Knots; a++)
        {
            _gradient[a] /= scale;
            for (int b = 0; b < Knots; b++) _hessian[a, b] /= scale;
        }
        for (int k = 0; k < Knots; k++)
        {
            for (int a = 0; a < Knots; a++)
            {
                _constraint[k, a] = a == k ? 1.0 : 0.0;
                _constraint[Knots + k, a] *= unit / limits.Lean;
                _constraint[2 * Knots + k, a] *= unit / limits.Acceleration;
            }
            double share = (k + 0.5) * step < limits.ReductionS ? 1.0 : limits.ReducedFraction;
            SetLimit(k, 0.0, share);
            SetLimit(Knots + k, _free[Knots + k] / limits.Lean, 1.0);
            SetLimit(2 * Knots + k, _free[2 * Knots + k] / limits.Acceleration, share);
        }
        Solve();

        double position = end[0], velocity = end[1];
        for (int a = 0; a < Knots; a++)
        {
            position += _terminal[0, a] * _u[a] * unit;
            velocity += _terminal[1, a] * _u[a] * unit;
        }
        PredictedPosition = position;
        PredictedVelocity = velocity;
        // Air moments far beyond the gimbals overflow the programme. Hold the deflection then.
        return double.IsFinite(_u[0]) ? System.Math.Clamp(_u[0], -1.0, 1.0) * unit : 0.0;

        void SetLimit(int row, double free, double bound)
        {
            _limit[row] = bound - free;
            _limit[Rows + row] = bound + free;
        }

        // Constant terms enter with weight one in the free response and zero in a unit response.
        void Simulate(in LeanDynamics d, double drift, in LeanState start, int knot, double constant, Span<double> final, int? column)
        {
            double x = start.Position, v = start.Velocity, l = start.Lean, w = start.LeanRate, g = start.LeanAcceleration;
            double airSpeed = System.Math.Max(1.0, System.Math.Sqrt(d.DescentSpeed * d.DescentSpeed + drift * drift));
            for (int k = 0; k < Knots; k++)
            {
                double u = k == knot ? 1.0 : 0.0;
                for (int s = 0; s < Substeps; s++)
                {
                    double middle = (k * Substeps + s + 0.5) * dt;
                    double thrust = d.ThrustNow + (d.ThrustEnd - d.ThrustNow) * middle / horizonS;
                    double descent = System.Math.Clamp(d.DescentSpeed - (d.ThrustNow - d.Gravity) * middle
                        - 0.5 * (d.ThrustEnd - d.ThrustNow) * middle * middle / horizonS, 0.0, d.DescentSpeed);
                    double halfLean = l + 0.5 * dt * w;
                    // Crossflow times air speed, over the square of the present air speed: for a small
                    // angle this is the lean off retrograde scaled with the dynamic pressure.
                    double off = System.Math.Sqrt(descent * descent + drift * drift) / (airSpeed * airSpeed)
                        * (descent * halfLean + v - d.PercussionHeight * w - constant * d.Wind);
                    double m = g + 0.5 * dt * u + d.AirMoment * off + constant * d.ResidualMoment;
                    double offset = constant * (d.ThrustOffset + (middle >= reduction ? d.ShutdownThrustOffset : 0.0));
                    double a = thrust * (halfLean + dt * dt * m / 8.0 + offset) + d.AirForce * off
                        + constant * d.ResidualForce;
                    x += dt * v + 0.5 * dt * dt * a;
                    v += dt * a;
                    l += dt * w + 0.5 * dt * dt * m;
                    w += dt * m;
                    g += dt * u;
                }
                if (column is { } c)
                {
                    _constraint[Knots + k, c] = l;
                    _constraint[2 * Knots + k, c] = g;
                    _response[k, 0, c] = x; _response[k, 1, c] = v; _response[k, 2, c] = l; _response[k, 3, c] = w;
                }
                else
                {
                    _free[Knots + k] = l;
                    _free[2 * Knots + k] = g;
                    _freeState[k, 0] = x; _freeState[k, 1] = v; _freeState[k, 2] = l; _freeState[k, 3] = w;
                }
            }
            final[0] = x; final[1] = v; final[2] = l; final[3] = w; final[4] = g;
        }
    }

    private double Row(int side, int column) => side < Rows ? _constraint[side, column] : -_constraint[side - Rows, column];

    // Minimise ½uᵀHu + gᵀu with G u − c z + t = h, z t = 0, z and t ≥ 0. Rows with compliance c
    // give way by c z.
    private void Solve()
    {
        for (int a = 0; a < Knots; a++) _u[a] = 0.0;
        for (int i = 0; i < 2 * Rows; i++)
        {
            _multiplier[i] = 0.1;
            _slack[i] = System.Math.Max(0.1, _limit[i]);
        }
        for (int iteration = 0; iteration < MaximumIterations; iteration++)
        {
            double gap = 0.0, worst = 0.0;
            for (int a = 0; a < Knots; a++)
            {
                double sum = _gradient[a];
                for (int b = 0; b < Knots; b++) sum += _hessian[a, b] * _u[b];
                for (int r = 0; r < Rows; r++) sum += _constraint[r, a] * (_multiplier[r] - _multiplier[Rows + r]);
                _dualResidual[a] = sum;
                worst = System.Math.Max(worst, System.Math.Abs(sum));
            }
            for (int i = 0; i < 2 * Rows; i++)
            {
                double value = 0.0;
                for (int a = 0; a < Knots; a++) value += Row(i, a) * _u[a];
                _rowResidual[i] = value - Compliance(i) * _multiplier[i] + _slack[i] - _limit[i];
                worst = System.Math.Max(worst, System.Math.Abs(_rowResidual[i]));
                gap += _multiplier[i] * _slack[i];
                _factorWeight[i] = 1.0 / (_slack[i] / _multiplier[i] + Compliance(i));
            }
            gap /= 2 * Rows;
            if (gap < Tolerance && worst < Tolerance) break;

            for (int a = 0; a < Knots; a++)
                for (int b = 0; b <= a; b++)
                {
                    double sum = _hessian[a, b];
                    for (int r = 0; r < Rows; r++)
                        sum += (_factorWeight[r] + _factorWeight[Rows + r]) * _constraint[r, a] * _constraint[r, b];
                    for (int c = 0; c < b; c++) sum -= _factor[a, c] * _factor[b, c];
                    _factor[a, b] = a == b ? System.Math.Sqrt(System.Math.Max(1e-300, sum)) : sum / _factor[b, b];
                }

            // Predictor toward the solution, then the centred step with its second-order correction.
            Direction(0.0, false);
            double length = Length(1.0);
            double predicted = 0.0;
            for (int i = 0; i < 2 * Rows; i++)
                predicted += (_multiplier[i] + length * _multiplierStep[i]) * (_slack[i] + length * _slackStep[i]);
            predicted /= 2 * Rows;
            double centring = predicted / gap;
            Direction(centring * centring * centring * gap, true);
            length = Length(0.99);
            for (int a = 0; a < Knots; a++) _u[a] += length * _step[a];
            for (int i = 0; i < 2 * Rows; i++)
            {
                _multiplier[i] += length * _multiplierStep[i];
                _slack[i] += length * _slackStep[i];
            }
        }

        double Compliance(int side) => side % Rows < Knots ? 0.0 : LimitCompliance;

        void Direction(double target, bool corrected)
        {
            for (int i = 0; i < 2 * Rows; i++)
            {
                double complementarity = _multiplier[i] * _slack[i] - target
                    + (corrected ? _multiplierStep[i] * _slackStep[i] : 0.0);
                // dt = −(complementarity + t dz)/z, so dz = W (G du + r − complementarity/z).
                _slackStep[i] = complementarity / _multiplier[i];
                _multiplierStep[i] = _factorWeight[i] * (_rowResidual[i] - _slackStep[i]);
            }
            for (int a = 0; a < Knots; a++)
            {
                double sum = -_dualResidual[a];
                for (int r = 0; r < Rows; r++) sum -= _constraint[r, a] * (_multiplierStep[r] - _multiplierStep[Rows + r]);
                for (int c = 0; c < a; c++) sum -= _factor[a, c] * _step[c];
                _step[a] = sum / _factor[a, a];
            }
            for (int a = Knots - 1; a >= 0; a--)
            {
                double sum = _step[a];
                for (int c = a + 1; c < Knots; c++) sum -= _factor[c, a] * _step[c];
                _step[a] = sum / _factor[a, a];
            }
            for (int i = 0; i < 2 * Rows; i++)
            {
                double change = 0.0;
                for (int a = 0; a < Knots; a++) change += Row(i, a) * _step[a];
                _multiplierStep[i] += _factorWeight[i] * change;
                _slackStep[i] = -_slackStep[i] - _slack[i] * _multiplierStep[i] / _multiplier[i];
            }
        }

        double Length(double fraction)
        {
            double length = 1.0;
            for (int i = 0; i < 2 * Rows; i++)
            {
                if (_multiplierStep[i] < 0.0) length = System.Math.Min(length, -fraction * _multiplier[i] / _multiplierStep[i]);
                if (_slackStep[i] < 0.0) length = System.Math.Min(length, -fraction * _slack[i] / _slackStep[i]);
            }
            return length;
        }
    }
}
