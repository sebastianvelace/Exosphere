namespace ExosphereSimulation.Tests;

using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Xunit;

/// <summary>
/// Controls tuned on one gimbal envelope keep their loop on another: the gains rescale by the
/// ratio of the full-deflection thrust-vector moments, sin(tuned)/sin(range).
/// </summary>
public sealed class GimbalCalibrationTests
{
    [Fact]
    public void GainScaleIsTheRatioOfFullDeflectionMoments()
    {
        var engines = TowerCatchBurnTests.Bench.Create(380.0, 0.0, 0.0).Ship.Parts.Parts
            .Single(p => p.Definition.HasVehicleRole("ship_engines"));
        double range = engines.Definition.ResolvedEngineModels.Values.Max(m => m.GimbalRangeDeg);
        Assert.Equal(1.0, AttitudeGuidance.GimbalGainScale(engines, range), 12);
        Assert.Equal(1.0, AttitudeGuidance.GimbalGainScale(engines, 0.0), 12);
        Assert.Equal(System.Math.Sin(3.0 * MathUtils.DEG_TO_RAD) / System.Math.Sin(range * MathUtils.DEG_TO_RAD),
            AttitudeGuidance.GimbalGainScale(engines, 3.0), 12);
    }

    [Fact]
    public void TimeOptimalPointingBrakesTheTurnBeforeTheTarget()
    {
        // A rigid body with 0.5 rad/s² about X and Z turning its +Y axis 90° onto +Z.
        var authority = new Vector3d(0.5, 0.5, 0.5);
        var orientation = Quaterniond.Identity;
        var omega = Vector3d.Zero;
        var target = Vector3d.Forward;
        const double dt = 0.01;
        double peakRate = 0.0;
        for (int i = 0; i < 2000; i++)
        {
            var command = AttitudeGuidance.ComputeTimeOptimalAxisPointingCommand(orientation, Vector3d.Up, target,
                omega, authority, authority, 0.5, 0.5, 3.0);
            var accelerationLocal = new Vector3d(command.X * authority.X, command.Z * authority.Y, command.Y * authority.Z);
            omega += orientation.Rotate(accelerationLocal) * dt;
            peakRate = System.Math.Max(peakRate, omega.Magnitude);
            if (omega.MagnitudeSquared > 0) orientation = (Quaterniond.FromAxisAngle(omega.Normalized, omega.Magnitude * dt) * orientation).Normalize();
        }
        double error = System.Math.Acos(System.Math.Clamp(orientation.Rotate(Vector3d.Up).Dot(target), -1.0, 1.0));
        Assert.True(error < 0.5 * MathUtils.DEG_TO_RAD, $"error {error * MathUtils.RAD_TO_DEG:F2}°");
        Assert.True(omega.Magnitude < 0.01, $"still turning at {omega.Magnitude:F3} rad/s");
        Assert.True(peakRate <= 0.5 + 0.02, $"rate cap exceeded: {peakRate:F3} rad/s");
    }
}
