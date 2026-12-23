using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TypeSafeAI;

/// <summary>A System One question.</summary>
public abstract record Question
{
    internal abstract void Write(Utf8JsonWriter writer);

    protected static void WriteContent(Utf8JsonWriter writer, string name, JsonContent? content)
    {
        if (content is not { } value)
        {
            return;
        }

        writer.WritePropertyName(name);
        value.Value.WriteTo(writer);
    }
}

/// <summary>Criteria that explain the false and true interpretations of a noul.</summary>
public sealed record NoulCriteria(JsonContent? False = null, JsonContent? True = null);

/// <summary>A yes/no or true/false question.</summary>
public sealed record NoulQuestion(
    JsonContent? Instructions = null,
    NoulCriteria? Criteria = null) : Question
{
    internal override void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "noul");
        WriteContent(writer, "instructions", Instructions);
        if (Criteria is not null)
        {
            writer.WritePropertyName("criteria");
            writer.WriteStartObject();
            WriteContent(writer, "false", Criteria.False);
            WriteContent(writer, "true", Criteria.True);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }
}

/// <summary>A question that selects one named choice.</summary>
public sealed record ChoiceQuestion : Question
{
    public ChoiceQuestion(IReadOnlyDictionary<string, JsonContent?> criteria, JsonContent? instructions = null)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        if (criteria.Count == 0)
        {
            throw new ArgumentException("At least one choice is required.", nameof(criteria));
        }

        Criteria = criteria;
        Instructions = instructions;
    }

    public IReadOnlyDictionary<string, JsonContent?> Criteria { get; }
    public JsonContent? Instructions { get; }
    /// <summary>Returns this many options from most to least likely in <see cref="ChoiceAnswer.Order"/>. Liquid d1.3 models only.</summary>
    public int? RankTop { get; init; }

    /// <summary>Uses a JSON object directly as option labels and structured descriptions, such as a taxonomy node.</summary>
    public static ChoiceQuestion FromCriteria(JsonContent criteria, JsonContent? instructions = null)
    {
        if (criteria.Value.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Choice criteria must be a JSON object.", nameof(criteria));
        return new(criteria.Value.EnumerateObject().ToDictionary(
            static property => property.Name, static property => (JsonContent?)property.Value, StringComparer.Ordinal), instructions);
    }

    public static ChoiceQuestion FromValues(IEnumerable<string> choices, JsonContent? instructions = null) =>
        new(choices.ToDictionary(static value => value, static _ => (JsonContent?)null, StringComparer.Ordinal), instructions);

    public static ChoiceQuestion FromEnum<TEnum>(JsonContent? instructions = null)
        where TEnum : struct, Enum => new(EnumCriteria.Create<TEnum>(), instructions);

    internal override void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "choice");
        WriteContent(writer, "instructions", Instructions);
        if (RankTop is { } top)
        {
            if (top < 1 || top > Criteria.Count) throw new InvalidOperationException("RankTop must be between 1 and the number of options.");
            writer.WriteBoolean("order", true);
            writer.WriteNumber("top", top);
        }
        WriteCriteria(writer, Criteria);
        writer.WriteEndObject();
    }

    internal static void WriteCriteria(Utf8JsonWriter writer, IReadOnlyDictionary<string, JsonContent?> criteria)
    {
        writer.WritePropertyName("criteria");
        writer.WriteStartObject();
        foreach (var pair in criteria)
        {
            writer.WritePropertyName(pair.Key);
            if (pair.Value is { } value)
            {
                value.Value.WriteTo(writer);
            }
            else
            {
                writer.WriteNullValue();
            }
        }
        writer.WriteEndObject();
    }
}

/// <summary>A question that assigns an expected score over an ordered rubric.</summary>
public sealed record ScoreQuestion : Question
{
    public ScoreQuestion(IEnumerable<JsonContent> criteria, JsonContent? instructions = null)
    {
        Criteria = criteria?.ToArray() ?? throw new ArgumentNullException(nameof(criteria));
        if (Criteria.Count == 0)
        {
            throw new ArgumentException("At least one score level is required.", nameof(criteria));
        }

        Instructions = instructions;
    }

    public IReadOnlyList<JsonContent> Criteria { get; }
    public JsonContent? Instructions { get; }

    /// <summary>Uses a JSON array directly as the ordered structured level descriptions.</summary>
    public static ScoreQuestion FromCriteria(JsonContent criteria, JsonContent? instructions = null)
    {
        if (criteria.Value.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("Score criteria must be a JSON array.", nameof(criteria));
        return new(criteria.Value.EnumerateArray().Select(static value => (JsonContent)value), instructions);
    }

    public static ScoreQuestion FromValues(IEnumerable<string> levels, JsonContent? instructions = null) =>
        new(levels.Select(static level => (JsonContent)level), instructions);

    public static ScoreQuestion FromEnum<TEnum>(JsonContent? instructions = null)
        where TEnum : struct, Enum =>
        new(EnumLabels<TEnum>.Members.Select(static value => (JsonContent)(EnumLabels<TEnum>.GetDescription(value) ?? EnumLabels<TEnum>.GetLabel(value))), instructions);

    internal override void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "score");
        WriteContent(writer, "instructions", Instructions);
        writer.WritePropertyName("criteria");
        writer.WriteStartArray();
        foreach (var criterion in Criteria)
        {
            criterion.Value.WriteTo(writer);
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}

/// <summary>Finds one target in an image. Requires a Jev 1.14-compatible model or Liquid d1.</summary>
public sealed record BoxQuestion(JsonContent Instructions = default) : Question
{
    internal override void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "box");
        WriteContent(writer, "instructions", Instructions);
        writer.WriteEndObject();
    }
}

/// <summary>A forward-compatible question whose JSON shape is not yet modeled by this SDK.</summary>
public sealed record RawQuestion(JsonElement Value) : Question
{
    internal override void Write(Utf8JsonWriter writer) => Value.WriteTo(writer);
}

/// <summary>Overrides the wire name and supplies a human-readable enum criterion.</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class LabelAttribute(string label) : Attribute
{
    public string Label { get; } = label;
    public string? Description { get; set; }
}

internal static class EnumCriteria
{
    internal static Dictionary<string, JsonContent?> Create<TEnum>() where TEnum : struct, Enum =>
        EnumLabels<TEnum>.Members.ToDictionary(
            static value => EnumLabels<TEnum>.GetLabel(value),
            static value => EnumLabels<TEnum>.GetDescription(value) is { } description ? (JsonContent?)description : null,
            StringComparer.Ordinal);
}
