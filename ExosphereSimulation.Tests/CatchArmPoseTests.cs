namespace Exosphere.Simulation.Tests;

using Exosphere.Simulation.Visual;
using Xunit;

public class CatchArmPoseTests
{
    private static readonly LaunchComplexSpec Spec = LaunchComplexSpec.StarbasePostDeluge;
    private static readonly double Along = 0.5 * Spec.ArmReachM;

    /// <summary>The rails touch the hull wherever the qualified catch may leave it between the open arms.</summary>
    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(3.0, 5.0)]
    [InlineData(-3.0, -5.0)]
    [InlineData(6.0, -2.0)]
    public void ClosedArmsMeetTheHullWhereverItHangs(double alongOffset, double across)
    {
        double clearance = CatchArmPose.ClearanceFor(0.0, Spec.ArmOpenHalfGapM, StarshipAirframe.HullRadiusM);
        Assert.Equal(StarshipAirframe.HullRadiusM + CatchArmPose.ClosedGapM, clearance, 9);
        foreach (bool left in new[] { true, false })
        {
            double angle = CatchArmPose.RailAngle(left, Along + alongOffset, across, clearance);
            Assert.Equal(clearance, CatchArmPose.Clearance(left, Along + alongOffset, across, angle), 6);
        }
    }

    /// <summary>A pin 4.4 m off the axis with a radius of 0.4 m stands over the pads of a centred ship.</summary>
    [Fact]
    public void ClosedPadsLieUnderThePins()
    {
        foreach (bool left in new[] { true, false })
        {
            double angle = CatchArmPose.RailAngle(left, Along, 0.0, StarshipAirframe.HullRadiusM + CatchArmPose.ClosedGapM);
            Assert.InRange(System.Math.Abs(angle) * 180.0 / System.Math.PI, 0.0, 5.0);
            double edgeAtPin = (StarshipAirframe.HullRadiusM + CatchArmPose.ClosedGapM) / System.Math.Cos(angle);
            Assert.True(edgeAtPin < 4.4 + 0.4 - 0.2, $"inner edge at {edgeAtPin:F2} m leaves the pin in the air");
        }
    }

    [Fact]
    public void ArmsStayOpenUntilThePinsAreNear()
    {
        double At(double height) => CatchArmPose.ClearanceFor(height, Spec.ArmOpenHalfGapM, StarshipAirframe.HullRadiusM);
        Assert.Equal(Spec.ArmOpenHalfGapM, At(CatchArmPose.CloseStartM), 9);
        Assert.Equal(Spec.ArmOpenHalfGapM, At(200.0), 9);
        for (double h = 0.0; h < 20.0; h += 0.5) Assert.True(At(h + 0.5) >= At(h));
    }
}
