namespace ExosphereSimulation.Tests;

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Exosphere.Simulation.Flight;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Opt-in experiment runner for Flight 15 campaigns (docs/audits/flight15_fixed_arm_control.md).
/// It flies the same arrivals, sampling and bands as <see cref="Flight15DispersionTests"/>, and
/// writes one row per flight as each completes, plus the per-event telemetry of
/// <see cref="Flight15CampaignRecorder"/>, so an interrupted run keeps its evidence. Set
/// <c>EXOSPHERE_F15_EXPERIMENT=1</c> and <c>EXOSPHERE_F15_OUT</c>; without them this test does nothing.
/// <list type="bullet">
/// <item><c>EXOSPHERE_F15_CELLS</c>: <c>day:seed:hz</c> separated by <c>;</c>.</item>
/// <item><c>EXOSPHERE_F15_INDICES</c>: <c>0-99</c> or a comma list (default all 100).</item>
/// <item><c>EXOSPHERE_F15_PROFILE</c>: <c>game</c>, <c>held</c> or a profile JSON path.</item>
/// <item><c>EXOSPHERE_F15_EDIT</c>: <c>Path.To.Property=value</c> separated by <c>;</c> (ablations).</item>
/// <item><c>EXOSPHERE_F15_TRACE</c>: <c>1</c> writes a dense trace per flight.</item>
/// </list>
/// The bands and arrival draws are the executable definitions; nothing here relaxes them.
/// </summary>
public sealed class Flight15CampaignRunner(ITestOutputHelper output)
{
    public const string FlightHeader =
        "day,seed,hz,index,north,upstream,mass,floor,slew,caught,classification,outcome,ignitionClearance,ignitionSpeed,ignitionMiss," +
        "holdEnd,pitchOnset,upright,speedRiseDatum,surfaceRise,peakDatum,peakSurface,threeToTwo,twoToOne,cutoff,steps,runtimeS";

    [Fact]
    public void RunConfiguredCampaign()
    {
        if (System.Environment.GetEnvironmentVariable("EXOSPHERE_F15_EXPERIMENT") != "1") return;
        string outDir = System.Environment.GetEnvironmentVariable("EXOSPHERE_F15_OUT")
            ?? throw new InvalidOperationException("EXOSPHERE_F15_OUT is required.");
        Directory.CreateDirectory(outDir);
        string data = SaturnVAscentFlight.DataDirectory();
        string profileName = System.Environment.GetEnvironmentVariable("EXOSPHERE_F15_PROFILE") ?? "held";
        string profilePath = profileName switch
        {
            "game" => Path.Combine(data, "flight_profiles", "starship_flight15_v3_catch.json"),
            "held" => Flight15DispersionTests.Fixture(data, "held_start.json"),
            _ => profileName,
        };
        string edits = System.Environment.GetEnvironmentVariable("EXOSPHERE_F15_EDIT") ?? "";
        bool trace = System.Environment.GetEnvironmentVariable("EXOSPHERE_F15_TRACE") == "1";
        int[] indices = ParseIndices(System.Environment.GetEnvironmentVariable("EXOSPHERE_F15_INDICES") ?? "0-99");
        var cells = (System.Environment.GetEnvironmentVariable("EXOSPHERE_F15_CELLS") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.Split(':').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray()).ToArray();
        int parallel = int.TryParse(System.Environment.GetEnvironmentVariable("EXOSPHERE_F15_PARALLEL"), out int p) ? p
            : System.Math.Min(10, System.Environment.ProcessorCount);

        File.WriteAllText(Path.Combine(outDir, "experiment.txt"), string.Join("\n",
            $"profile={profilePath}", $"profileSha256={Sha(profilePath)}", $"edits={edits}", $"indices={string.Join(',', indices)}",
            $"cells={string.Join(';', cells.Select(c => string.Join(':', c)))}", $"trace={trace}", $"parallel={parallel}",
            $"startedUtc={DateTime.UtcNow:O}") + "\n");
        string flightsPath = Path.Combine(outDir, "flights.csv");
        string eventsPath = Path.Combine(outDir, "events.csv");
        if (!File.Exists(flightsPath)) File.WriteAllText(flightsPath, FlightHeader + "\n");
        if (!File.Exists(eventsPath)) File.WriteAllText(eventsPath, "day,seed,hz,index," + Flight15CampaignRecorder.EventHeader + "\n");
        if (trace) Directory.CreateDirectory(Path.Combine(outDir, "trace"));
        var gate = new object();
        foreach (var cell in cells)
        {
            int day = cell[0], seed = cell[1], hz = cell[2];
            var wind = Flight15DispersionTests.Sounding(data, day);
            var samples = Flight15DispersionTests.Samples(seed);
            var results = indices.AsParallel().WithDegreeOfParallelism(parallel).Select(i =>
            {
                var s = samples[i];
                var profile = TowerCatchBurnDefinition.LoadFromJson(profilePath);
                ApplyEdits(profile, edits);
                var recorder = new Flight15CampaignRecorder(trace);
                Flight15CatchBench? last = null;
                var watch = Stopwatch.StartNew();
                var f = Flight15DispersionTests.Fly(s, wind, data, hz, profile, b => { last = b; recorder.Observe(b); });
                watch.Stop();
                if (last != null) recorder.Finish(last);
                string cls = Classify(f);
                string row = string.Join(",", day, seed, hz, i, R(s.North), R(s.Upstream), R(s.Mass), R(s.Floor), R(s.Slew),
                    f.Caught, cls, f.Outcome.Replace(',', ';'), R(f.IgnitionClearanceM), R(f.IgnitionSpeedMps), R(f.IgnitionMissM),
                    R(f.HoldEndS), R(f.PitchUpStartS), R(f.VerticalS), R(f.SpeedRiseMps), R(f.SurfaceSpeedRiseMps),
                    R(f.PeakDecelerationMps2), R(f.SurfacePeakMps2), R(f.ThreeToTwoS), R(f.TwoToOneS), R(f.BurnS), f.Steps,
                    watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture));
                string prefix = $"{day},{seed},{hz},{i},";
                lock (gate)
                {
                    File.AppendAllText(flightsPath, row + "\n");
                    File.AppendAllText(eventsPath, string.Concat(recorder.Events.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                        .Select(l => prefix + l + "\n")));
                    if (trace)
                        File.WriteAllText(Path.Combine(outDir, "trace", $"{day}_{seed}_{hz}_{i}.csv"),
                            Flight15CampaignRecorder.TraceHeader + "\n" + recorder.Trace);
                }
                return (i, cls);
            }).ToArray();
            int caught = results.Count(r => r.cls.StartsWith("catch", StringComparison.Ordinal));
            int all = results.Count(r => r.cls == "catch-all");
            string summary = $"day={day} seed={seed} Hz={hz} n={results.Length} caught={caught} all={all}";
            output.WriteLine(summary);
            lock (gate) File.AppendAllText(Path.Combine(outDir, "summary.txt"), summary + "\n");
        }
    }

    /// <summary>catch-all, catch-out:&lt;failed bands&gt;, or miss:&lt;phase and reason&gt;.</summary>
    internal static string Classify(Flight15FlownLandingBurnTests.FlownBurn f)
    {
        if (!f.Caught)
        {
            var words = f.Outcome.Split(' ');
            return "miss:" + string.Join('-', words.Take(2)).Replace(',', ';');
        }
        var failed = new List<string>();
        void Band(string name, double value, double lo, double hi) { if (!(value >= lo && value <= hi)) failed.Add(name); }
        Band("upright", System.Math.Round(f.VerticalS, 9), 4.5, 6.5);
        Band("peakDatum", f.PeakDecelerationMps2, 0, 15);
        Band("3to2", f.ThreeToTwoS, 9, 14);
        Band("2to1", f.TwoToOneS, 16, 18.5);
        Band("cutoff", f.BurnS, 17.6, 19.6);
        Band("holdEnd", f.HoldEndS, 3, 3.75);
        Band("pitchOnset", f.PitchUpStartS, 3, 3.75);
        Band("rise", f.SurfaceSpeedRiseMps, 0, 1);
        Band("peakSurface", f.SurfacePeakMps2, 0, 15);
        return failed.Count == 0 ? "catch-all" : "catch-out:" + string.Join('+', failed);
    }

    private static void ApplyEdits(object root, string edits)
    {
        foreach (var edit in edits.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var (path, value) = (edit[..edit.IndexOf('=')], edit[(edit.IndexOf('=') + 1)..]);
            object target = root;
            var parts = path.Split('.');
            for (int k = 0; k < parts.Length - 1; k++)
                target = Property(target, parts[k]).GetValue(target) ?? throw new InvalidOperationException($"{path}: null at {parts[k]}");
            var property = Property(target, parts[^1]);
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            property.SetValue(target, Convert.ChangeType(value, type, CultureInfo.InvariantCulture));
        }

        static PropertyInfo Property(object target, string name) =>
            target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"Unknown property {name} on {target.GetType().Name}.");
    }

    private static int[] ParseIndices(string text) => text.Contains('-')
        ? Enumerable.Range(int.Parse(text.Split('-')[0], CultureInfo.InvariantCulture),
            int.Parse(text.Split('-')[1], CultureInfo.InvariantCulture) - int.Parse(text.Split('-')[0], CultureInfo.InvariantCulture) + 1).ToArray()
        : text.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static string R(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
