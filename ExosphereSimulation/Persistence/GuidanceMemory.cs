using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Exosphere.Simulation.Math;

namespace Exosphere.Simulation.Persistence;

/// <summary>
/// Carries the memory of a guidance (a mission director, an autopilot, a burn in progress) through a
/// save, field by field, so that a resumed flight goes on with the same targets, timers and latches.
/// The guidance is a live object: its read-only parts and what it refers to (vessels, bodies, scene
/// nodes) are not memory and are left out. The plans and burns it holds are rebuilt whole, and one
/// with a field that cannot be saved is an error, not a silent loss.
/// </summary>
public static class GuidanceMemory
{
    private const BindingFlags OwnFields = BindingFlags.Instance | BindingFlags.Public
        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly JsonSerializerOptions ValueOptions = new()
    {
        // An unset timer is NaN, which plain JSON numbers cannot say.
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };

    public static JsonObject Capture(object guidance)
    {
        ArgumentNullException.ThrowIfNull(guidance);
        var memory = new JsonObject();
        foreach (var field in MemoryOf(guidance))
            memory[NameOf(field)] = Write(field.GetValue(guidance), field.FieldType);
        return memory;
    }

    /// <summary>
    /// Puts a saved memory back. A field the save does not know keeps its value; nothing changes
    /// when the memory cannot be read.
    /// </summary>
    public static void Restore(object guidance, JsonObject memory)
    {
        ArgumentNullException.ThrowIfNull(guidance);
        ArgumentNullException.ThrowIfNull(memory);
        var values = new List<(FieldInfo Field, object? Value)>();
        foreach (var field in MemoryOf(guidance))
            if (memory.TryGetPropertyValue(NameOf(field), out var saved))
                values.Add((field, Read(saved, field)));
        foreach (var (field, value) in values) field.SetValue(guidance, value);
    }

    private static IEnumerable<FieldInfo> MemoryOf(object guidance) =>
        guidance.GetType().GetFields(OwnFields).Where(field => !field.IsInitOnly && IsMemory(field.FieldType));

    private static JsonNode? Write(object? value, Type declared)
    {
        if (value == null) return null;
        Type type = Nullable.GetUnderlyingType(declared) ?? declared;
        if (!IsPlan(type)) return JsonSerializer.SerializeToNode(value, type, ValueOptions);
        var plan = new JsonObject();
        foreach (var field in type.GetFields(OwnFields))
        {
            RequireMemory(field);
            plan[NameOf(field)] = Write(field.GetValue(value), field.FieldType);
        }
        return plan;
    }

    private static object? Read(JsonNode? saved, FieldInfo target)
    {
        Type type = Nullable.GetUnderlyingType(target.FieldType) ?? target.FieldType;
        if (saved == null)
            return !target.FieldType.IsValueType || type != target.FieldType ? null
                : throw new InvalidDataException($"The saved guidance has no value for '{NameOf(target)}'.");
        if (!IsPlan(type)) return saved.Deserialize(type, ValueOptions);
        object plan = RuntimeHelpers.GetUninitializedObject(type);
        foreach (var field in type.GetFields(OwnFields))
        {
            RequireMemory(field);
            if (saved is not JsonObject fields || !fields.TryGetPropertyValue(NameOf(field), out var value))
                throw new InvalidDataException($"The saved {type.Name} has no '{NameOf(field)}'.");
            field.SetValue(plan, Read(value, field));
        }
        return plan;
    }

    private static bool IsMemory(Type declared)
    {
        Type type = Nullable.GetUnderlyingType(declared) ?? declared;
        return type.IsPrimitive || type.IsEnum || type == typeof(string) || IsPlan(type);
    }

    /// <summary>A plan, a burn, an orbit or a vector: an object that is only its own numbers.</summary>
    private static bool IsPlan(Type type) =>
        !type.IsEnum && (type == typeof(OrbitalElements)
            || typeof(ITuple).IsAssignableFrom(type)
            || type.Assembly == typeof(Vector3d).Assembly && type.Namespace
                is "Exosphere.Simulation.Math" or "Exosphere.Simulation.Flight" or "Exosphere.Simulation.Navigation");

    private static void RequireMemory(FieldInfo field)
    {
        if (!IsMemory(field.FieldType))
            throw new NotSupportedException(
                $"{field.DeclaringType!.Name}.{NameOf(field)} ({field.FieldType.Name}) cannot be saved.");
    }

    /// <summary>The field's name; the property's for an automatic property.</summary>
    private static string NameOf(FieldInfo field) =>
        field.Name.StartsWith('<') ? field.Name[1..field.Name.IndexOf('>')] : field.Name;
}
