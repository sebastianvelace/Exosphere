using Exosphere.Simulation.Math;
using Exosphere.Simulation.Visual;

namespace Exosphere.Simulation.Tests;

public sealed class MarsReliefTests
{
    private const double Radius = 3_389_500.0;

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 1_500, -900)]
    [InlineData(2, -2_000, 40)]
    [InlineData(3, 17, 2_100)]
    [InlineData(4, -700, -700)]
    [InlineData(5, 2_100, 1_999)]
    public void AGridPointIsFoundAgainFromItsPlaceOnMars(int face, int column, int row)
    {
        var cell = new MarsRelief.Cell(face, column, row);
        Assert.Equal(cell, MarsRelief.CellAt(MarsRelief.DirectionOf(cell)));
    }

    [Fact]
    public void AMarkedHillKeepsItsPlaceOverATwentyKilometreFlight()
    {
        const int half = 96;
        var start = MarsRelief.CellAt(new Vector3d(0.61, -0.52, 0.31).Normalized);
        var hill = start;
        double height = 0.0;
        for (int column = -half; column <= half; column++)
        for (int row = -half; row <= half; row++)
        {
            var cell = start with { Column = start.Column + column, Row = start.Row + row };
            double here = MarsRelief.HeightM(MarsRelief.DirectionOf(cell), Radius);
            if (here > height) (hill, height) = (cell, here);
        }
        Assert.True(height > 200.0, $"no hill in the patch: {height} m");

        // The vessel flies 20 km and the patch is rebuilt around the grid point below it.
        var direction = MarsRelief.DirectionOf(start);
        var tangent = direction.Cross(new Vector3d(0, 0, 1)).Normalized;
        double arc = 20_000.0 / Radius;
        var center = MarsRelief.CellAt(direction * System.Math.Cos(arc) + tangent * System.Math.Sin(arc));
        Assert.Equal(20_000.0, (MarsRelief.DirectionOf(center) - direction).Magnitude * Radius,
            MarsRelief.CellSizeM);

        // Every vertex near the hill is a point of the same grid, so the drawn hill is the same.
        var place = MarsRelief.DirectionOf(hill);
        var again = MarsRelief.CellAt(place);
        Assert.Equal(hill, again);
        Assert.Equal(height, MarsRelief.HeightM(MarsRelief.DirectionOf(again), Radius), 9);
    }

    [Fact]
    public void HillsRiseFromTheContactSphereWithoutSteps()
    {
        double highest = 0.0;
        for (int step = 0; step < 20_000; step++)
        {
            double longitude = step * 50.0 / Radius;
            double here = MarsRelief.HeightM(
                new Vector3d(System.Math.Cos(longitude), System.Math.Sin(longitude), 0.0), Radius);
            double next = MarsRelief.HeightM(new Vector3d(
                System.Math.Cos(longitude + 50.0 / Radius), System.Math.Sin(longitude + 50.0 / Radius), 0.0), Radius);
            Assert.True(here >= 0.0);
            Assert.True(System.Math.Abs(next - here) < 25.0, $"step of {next - here} m at {step}");
            highest = System.Math.Max(highest, here);
        }
        Assert.InRange(highest, 200.0, 910.0);
    }
}
