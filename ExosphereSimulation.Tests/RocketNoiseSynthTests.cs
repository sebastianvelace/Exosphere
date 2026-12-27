namespace ExosphereSimulation.Tests;

using System.Numerics;
using Exosphere.Simulation.Acoustics;
using Xunit;

/// <summary>The synthesised roar, analysed as a recording is: spectrum, lines, loudness and crackle.</summary>
public sealed class RocketNoiseSynthTests
{
    private const double SampleRate = 44_100.0;
    private const string Starship = "starship_flight7_block2_2025.json";
    private const string SaturnV = "apollo8_saturn5_as503_1968.json";
    private const string Falcon9 = "falcon9_block5_standard_2025.json";
    private const string Redstone = "mercury_redstone3_freedom7_1961.json";

    /// <summary>Exhaust speed (m/s) and effective diameter (m) at liftoff, from thrust, impulse and nozzles.</summary>
    [Theory]
    [InlineData(Starship, 3_111.0, 7.47)]
    [InlineData(SaturnV, 2_601.0, 7.95)]
    [InlineData(Falcon9, 2_765.0, 2.76)]
    [InlineData(Redstone, 2_108.0, 0.77)]
    public void ThePeakFollowsTheStrouhalNumberAndTheHighsFallTenDecibelsPerDecade(
        string variant, double speedMps, double diameterM)
    {
        double expected = 0.02 * speedMps / diameterM;
        var roar = AtChaseCamera(variant);
        Assert.InRange(roar.PeakHz / expected, 0.97, 1.03);

        var spectrum = Spectrum(Record(roar with { CornerHz = SampleRate }, 1 << 23));
        double peak = Enumerable.Range(-20, 45).Select(i => expected * System.Math.Pow(10.0, i / 30.0))
            .Where(f => f > 2.0).MaxBy(f => ThirdOctave(spectrum, f));
        Assert.InRange(10.0 * System.Math.Log10(peak / expected), -1.5, 1.5);

        // Least squares over one-third octaves from 2 to 20 times the peak.
        var bands = Enumerable.Range(0, 11).Select(i => 2.0 * expected * System.Math.Pow(10.0, i / 10.0)).ToArray();
        double meanX = bands.Average(System.Math.Log10);
        var levels = bands.Select(f => 10.0 * System.Math.Log10(ThirdOctave(spectrum, f))).ToArray();
        double meanY = levels.Average();
        double slope = bands.Zip(levels, (f, l) => (System.Math.Log10(f) - meanX) * (l - meanY)).Sum()
            / bands.Sum(f => System.Math.Pow(System.Math.Log10(f) - meanX, 2.0));
        Assert.InRange(slope, -13.0, -7.0);

        // No line stands more than 6 dB above the noise around it.
        for (int k = 40; k < 15_000; k++)
        {
            double around = 0.0;
            for (int j = 1; j <= 8; j++) around += spectrum[k - 2 - j] + spectrum[k + 2 + j];
            Assert.True(spectrum[k] < 4.0 * around / 16.0, $"line at {k * BinHz:F1} Hz");
        }
    }

    /// <summary>
    /// Derivative skewness above 3 is heard as crackle and above 9 as intense crackle (Bassett et al. 2021).
    /// </summary>
    [Theory]
    [InlineData(Starship)]
    [InlineData(SaturnV)]
    [InlineData(Falcon9)]
    public void LaunchersCrackleNearThePad(string variant) =>
        Assert.True(DerivativeSkewness(Record(AtChaseCamera(variant), 1 << 21)) > 3.0);

    /// <summary>The slow, thin plumes of the lunar module and the service module would not, even in air.</summary>
    [Theory]
    [InlineData(12.0e3, 2_765.0, 0.78)]
    [InlineData(34.0e3, 2_765.0, 1.45)]
    [InlineData(70.0e3, 2_795.0, 2.50)]
    public void SmallEnginesDoNotCrackle(double thrustN, double speedMps, double diameterM)
    {
        double watts = LaunchAcoustics.SoundPowerW(thrustN, speedMps);
        double peak = LaunchAcoustics.PeakFrequencyHz(speedMps, diameterM);
        var roar = new Roar(1.0, peak, SampleRate, LaunchAcoustics.ShockShare(watts, peak));
        Assert.InRange(DerivativeSkewness(Record(roar, 1 << 21)), -1.0, 1.0);
    }

    /// <summary>
    /// Gee et al. 2024: Starship's A-weighted maximum was about 105 dBA at 10 km, and Falcon 9's 17.3 dB less.
    /// The unweighted levels differ by 12.9 dB, so the highs that survive the path decide the rest.
    /// </summary>
    [Theory]
    [InlineData(Starship, 105.0)]
    [InlineData(Falcon9, 87.7)]
    public void TheWeightedLevelTenKilometresAwayIsTheMeasuredOne(string variant, double publishedDbA)
    {
        var roar = LaunchAcousticsTests.LoudestOnGround(LaunchAcousticsTests.Liftoff(variant), 10_000.0);
        var spectrum = Spectrum(Record(roar, 1 << 21));
        double all = 0.0, weighted = 0.0;
        for (int k = 1; k < spectrum.Length; k++)
        {
            all += spectrum[k];
            weighted += spectrum[k] * AWeight(k * BinHz);
        }
        double level = LaunchAcoustics.LevelDb(roar.MeanSquarePa2 * weighted / all);
        Assert.InRange(level, publishedDbA - 3.0, publishedDbA + 3.0);
    }

    [Theory]
    [InlineData(8.0, 44_100.0, 0.6, 0.0)]
    [InlineData(8.0, 44_100.0, 0.6, 20.0)]
    [InlineData(20.0, 200.0, 0.6, 20.0)]
    [InlineData(55.0, 1_000.0, 0.3, 20.0)]
    [InlineData(80.0, 500.0, 0.0, 20.0)]
    public void TheVoiceHasUnitRmsWhateverThePath(double peakHz, double cornerHz, double shockShare, double floorHz)
    {
        var samples = Record(new Roar(1.0, peakHz, cornerHz, shockShare), 1 << 22, floorHz);
        Assert.InRange(20.0 * System.Math.Log10(Rms(samples)), -0.6, 0.6);
        Assert.InRange(samples.Average(), -0.01, 0.01);
    }

    /// <summary>
    /// What is played starts at 20 Hz. The part of the roar above it keeps its spectrum and its crackle, and a
    /// vehicle whose power is mostly infrasound plays that much quieter.
    /// </summary>
    [Theory]
    [InlineData(Starship, 0.25, 0.45)]
    [InlineData(Redstone, 0.85, 1.0)]
    public void OnlyInfrasoundIsLeftOut(string variant, double lowestShare, double highestShare)
    {
        var roar = AtChaseCamera(variant);
        var whole = Spectrum(Record(roar, 1 << 22));
        var played = Record(roar, 1 << 22, LaunchAcoustics.AudibleFloorHz);
        var heard = Spectrum(played);
        double share = roar.AudiblePa2 / roar.MeanSquarePa2;
        Assert.InRange(share, lowestShare, highestShare);
        foreach (double f in new[] { 63.0, 250.0, 1_000.0, 4_000.0 })
            Assert.InRange(10.0 * System.Math.Log10(share * ThirdOctave(heard, f) / ThirdOctave(whole, f)), -0.7, 0.7);
        Assert.InRange(DerivativeSkewness(played) / DerivativeSkewness(Record(roar, 1 << 22)), 0.95, 1.05);
    }

    [Fact]
    public void SilenceIsExactAndLevelChangesGlide()
    {
        var synth = new RocketNoiseSynth(SampleRate, 7);
        var buffer = new float[735];
        synth.Fill(buffer, 0f);
        Assert.All(buffer, s => Assert.Equal(0f, s));
        synth.Fill(buffer, 1f);
        Assert.InRange(System.Math.Abs(buffer[0]), 0.0, 0.02);
        for (int i = 0; i < 200; i++) synth.Fill(buffer, 1f);
        synth.Fill(buffer, 0f);
        synth.Fill(buffer, 0f);
        Assert.All(buffer, s => Assert.Equal(0f, s));
    }

    /// <summary>What the chase camera's 186 m hears of a vehicle just off its pad.</summary>
    private static Roar AtChaseCamera(string variant)
    {
        var exhaust = LaunchAcousticsTests.Liftoff(variant);
        var plume = PlumeState.At(0.0, Exosphere.Simulation.Math.Vector3d.Zero, Exosphere.Simulation.Math.Vector3d.Zero,
            -Exosphere.Simulation.Math.Vector3d.Up, 5.0, 1.225, exhaust);
        return plume.HeardAt(new Exosphere.Simulation.Math.Vector3d(186.0, 0.0, 0.0), 1.225, 340.3);
    }

    private static float[] Record(Roar roar, int count, double floorHz = 0.0)
    {
        var synth = new RocketNoiseSynth(SampleRate, 20_261_227, floorHz);
        synth.Tune(roar.PeakHz, roar.CornerHz, roar.ShockShare);
        synth.Fill(new float[44_100], 1f);   // past the start of the filters
        var samples = new float[count];
        synth.Fill(samples, 1f);
        return samples;
    }

    private static double Rms(float[] samples) => System.Math.Sqrt(samples.Average(s => (double)s * s));

    private static double DerivativeSkewness(float[] samples)
    {
        double second = 0.0, third = 0.0;
        for (int i = 1; i < samples.Length; i++)
        {
            double d = samples[i] - samples[i - 1];
            second += d * d;
            third += d * d * d;
        }
        return third / samples.Length / System.Math.Pow(second / samples.Length, 1.5);
    }

    private const int Block = 1 << 17;
    private const double BinHz = SampleRate / Block;

    private static double AWeight(double f)
    {
        double f2 = f * f;
        double r = 12_194.0 * 12_194.0 * f2 * f2 / ((f2 + 20.6 * 20.6)
            * System.Math.Sqrt((f2 + 107.7 * 107.7) * (f2 + 737.9 * 737.9)) * (f2 + 12_194.0 * 12_194.0));
        return r * r * 1.585;
    }

    private static double ThirdOctave(double[] spectrum, double centreHz)
    {
        int low = (int)System.Math.Round(centreHz / System.Math.Pow(10.0, 0.05) / BinHz);
        int high = (int)System.Math.Round(centreHz * System.Math.Pow(10.0, 0.05) / BinHz);
        double sum = 0.0;
        for (int k = low; k < high; k++) sum += spectrum[k];
        return sum / (high - low) * centreHz;
    }

    /// <summary>Mean power spectrum of Hann-windowed blocks.</summary>
    private static double[] Spectrum(float[] samples)
    {
        var power = new double[Block / 2];
        var x = new Complex[Block];
        for (int start = 0; start + Block <= samples.Length; start += Block)
        {
            for (int i = 0; i < Block; i++)
                x[i] = samples[start + i] * (0.5 - 0.5 * System.Math.Cos(2.0 * System.Math.PI * i / Block));
            Transform(x);
            for (int k = 0; k < power.Length; k++)
                power[k] += x[k].Real * x[k].Real + x[k].Imaginary * x[k].Imaginary;
        }
        return power;
    }

    private static void Transform(Complex[] x)
    {
        for (int i = 1, j = 0; i < x.Length; i++)
        {
            int bit = x.Length >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (x[i], x[j]) = (x[j], x[i]);
        }
        for (int size = 2; size <= x.Length; size <<= 1)
        {
            var turn = Complex.FromPolarCoordinates(1.0, -2.0 * System.Math.PI / size);
            for (int start = 0; start < x.Length; start += size)
            {
                var w = Complex.One;
                for (int k = 0; k < size / 2; k++)
                {
                    var even = x[start + k];
                    var odd = w * x[start + k + size / 2];
                    x[start + k] = even + odd;
                    x[start + k + size / 2] = even - odd;
                    w *= turn;
                }
            }
        }
    }
}
