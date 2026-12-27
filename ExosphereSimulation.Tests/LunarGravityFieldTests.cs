namespace ExosphereSimulation.Tests;

using System.Diagnostics;
using System.Text.Json;
using Exosphere.Simulation;
using Exosphere.Simulation.Campaign;
using Exosphere.Simulation.Environment;
using Exosphere.Simulation.Math;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Environment plan E3.1 and E3.3: the DE440 lunar principal-axes orientation against SPICE
/// (fixture from tools/envdata/fixtures/lunar_orientation.py), the GRGM1200A and EGM2008 fields
/// loaded from their products, and the truncation analysis that sets the lunar degree.
/// </summary>
public sealed class LunarGravityFieldTests(ITestOutputHelper output)
{
    private const double MoonRadiusM = 1737400.0;

    [Fact]
    public void LunarPrincipalAxesMatchSpice()
    {
        var orientation = LunarPrincipalAxesOrientation.LoadFromDataDirectory(DataDirectory());
        var moon = new CelestialBody { Id = "moon", Orientation = orientation };
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(),
            "ExosphereSimulation.Tests", "Fixtures", "environment", "lunar_orientation.json")));
        double worstSurface = 0.0, worstOmega = 0.0;
        foreach (var instant in fixture.RootElement.GetProperty("instants").EnumerateArray())
        {
            double t = instant.GetProperty("tdb_s").GetDouble();
            var expected = ReadMatrix(instant.GetProperty("icrf_to_pa"));
            double surface = Angle(orientation.IcrfToPrincipalAxes(t), expected) * MoonRadiusM;
            worstSurface = System.Math.Max(worstSurface, surface);
            moon.StateTime = t;
            var omega = orientation.SpinAxis(moon) * orientation.AngularSpeed(moon);
            var expectedOmega = IersEarthOrientation.GcrsToSimulation.Multiply(Read(instant.GetProperty("omega_icrf_rad_s")));
            worstOmega = System.Math.Max(worstOmega, (omega - expectedOmega).Magnitude / expectedOmega.Magnitude);
        }
        output.WriteLine($"lunar PA: {worstSurface * 1000:F3} mm on the surface, ω {worstOmega:E2} relative");
        Assert.True(worstSurface < 0.001, $"{worstSurface} m");
        Assert.True(worstOmega < 1e-6, $"{worstOmega}");
    }

    [Fact]
    public void FieldsLoadWithTheirPublishedConstants()
    {
        var moonField = GravityFieldProduct.Load(Path.Combine(DataDirectory(), "environment", "gravity", "grgm1200a_d120.bin"), 120);
        Assert.Equal(4.9028001224453e12, moonField.GravitationalParameter, 1);
        Assert.Equal(1738000.0, moonField.ReferenceRadius);
        var earthField = GravityFieldProduct.Load(Path.Combine(DataDirectory(), "environment", "gravity", "egm2008_d70.bin"), 70);
        Assert.Equal(3.986004415e14, earthField.GravitationalParameter, 0);
        Assert.Equal(6378136.3, earthField.ReferenceRadius);

        // Lunar surface gravity ~1.62 m/s² and EGM2008's J2 effect at the equator.
        var moonSurface = moonField.AccelerationBodyFixed(new Vector3d(1738000.0, 0, 0)).Magnitude;
        Assert.InRange(moonSurface, 1.60, 1.64);
        var earth2 = GravityFieldProduct.Load(Path.Combine(DataDirectory(), "environment", "gravity", "egm2008_d70.bin"), 2);
        var equator = earth2.AccelerationBodyFixed(new Vector3d(6378136.3, 0, 0)).Magnitude;
        var pole = earth2.AccelerationBodyFixed(new Vector3d(0, 0, 6378136.3)).Magnitude;
        // J2 makes gravity at the same radius stronger at the equator by (9/2)·J2·g ≈ 0.048 m/s².
        Assert.InRange(equator - pole, 0.045, 0.051);
    }

    [Fact]
    public void LunarTruncationAt100KilometresSetsTheDegree()
    {
        // The gravity anomaly a 100 km Apollo-style orbit feels, by truncation degree, against the
        // product's degree 120, and the cost of one evaluation.
        string path = Path.Combine(DataDirectory(), "environment", "gravity", "grgm1200a_d120.bin");
        var reference = GravityFieldProduct.Load(path, 120);
        var rng = new Random(11);
        var points = Enumerable.Range(0, 200).Select(_ =>
            new Vector3d(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, (rng.NextDouble() - 0.5) * 0.2).Normalized
            * (1738000.0 + 100000.0)).ToArray();
        var truth = points.Select(reference.AccelerationBodyFixed).ToArray();
        double anomaly = points.Select((p, i) => (truth[i] - p * (-reference.GravitationalParameter / System.Math.Pow(p.Magnitude, 3))).Magnitude).Max();
        output.WriteLine($"largest non-point-mass acceleration at 100 km: {anomaly * 1e3:F3} mm/s²");
        foreach (int degree in new[] { 20, 50, MissionEnvironment.LunarGravityDegree, 70, 100 })
        {
            var field = GravityFieldProduct.Load(path, degree);
            double worst = points.Select((p, i) => (field.AccelerationBodyFixed(p) - truth[i]).Magnitude).Max();
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 2000; i++) field.AccelerationBodyFixed(points[i % points.Length]);
            double micros = watch.Elapsed.TotalMilliseconds * 1000.0 / 2000;
            output.WriteLine($"degree {degree}: truncation {worst * 1e6:F2} µm/s² ({worst / anomaly:P2} of the anomaly), {micros:F1} µs/evaluation");
        }
        var chosen = GravityFieldProduct.Load(path, 70);
        double chosenError = points.Select((p, i) => (chosen.AccelerationBodyFixed(p) - truth[i]).Magnitude).Max();
        // Degree 70 keeps the truncation below 2 % of the anomaly at 100 km.
        Assert.True(chosenError < 0.02 * anomaly, $"{chosenError / anomaly:P2}");
    }

    [Fact]
    public void DistantFieldKeepsOnlyTheDegreesThatReachThere()
    {
        string path = Path.Combine(DataDirectory(), "environment", "gravity", "grgm1200a_d120.bin");
        var field = GravityFieldProduct.Load(path, 120);
        Assert.Equal(120, field.DegreeAt(1738000.0 + 100000.0));
        Assert.InRange(field.DegreeAt(384.4e6), 5, 6);
        // One degree more changes nothing at the precision of the central term.
        foreach (double distance in new[] { 3.0e6, 2.0e7, 384.4e6 })
        {
            var point = new Vector3d(0.6, -0.7, 0.387).Normalized * distance;
            var kept = field.AccelerationBodyFixed(point);
            var fewer = GravityFieldProduct.Load(path, field.DegreeAt(distance) - 1).AccelerationBodyFixed(point);
            Assert.True((kept - fewer).Magnitude < 1e-14 * kept.Magnitude, $"{distance:E1} m: {(kept - fewer).Magnitude / kept.Magnitude:E1}");
        }
    }

    /// <summary>
    /// Columbia's orbit after circularization at 80:11:53.63 GET was 66.1 × 54.5 n mi at 61.6 n mi
    /// (NASA SP-4029), and the mascons had drawn it to 63.7 × 56.0 at 100:40. The crew's burn data
    /// (Apollo 11 Flight Journal, 78:58:58: −140.8 ft/s along track, 74.3 ft/s up) turned a
    /// 17 m/s descent into a climb, which places the vehicle on the orbit. The plane is the 1.25° one
    /// over the landing site. The forces are the ones a vessel feels off rails in the mission's
    /// environment.
    /// </summary>
    [Fact]
    public void Apollo11OrbitDriftsToTheFlownOneInItsMissionEnvironment()
    {
        const double nmi = 1852.0, deg = MathUtils.DEG_TO_RAD, step = 20.0;
        var universe = Universe.LoadFromDataDirectory(DataDirectory());
        MissionEnvironment.Apply(universe,
            MissionDefinition.LoadFromJson(Path.Combine(DataDirectory(), "missions", "apollo11_1969.json")), DataDirectory());
        double launch = universe.CurrentTime, time = launch + 80.0 * 3600 + 11 * 60 + 53.63;
        universe.SetSimulationTime(time);
        var moon = universe.GetBody("moon")!;
        moon.GetRotatingBasis(out var prime, out var east, out var north);

        double siteLongitude = 23.473 * deg + moon.AngularSpeed * (102.76 - 80.198) * 3600, siteLatitude = 0.674 * deg;
        var site = (prime * System.Math.Cos(siteLongitude) + east * System.Math.Sin(siteLongitude)) * System.Math.Cos(siteLatitude)
            + north * System.Math.Sin(siteLatitude);
        var normal = (north * -1.0 + site * north.Dot(site)).Normalized;
        var radial = prime * System.Math.Cos(165.0 * deg) + east * System.Math.Sin(165.0 * deg);
        radial = (radial - normal * radial.Dot(normal)).Normalized;
        double apolune = MoonRadiusM + 66.1 * nmi, perilune = MoonRadiusM + 54.5 * nmi, radius = MoonRadiusM + 61.6 * nmi;
        double momentum = System.Math.Sqrt(2.0 * moon.GM * apolune * perilune / (apolune + perilune));
        double speedSquared = moon.GM * (2.0 / radius - 2.0 / (apolune + perilune));
        double climb = System.Math.Sqrt(speedSquared - momentum * momentum / (radius * radius));
        Vector3d position = radial * radius, velocity = normal.Cross(radial) * (momentum / radius) + radial * climb;

        var vessel = new Vessel();
        Vector3d Pull(double t, Vector3d relative)
        {
            universe.SetSimulationTime(t);
            return vessel.ComputeGravityAt(moon.Position + relative, universe.Bodies)
                - universe.GetReferenceFrameAcceleration(moon);
        }
        // Apolune and perilune flown over the revolution that starts at a ground elapsed time.
        (double Apolune, double Perilune) RevolutionFrom(double hours)
        {
            double highest = 0.0, lowest = double.MaxValue, start = launch + hours * 3600;
            for (; time < start + 7_130.0; time += step)
            {
                if (time >= start)
                    (highest, lowest) = (System.Math.Max(highest, position.Magnitude), System.Math.Min(lowest, position.Magnitude));
                var a1 = Pull(time, position);
                var v2 = velocity + a1 * (step / 2);
                var a2 = Pull(time + step / 2, position + velocity * (step / 2));
                var v3 = velocity + a2 * (step / 2);
                var a3 = Pull(time + step / 2, position + v2 * (step / 2));
                var v4 = velocity + a3 * step;
                var a4 = Pull(time + step, position + v3 * step);
                position += (velocity + v2 * 2 + v3 * 2 + v4) * (step / 6);
                velocity += (a1 + a2 * 2 + a3 * 2 + a4) * (step / 6);
            }
            return ((highest - MoonRadiusM) / nmi, (lowest - MoonRadiusM) / nmi);
        }

        var separation = RevolutionFrom(100.667);
        output.WriteLine($"100:40 GET: {separation.Apolune:F1} x {separation.Perilune:F1} n mi, flown 63.7 x 56.0");
        Assert.InRange(separation.Apolune, 63.7 - 1.5, 63.7 + 1.5);
        Assert.InRange(separation.Perilune, 56.0 - 1.5, 56.0 + 1.5);
    }

    private static double Angle(Matrix3x3d a, Matrix3x3d b)
    {
        var d = IersEarthOrientation.Multiply(IersEarthOrientation.Transpose(a), b);
        double sine = 0.5 * System.Math.Sqrt(System.Math.Pow(d.M32 - d.M23, 2) + System.Math.Pow(d.M13 - d.M31, 2)
            + System.Math.Pow(d.M21 - d.M12, 2));
        return System.Math.Atan2(sine, (d.M11 + d.M22 + d.M33 - 1.0) / 2.0);
    }

    private static Matrix3x3d ReadMatrix(JsonElement e)
    {
        var r = e.EnumerateArray().Select(row => row.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
        return new Matrix3x3d(r[0][0], r[0][1], r[0][2], r[1][0], r[1][1], r[1][2], r[2][0], r[2][1], r[2][2]);
    }

    private static Vector3d Read(JsonElement e) => new(e[0].GetDouble(), e[1].GetDouble(), e[2].GetDouble());

    private static string Root()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "ExosphereSimulation.sln")))
            directory = directory.Parent;
        return directory!.FullName;
    }

    private static string DataDirectory() => Path.Combine(Root(), "data");
}
