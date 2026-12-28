namespace Exosphere.Simulation.Flight;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// The published ascent sequence of one launcher family (<c>data/flight_profiles/*_ascent_*.json</c>).
/// Every value has a record in <c>data/provenance/commercial_ascent_2026.json</c>.
/// </summary>
public sealed class CommercialAscentDefinition
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("vehicle_family")] public string VehicleFamily { get; set; } = "";
    /// <summary>Climb over which the first stage pitches over (<see cref="AscentProgram"/>).</summary>
    [JsonPropertyName("gravity_turn_height_m")] public double GravityTurnHeightM { get; set; }
    /// <summary>First-stage propellant, as a fraction of its load, kept for the entry and landing burns.</summary>
    [JsonPropertyName("first_stage_reserve_fraction")] public double FirstStageReserveFraction { get; set; }
    [JsonPropertyName("separation_delay_s")] public double SeparationDelaySeconds { get; set; }
    /// <summary>From separation to the start of the second stage.</summary>
    [JsonPropertyName("second_stage_start_delay_s")] public double SecondStageStartDelaySeconds { get; set; }
    [JsonPropertyName("maximum_axial_load_g")] public double MaximumAxialLoadG { get; set; }
    /// <summary>Free-molecular heating below which the payload may lose its fairing.</summary>
    [JsonPropertyName("fairing_heating_limit_w_per_m2")] public double FairingHeatingLimitWPerM2 { get; set; }
    /// <summary>Speed each half of the fairing leaves the stack with.</summary>
    [JsonPropertyName("fairing_half_speed_mps")] public double FairingHalfSpeedMps { get; set; }

    public static CommercialAscentDefinition? LoadFor(Vessel vessel, string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        string? file = vessel.Parts.Parts.Select(part => part.Definition.VehicleFamily switch
        {
            "falcon9" => "falcon9_ascent_2025.json",
            "newglenn" => "newglenn_ascent_2026.json",
            _ => null,
        }).FirstOrDefault(name => name != null);
        return file == null ? null : LoadFromJson(Path.Combine(dataDirectory, "flight_profiles", file));
    }

    public static CommercialAscentDefinition LoadFromJson(string path)
    {
        var value = JsonSerializer.Deserialize<CommercialAscentDefinition>(File.ReadAllText(path))
            ?? throw new InvalidDataException($"Empty ascent sequence in '{path}'.");
        double[] positive = [value.GravityTurnHeightM, value.SeparationDelaySeconds, value.SecondStageStartDelaySeconds,
            value.MaximumAxialLoadG, value.FairingHeatingLimitWPerM2, value.FairingHalfSpeedMps];
        if (string.IsNullOrWhiteSpace(value.Id) || string.IsNullOrWhiteSpace(value.VehicleFamily)
            || positive.Any(v => !double.IsFinite(v) || v <= 0.0)
            || value.FirstStageReserveFraction is not (>= 0.0 and < 1.0))
            throw new InvalidDataException($"Invalid ascent sequence in '{path}'.");
        return value;
    }
}
