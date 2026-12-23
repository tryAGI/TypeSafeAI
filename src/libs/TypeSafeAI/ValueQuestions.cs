using System.Text.Json;

namespace TypeSafeAI;

/// <summary>A question that reads, finds, or times a value instead of classifying. Each type names the providers that accept it.</summary>
public abstract record ValueQuestion(string Type, JsonContent? Instructions) : Question
{
    internal sealed override void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("type", Type);
        WriteContent(writer, "instructions", Instructions);
        WriteOptions(writer);
        writer.WriteEndObject();
    }

    private protected virtual void WriteOptions(Utf8JsonWriter writer) { }

    private protected static int? RequireMaximum(int? value) => value is < 1 or > 64
        ? throw new ArgumentOutOfRangeException(nameof(value), "The maximum must be between 1 and 64.") : value;
}

/// <summary>A value question whose answer type is known, for <see cref="QuestionSet.AddValue{TAnswer}"/>.</summary>
public abstract record ValueQuestion<TAnswer>(string Type, JsonContent? Instructions) : ValueQuestion(Type, Instructions)
    where TAnswer : Answer;

/// <summary>Copies exact spans for one or more named fields. Mercury Decide only.</summary>
public sealed record ExtractQuestion : ValueQuestion<ExtractAnswer>
{
    /// <summary>Extracts one field, returned under the question's own name.</summary>
    public ExtractQuestion(string instructions) : base("extract", instructions) =>
        ArgumentException.ThrowIfNullOrWhiteSpace(instructions);

    /// <summary>Extracts 1 to 26 fields in one pass. A token belongs to at most one field.</summary>
    public ExtractQuestion(IReadOnlyDictionary<string, string> fields, string? instructions = null)
        : base("extract", instructions is null ? (JsonContent?)null : (JsonContent)instructions)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.Count is < 1 or > 26) throw new ArgumentException("Extract accepts 1 to 26 fields.", nameof(fields));
        Fields = fields;
    }

    public IReadOnlyDictionary<string, string>? Fields { get; }
    /// <summary>The string property of an object state to read. Required when state is an object.</summary>
    public string? Source { get; init; }
    /// <summary>Drops spans with a lower confidence.</summary>
    public double? Threshold { get; init; }
    /// <summary>Set to false to keep spans that end inside a word.</summary>
    public bool? SnapToWords { get; init; }

    private protected override void WriteOptions(Utf8JsonWriter writer)
    {
        if (Fields is not null)
        {
            writer.WriteStartObject("criteria");
            foreach (var (name, description) in Fields) writer.WriteString(name, description);
            writer.WriteEndObject();
        }
        if (Source is not null) writer.WriteString("source", Source);
        if (Threshold is { } threshold) writer.WriteNumber("threshold", threshold);
        if (SnapToWords is { } snap) writer.WriteBoolean("snap_to_words", snap);
    }
}

/// <summary>Finds verbatim passages in a text state or in grounded web results. Perplexity Decider v1.3 only.</summary>
public sealed record LocateQuestion(JsonContent? Instructions) : ValueQuestion<LocateAnswer>("locate", Instructions);

/// <summary>Reads one text value as written. Liquid d1 only.</summary>
public sealed record TextQuestion(JsonContent? Instructions) : ValueQuestion<TextAnswer>("text", Instructions);

/// <summary>Reads a number, or estimates one when a range is set. Liquid d1 only.</summary>
public sealed record NumberQuestion(JsonContent? Instructions) : ValueQuestion<NumberAnswer>("number", Instructions)
{
    public string? Unit { get; init; }
    /// <summary>Estimates a value between these bounds instead of reading it.</summary>
    public (double Low, double High)? Range { get; init; }
    /// <summary>Spacing of estimated values. It must divide the range.</summary>
    public double? Step { get; init; }
    /// <summary>True reads digit by digit from an image or audio; false forces a text span. d1.3 models only.</summary>
    public bool? FromMedia { get; init; }

    private protected override void WriteOptions(Utf8JsonWriter writer)
    {
        if (Range is not null && FromMedia is not null || Step is not null && Range is null)
            throw new InvalidOperationException("Step needs a range, and a range cannot be combined with FromMedia.");
        if (Unit is not null) writer.WriteString("unit", Unit);
        if (Range is { } range)
        {
            if (!(range.Low < range.High)) throw new InvalidOperationException("The range's low bound must be below its high bound.");
            writer.WriteStartArray("range");
            writer.WriteNumberValue(range.Low);
            writer.WriteNumberValue(range.High);
            writer.WriteEndArray();
        }
        if (Step is { } step) writer.WriteNumber("step", step);
        if (FromMedia is { } parts) writer.WriteBoolean("parts", parts);
    }
}

/// <summary>Reads a date as ISO 8601. Liquid d1 only.</summary>
public sealed record DateQuestion(JsonContent? Instructions) : ValueQuestion<DateAnswer>("date", Instructions)
{
    /// <summary>True reads digit by digit from an image or audio; false forces a text span. d1.3 models only.</summary>
    public bool? FromMedia { get; init; }

    private protected override void WriteOptions(Utf8JsonWriter writer)
    {
        if (FromMedia is { } parts) writer.WriteBoolean("parts", parts);
    }
}

/// <summary>Finds every matching passage, such as all personal data. Liquid d1 only.</summary>
public sealed record SpansQuestion(JsonContent? Instructions) : ValueQuestion<SpansAnswer>("spans", Instructions)
{
    private readonly int? _max;
    /// <summary>The most passages to read, 1 to 64. The provider's default is 16.</summary>
    public int? Max { get => _max; init => _max = RequireMaximum(value); }
    private protected override void WriteOptions(Utf8JsonWriter writer) { if (Max is { } max) writer.WriteNumber("max", max); }
}

/// <summary>Finds every matching object in exactly one image. Liquid d1 only.</summary>
public sealed record BoxesQuestion(JsonContent? Instructions) : ValueQuestion<BoxesAnswer>("boxes", Instructions)
{
    private readonly int? _max;
    /// <summary>The most objects to locate, 1 to 64. The provider's default is 16.</summary>
    public int? Max { get => _max; init => _max = RequireMaximum(value); }
    private protected override void WriteOptions(Utf8JsonWriter writer) { if (Max is { } max) writer.WriteNumber("max", max); }
}

/// <summary>Finds one moment in exactly one audio clip. Liquid d1.3 models only.</summary>
public sealed record TimeQuestion(JsonContent? Instructions) : ValueQuestion<TimeAnswer>("time", Instructions);

/// <summary>Finds every matching moment in exactly one audio clip. Liquid d1.3 models only.</summary>
public sealed record TimesQuestion(JsonContent? Instructions) : ValueQuestion<TimesAnswer>("times", Instructions)
{
    private readonly int? _max;
    /// <summary>The most moments to find, 1 to 64. The provider's default is 16.</summary>
    public int? Max { get => _max; init => _max = RequireMaximum(value); }
    private protected override void WriteOptions(Utf8JsonWriter writer) { if (Max is { } max) writer.WriteNumber("max", max); }
}

/// <summary>Picks every option that applies, each with an independent probability. Liquid d1 only.</summary>
public sealed record MultipleChoiceQuestion : ValueQuestion<MultipleChoiceAnswer>
{
    public MultipleChoiceQuestion(IReadOnlyDictionary<string, JsonContent?> criteria, JsonContent? instructions = null)
        : base("choice", instructions)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        Criteria = criteria;
    }

    public IReadOnlyDictionary<string, JsonContent?> Criteria { get; }

    private protected override void WriteOptions(Utf8JsonWriter writer)
    {
        writer.WriteBoolean("multiple", true);
        ChoiceQuestion.WriteCriteria(writer, Criteria);
    }
}
