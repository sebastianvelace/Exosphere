namespace Exosphere.Simulation.Tests;

using Exosphere.Simulation.Math;
using Exosphere.Simulation.Visual;
using Xunit;

public sealed class LunarReliefTests
{
    private const double MoonRadiusM = 1_737_400.0;
    private static readonly Vector3d Site = new Vector3d(0.92, 0.38, 0.05).Normalized; // near Tranquillity
    private static readonly Vector3d East = new Vector3d(0.0, 0.0, 1.0).Cross(Site).Normalized;
    private static readonly Vector3d South = East.Cross(Site).Normalized;

    [Theory]
    [InlineData(4.0, 400.0)]
    [InlineData(16.0, 1500.0)]
    [InlineData(64.0, 6000.0)]
    [InlineData(1024.0, 120_000.0)]
    public void CratersFollowTheCountedNumberOfEachSize(double diameterM, double halfWidthM)
    {
        var craters = LunarRelief.CratersAround(Site, East, South, halfWidthM, diameterM, MoonRadiusM);
        double area = 4.0 * halfWidthM * halfWidthM;
        foreach (double size in new[] { diameterM, 1.5 * diameterM, 2.0 * diameterM })
        {
            int inside = craters.Count(c => c.DiameterM >= size && System.Math.Abs(c.X) < halfWidthM && System.Math.Abs(c.Z) < halfWidthM);
            double expected = LunarRelief.CumulativeDensity(size) * area - LunarRelief.CumulativeDensity(LunarRelief.LargestDiameterM) * area;
            Assert.InRange(inside, expected - 4.0 * System.Math.Sqrt(expected), expected + 4.0 * System.Math.Sqrt(expected));
        }
    }

    [Fact]
    public void ACraterStaysInItsPlaceWhenTheDrawnSquareMoves()
    {
        var first = LunarRelief.CratersAround(Site, East, South, 300.0, 16.0, MoonRadiusM);
        Vector3d moved = (Site + East * (200.0 / MoonRadiusM)).Normalized;
        var second = LunarRelief.CratersAround(moved, East, South, 300.0, 16.0, MoonRadiusM);
        var shared = first.Where(c => c.X > -50.0 && c.X < 250.0 && System.Math.Abs(c.Z) < 250.0).ToArray();
        Assert.NotEmpty(shared);
        Assert.All(shared, c => Assert.Contains(second, d => d.DiameterM == c.DiameterM
            && System.Math.Abs(d.X + 200.0 - c.X) < 0.1 && System.Math.Abs(d.Z - c.Z) < 0.1));
    }

    [Fact]
    public void ACoarseFieldShowsTheLargeCratersOfTheFineOne()
    {
        var fine = LunarRelief.CratersAround(Site, East, South, 400.0, 4.0, MoonRadiusM);
        var coarse = LunarRelief.CratersAround(Site, East, South, 400.0, 16.0, MoonRadiusM);
        Assert.NotEmpty(coarse);
        Assert.Equal(coarse, fine.Where(c => c.DiameterM >= 16.0));
    }

    [Fact]
    public void TheGroundUnderATouchdownIsThatOfThePhysics()
    {
        var field = new ReliefField(256, 1.0, repeats: false);
        field.Stamp(LunarRelief.CratersAround(Site, East, South, 128.0, 4.0, MoonRadiusM, Site, 7.0));
        for (int j = 0; j < 256; j++)
        for (int i = 0; i < 256; i++)
            if (System.Math.Sqrt((i - 127.5) * (i - 127.5) + (j - 127.5) * (j - 127.5)) < 7.0)
                Assert.Equal(0f, field.HeightM[j * 256 + i]);
        Assert.Contains(field.HeightM, h => h < -0.5f);
    }

    [Fact]
    public void ACraterIsAsDeepAsItsClassAndHasARim()
    {
        double lowest = LunarRelief.ProfileM(0.0, 100.0, 0.15), rim = LunarRelief.ProfileM(50.0, 100.0, 0.15);
        Assert.Equal(15.0, rim - lowest, 9);
        Assert.InRange(rim, 2.5, 3.0);
        Assert.Equal(0.0, LunarRelief.ProfileM(125.0, 100.0, 0.15));
    }

    [Theory]
    [InlineData(1.0, 0.0, 10.8)]
    [InlineData(0.0, -1.0, 10.8)]
    [InlineData(0.8, 0.6, 5.0)]
    [InlineData(-0.5, 0.8660254, 28.0)]
    public void ShadowsAreAsLongAsTheSunIsLow(double towardX, double towardZ, double elevationDeg)
    {
        const int size = 512;
        const double texel = 0.5, height = 6.0;
        var field = new ReliefField(size, texel, repeats: false);
        // A wall across the light, six metres high and two thick.
        for (int j = 0; j < size; j++)
        for (int i = 0; i < size; i++)
        {
            double along = ((i + 0.5 - size / 2) * towardX + (j + 0.5 - size / 2) * towardZ) * texel;
            if (System.Math.Abs(along) < 1.0) field.HeightM[j * size + i] = (float)height;
        }
        double tangent = System.Math.Tan(elevationDeg * System.Math.PI / 180.0);
        field.Illuminate(towardX, towardZ, tangent);
        // Walk away from the Sun from the middle of the wall to the first lit ground.
        double end = 1.5;
        while (true)
        {
            int i = (int)System.Math.Floor(size / 2 - end * towardX / texel), j = (int)System.Math.Floor(size / 2 - end * towardZ / texel);
            if (field.Lit[j * size + i] > 0.5f) break;
            end += 0.1;
        }
        Assert.InRange(end, 1.0 + height / tangent - 1.5, 1.0 + height / tangent + 1.5);
        Assert.Equal(1f, field.Lit[(int)(size / 2 + 60 * towardZ) * size + (int)(size / 2 + 60 * towardX)]);
    }

    [Fact]
    public void TheRepeatingSquareHasNoEdge()
    {
        var field = new ReliefField(256, 0.5, repeats: true);
        field.Stamp(LunarRelief.RepeatingCraters(128.0, 1.0, 8.0, 7));
        field.Illuminate(0.9, 0.3, 0.19);
        double Step(System.Func<int, float> a, System.Func<int, float> b) =>
            Enumerable.Range(0, 256).Average(k => System.Math.Abs(a(k) - b(k)));
        double inside = Step(k => field.HeightM[k * 256 + 100], k => field.HeightM[k * 256 + 101]);
        Assert.InRange(Step(k => field.HeightM[k * 256], k => field.HeightM[k * 256 + 255]), 0.0, 3.0 * inside);
        double lit = Step(k => field.Lit[k * 256 + 100], k => field.Lit[k * 256 + 101]);
        Assert.InRange(Step(k => field.Lit[k * 256], k => field.Lit[k * 256 + 255]), 0.0, 3.0 * lit);
    }
}
