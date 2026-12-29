namespace Exosphere.Simulation.Campaign;

using System.Text.Json;
using System.Text.Json.Serialization;

[JsonConverter(typeof(JsonStringEnumConverter<MissionMetric>))]
public enum MissionMetric
{
    PeakAltitudeM,
    PeakSurfaceSpeedMps,
    PeakInertialSpeedMps,
    MaximumDynamicPressurePa,
    MaximumGForce,
    MaximumDownrangeM,
    CompletedOrbits,
    CompletedLunarOrbits,
    DockingAchieved,
    MaximumAngularRateDegPerS,
    EmergencyControlRecovered,
    ElapsedSeconds,
    CrewAlive,
    VesselDestroyed,
    Splashdown,
    LandingMissDistanceM,
    PhaseReached,
}

[JsonConverter(typeof(JsonStringEnumConverter<MissionComparison>))]
public enum MissionComparison
{
    AtLeast,
    AtMost,
    Between,
    True,
    False,
    Reached,
}

public sealed class MissionRuleDefinition
{
    public string Id { get; set; } = "";
    public string TitleEn { get; set; } = "";
    public string TitleEs { get; set; } = "";
    public MissionMetric Metric { get; set; }
    public MissionComparison Comparison { get; set; }
    public double Target { get; set; }
    public double? UpperTarget { get; set; }
    public string ExpectedText { get; set; } = "";
    public bool Required { get; set; } = true;
}

/// <summary>
/// One step of the in-flight mission guide: what to do now, in plain words, and the keys that
/// do it. A step is done once its phase is reached or its objective passes.
/// </summary>
public sealed class MissionProcedureStep
{
    public string Id { get; set; } = "";
    public string TitleEn { get; set; } = "";
    public string TitleEs { get; set; } = "";
    public string HintEn { get; set; } = "";
    public string HintEs { get; set; } = "";
    public string DoneWhenPhase { get; set; } = "";
    public string DoneWhenObjectiveId { get; set; } = "";
}

public sealed class MissionRewardDefinition
{
    public string Id { get; set; } = "";
    public int Amount { get; set; }
    public List<string> UnlockIds { get; set; } = new();
}

public sealed class MissionAnomalyDefinition
{
    public string Id { get; set; } = "";
    public string DescriptionEn { get; set; } = "";
    public string DescriptionEs { get; set; } = "";
    public bool EnabledByDefault { get; set; }
}

public sealed class MissionSourceDefinition
{
    public string Id { get; set; } = "";
    public string Url { get; set; } = "";
    public DateOnly AccessedDate { get; set; }
    public string Description { get; set; } = "";
}

/// <summary>
/// The dated environment a historical mission flies in (environment plan E5): its launch epoch
/// with the IERS Earth orientation and the DE440 ephemeris, plus the launch-day products it
/// declares (envdata ids). Applied by <see cref="MissionEnvironment"/>.
/// </summary>
public sealed class MissionDatedEnvironmentDefinition
{
    /// <summary>Measured wind profile (<c>winds/&lt;id&gt;.bin</c>), e.g. the launch-day sounding.</summary>
    public string WindProfileId { get; set; } = "";
    /// <summary>Upper-atmosphere wind stacked above the profile (<c>winds/&lt;id&gt;.bin</c>, HWM14).</summary>
    public string UpperWindProfileId { get; set; } = "";
    /// <summary>Dated thermosphere (<c>atmosphere/&lt;id&gt;.bin</c>, NRLMSIS 2.1).</summary>
    public string ThermosphereId { get; set; } = "";
}

/// <summary>Where the real spacecraft came down.</summary>
public sealed class MissionLandingReference
{
    public double LatitudeDeg { get; set; }
    public double LongitudeDeg { get; set; }
    public string SourceId { get; set; } = "";
}

public sealed class MissionDefinition
{
    public string Id { get; set; } = "";
    public int Sequence { get; set; }
    public string Program { get; set; } = "";
    public string TitleEn { get; set; } = "";
    public string TitleEs { get; set; } = "";
    public string SummaryEn { get; set; } = "";
    public string SummaryEs { get; set; } = "";
    public DateOnly HistoricalDate { get; set; }

    /// <summary>
    /// Launch epoch (range zero for Apollo) as an ISO-8601 UTC instant, e.g.
    /// "1969-07-16T13:32:00Z" (environment plan E1.3). It must fall on
    /// <see cref="HistoricalDate"/> and cite <see cref="LaunchEpochSourceId"/>, one of
    /// <see cref="Sources"/>, with the quoted text in <see cref="LaunchEpochEvidence"/>.
    /// </summary>
    public string LaunchEpochUtc { get; set; } = "";
    public string LaunchEpochSourceId { get; set; } = "";
    public string LaunchEpochEvidence { get; set; } = "";
    /// <summary>Optional: fly this mission in its dated environment (environment plan E5).</summary>
    public MissionDatedEnvironmentDefinition? DatedEnvironment { get; set; }
    public MissionLandingReference? LandingReference { get; set; }
    public string VehicleVariantId { get; set; } = "";
    public string LaunchSiteId { get; set; } = "";
    public string FlightProfileId { get; set; } = "";
    public List<string> CrewIds { get; set; } = new();
    public List<string> PrerequisiteMissionIds { get; set; } = new();
    public List<MissionRuleDefinition> Objectives { get; set; } = new();
    public List<MissionRuleDefinition> Limits { get; set; } = new();
    public List<MissionAnomalyDefinition> Anomalies { get; set; } = new();
    public List<MissionRewardDefinition> Rewards { get; set; } = new();
    public List<MissionSourceDefinition> Sources { get; set; } = new();
    public List<MissionProcedureStep> Procedure { get; set; } = new();

    public void Validate()
    {
        RequireText(Id, nameof(Id));
        RequireText(Program, nameof(Program));
        RequireText(TitleEn, nameof(TitleEn));
        RequireText(TitleEs, nameof(TitleEs));
        RequireText(SummaryEn, nameof(SummaryEn));
        RequireText(SummaryEs, nameof(SummaryEs));
        RequireText(VehicleVariantId, nameof(VehicleVariantId));
        RequireText(LaunchSiteId, nameof(LaunchSiteId));
        RequireText(FlightProfileId, nameof(FlightProfileId));
        if (Sequence <= 0 || HistoricalDate == default || Objectives.Count == 0
            || Sources.Count == 0)
            throw new InvalidDataException($"Mission '{Id}' is incomplete.");

        RequireUnique(CrewIds, "crew");
        RequireUnique(PrerequisiteMissionIds, "prerequisite");
        ValidateRules(Objectives, "objective");
        ValidateRules(Limits, "limit");
        RequireUnique(Anomalies.Select(item => item.Id), "anomaly");
        RequireUnique(Rewards.Select(item => item.Id), "reward");
        RequireUnique(Sources.Select(item => item.Id), "source");
        ParseLaunchEpoch();
        RequireText(LaunchEpochEvidence, nameof(LaunchEpochEvidence));
        if (Sources.All(source => source.Id != LaunchEpochSourceId))
            throw new InvalidDataException(
                $"Mission '{Id}' launch epoch cites unknown source '{LaunchEpochSourceId}'.");
        if (DatedEnvironment is { } dated && string.IsNullOrWhiteSpace(dated.WindProfileId)
            && !string.IsNullOrWhiteSpace(dated.UpperWindProfileId))
            throw new InvalidDataException(
                $"Mission '{Id}' stacks an upper wind without a wind profile to stack it on.");
        if (LandingReference is { } landing
            && (System.Math.Abs(landing.LatitudeDeg) > 90.0 || System.Math.Abs(landing.LongitudeDeg) > 180.0
                || Sources.All(source => source.Id != landing.SourceId)))
            throw new InvalidDataException($"Mission '{Id}' has an invalid landing place or cites no source for it.");
        if (LandingReference == null && Objectives.Any(rule => rule.Metric == MissionMetric.LandingMissDistanceM))
            throw new InvalidDataException($"Mission '{Id}' measures its landing against no place.");
        RequireUnique(Procedure.Select(item => item.Id), "procedure step");
        foreach (var step in Procedure)
        {
            RequireText(step.TitleEn, "procedure title");
            RequireText(step.TitleEs, "procedure title");
            if (string.IsNullOrWhiteSpace(step.DoneWhenPhase) == string.IsNullOrWhiteSpace(step.DoneWhenObjectiveId))
                throw new InvalidDataException(
                    $"Mission '{Id}' procedure step '{step.Id}' needs exactly one of a phase or an objective.");
            if (!string.IsNullOrWhiteSpace(step.DoneWhenObjectiveId)
                && Objectives.All(rule => rule.Id != step.DoneWhenObjectiveId))
                throw new InvalidDataException(
                    $"Mission '{Id}' procedure step '{step.Id}' references unknown objective '{step.DoneWhenObjectiveId}'.");
        }

        foreach (var anomaly in Anomalies)
        {
            RequireText(anomaly.DescriptionEn, "anomaly description");
            RequireText(anomaly.DescriptionEs, "anomaly description");
        }
        foreach (var reward in Rewards)
        {
            if (reward.Amount < 0)
                throw new InvalidDataException(
                    $"Mission '{Id}' reward '{reward.Id}' is negative.");
            RequireUnique(reward.UnlockIds, $"reward '{reward.Id}' unlock");
        }
        foreach (var source in Sources)
        {
            RequireText(source.Url, "source URL");
            RequireText(source.Description, "source description");
            if (!Uri.TryCreate(source.Url, UriKind.Absolute, out _)
                || source.AccessedDate == default)
                throw new InvalidDataException(
                    $"Mission '{Id}' source '{source.Id}' is invalid.");
        }
    }

    /// <summary>The launch epoch as UTC seconds since J2000 (<see cref="Environment.TimeScales"/> count).</summary>
    public double LaunchEpochUtcSeconds()
    {
        var (year, month, day, hour, minute, second) = ParseLaunchEpoch();
        return Environment.TimeScales.UtcSecondsFromCalendar(year, month, day, hour, minute, second);
    }

    /// <summary>The launch epoch as TDB seconds since J2000: the dated simulation time at launch.</summary>
    public double LaunchEpochTdbSeconds(Environment.TimeScales scales) =>
        scales.UtcToTdb(LaunchEpochUtcSeconds());

    private (int, int, int, int, int, double) ParseLaunchEpoch()
    {
        var match = System.Text.RegularExpressions.Regex.Match(LaunchEpochUtc,
            @"^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2}(?:\.\d+)?)Z$");
        if (!match.Success)
            throw new InvalidDataException(
                $"Mission '{Id}' launch epoch '{LaunchEpochUtc}' is not an ISO-8601 UTC instant ending in Z.");
        int year = int.Parse(match.Groups[1].Value), month = int.Parse(match.Groups[2].Value),
            day = int.Parse(match.Groups[3].Value);
        if (new DateOnly(year, month, day) != HistoricalDate)
            throw new InvalidDataException(
                $"Mission '{Id}' launch epoch {LaunchEpochUtc} is not on its historical date {HistoricalDate}.");
        return (year, month, day, int.Parse(match.Groups[4].Value), int.Parse(match.Groups[5].Value),
            double.Parse(match.Groups[6].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    public static MissionDefinition LoadFromJson(string path)
    {
        var definition = JsonSerializer.Deserialize<MissionDefinition>(
            File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"Empty mission definition '{path}'.");
        definition.Validate();
        return definition;
    }

    private void ValidateRules(
        IReadOnlyCollection<MissionRuleDefinition> rules,
        string kind)
    {
        RequireUnique(rules.Select(rule => rule.Id), kind);
        foreach (var rule in rules)
        {
            RequireText(rule.TitleEn, $"{kind} title");
            RequireText(rule.TitleEs, $"{kind} title");
            if (!double.IsFinite(rule.Target)
                || rule.UpperTarget is { } upper && !double.IsFinite(upper)
                || rule.Comparison == MissionComparison.Between
                    && (rule.UpperTarget is not { } maximum
                        || maximum < rule.Target)
                || rule.Comparison == MissionComparison.Reached
                    && string.IsNullOrWhiteSpace(rule.ExpectedText)
                || rule.Metric == MissionMetric.PhaseReached
                    && rule.Comparison != MissionComparison.Reached
                || rule.Metric != MissionMetric.PhaseReached
                    && rule.Comparison == MissionComparison.Reached)
                throw new InvalidDataException(
                    $"Mission '{Id}' {kind} '{rule.Id}' is invalid.");
        }
    }

    private void RequireUnique(IEnumerable<string> values, string kind)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string value in values)
        {
            RequireText(value, kind);
            if (!seen.Add(value))
                throw new InvalidDataException(
                    $"Mission '{Id}' contains duplicate {kind} '{value}'.");
        }
    }

    private static void RequireText(string value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException($"Mission definition requires {field}.");
    }

    internal static JsonSerializerOptions JsonOptions { get; } = new()
    {
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        Converters =
        {
            new JsonStringEnumConverter<MissionMetric>(
                JsonNamingPolicy.SnakeCaseLower),
            new JsonStringEnumConverter<MissionComparison>(
                JsonNamingPolicy.SnakeCaseLower),
        },
    };
}

public sealed class MissionDefinitionCatalog
{
    private readonly Dictionary<string, MissionDefinition> _definitions;

    private MissionDefinitionCatalog(IEnumerable<MissionDefinition> definitions)
    {
        _definitions = new(StringComparer.Ordinal);
        foreach (var definition in definitions.OrderBy(item => item.Sequence))
        {
            definition.Validate();
            if (!_definitions.TryAdd(definition.Id, definition))
                throw new InvalidDataException(
                    $"Duplicate mission definition '{definition.Id}'.");
        }
        if (_definitions.Values.Select(item => item.Sequence).Distinct().Count()
            != _definitions.Count)
            throw new InvalidDataException("Mission sequence numbers must be unique.");
    }

    public IReadOnlyDictionary<string, MissionDefinition> Definitions => _definitions;
    public IReadOnlyList<MissionDefinition> Ordered =>
        _definitions.Values.OrderBy(item => item.Sequence).ToArray();
    public MissionDefinition this[string id] => _definitions[id];

    public static MissionDefinitionCatalog LoadFromDirectory(string directory) =>
        new(Directory.GetFiles(directory, "*.json")
            .Order()
            .Select(MissionDefinition.LoadFromJson));
}
