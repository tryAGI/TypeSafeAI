using System.Globalization;
using System.Text.Json;

namespace TypeSafeAI;

/// <summary>An answer that carries a value, passage, object, or moment. Unmodeled shapes stay <see cref="RawAnswer"/>.</summary>
public abstract record ValueAnswer(string Type) : Answer(Type);

/// <summary>A verbatim passage. End is exclusive; offsets count Unicode characters as the provider reports them.</summary>
public sealed record TextSpan(string Text, int Start, int End, double Confidence);

/// <summary>Exact spans per field, and the probability that the text does not state each field.</summary>
public sealed record ExtractAnswer(
    IReadOnlyDictionary<string, IReadOnlyList<TextSpan>> Spans,
    IReadOnlyDictionary<string, double> NotStated) : ValueAnswer("extract")
{
    /// <summary>The field's most confident text, or null when nothing was found.</summary>
    public string? Text(string field) => Spans.TryGetValue(field, out var spans) ? spans.MaxBy(static span => span.Confidence)?.Text : null;
}

/// <summary>Passages found in the state. An empty list means nothing matched.</summary>
public sealed record LocateAnswer(IReadOnlyList<TextSpan> Spans) : ValueAnswer("locate");

/// <summary>A text value as written, or null when it was not found.</summary>
public sealed record TextAnswer(string? Text, TextSpan? Span, double Found) : ValueAnswer("text");

/// <summary>A number that was read or, when Interval is set, estimated.</summary>
/// <param name="Number">The value, the estimate's median, or null when it was not found or could not be parsed.</param>
/// <param name="Unit">The unit as written or requested.</param>
/// <param name="Text">The value as written.</param>
/// <param name="Span">The source passage. Null for media reads and estimates.</param>
/// <param name="Found">The probability that the value is present. Null for estimates.</param>
/// <param name="Confidence">Reported for media reads.</param>
/// <param name="Interval">The 10th to 90th percentile of an estimate.</param>
public sealed record NumberAnswer(double? Number, string? Unit, string? Text, TextSpan? Span, double? Found, double? Confidence,
    (double Low, double High)? Interval) : ValueAnswer("number");

/// <summary>A date that was read, or null when it was not found or could not be parsed.</summary>
public sealed record DateAnswer(DateOnly? Date, string? Text, TextSpan? Span, double Found, double? Confidence) : ValueAnswer("date");

/// <summary>Every matching passage. AtLeast is true when the state may hold more than were read.</summary>
public sealed record SpansAnswer(IReadOnlyList<TextSpan> Spans, bool AtLeast, IReadOnlyList<double> Presence) : ValueAnswer("spans");

/// <summary>One located object.</summary>
public sealed record LocatedBox(BoxCoordinates Box, double Found, double Confidence);

/// <summary>Every matching object. AtLeast is true when the image may hold more than were read.</summary>
public sealed record BoxesAnswer(IReadOnlyList<LocatedBox> Items, bool AtLeast, IReadOnlyList<double> Presence) : ValueAnswer("boxes");

/// <summary>A moment in an audio clip, measured from its start.</summary>
public sealed record AudioMoment(TimeSpan Start, TimeSpan End, double Found);

/// <summary>One moment in an audio clip, or null when it was not found.</summary>
public sealed record TimeAnswer(AudioMoment? Moment, double Found) : ValueAnswer("time");

/// <summary>Every matching moment. AtLeast is true when the clip may hold more than were read.</summary>
public sealed record TimesAnswer(IReadOnlyList<AudioMoment> Moments, bool AtLeast, IReadOnlyList<double> Presence) : ValueAnswer("times");

/// <summary>Every option that applies. Probabilities are independent and do not sum to one.</summary>
public sealed record MultipleChoiceAnswer(IReadOnlyList<string> Choices, IReadOnlyDictionary<string, double> Probabilities) : ValueAnswer("choice");

internal static class ValueAnswerDecoder
{
    /// <summary>Returns null when the type or its shape is not modeled, so another provider's variant stays raw.</summary>
    internal static ValueAnswer? TryDecode(string? type, JsonElement element)
    {
        try
        {
            return type switch
            {
                "choice" when element.TryGetProperty("choices", out var choices) => new MultipleChoiceAnswer(
                    [.. choices.EnumerateArray().Select(static value => value.GetString()!)],
                    element.GetProperty("probabilities").EnumerateObject().ToDictionary(static p => p.Name, static p => p.Value.GetDouble(), StringComparer.Ordinal)),
                "extract" => new ExtractAnswer(
                    element.GetProperty("spans").EnumerateObject().ToDictionary(static p => p.Name,
                        static p => (IReadOnlyList<TextSpan>)[.. p.Value.EnumerateArray().Select(static span => Offsets(span, "confidence"))], StringComparer.Ordinal),
                    element.GetProperty("not_stated").EnumerateObject().ToDictionary(static p => p.Name, static p => p.Value.GetDouble(), StringComparer.Ordinal)),
                "locate" => new LocateAnswer([.. element.GetProperty("spans").EnumerateArray().Select(static span => Offsets(span, "score"))]),
                "text" => new TextAnswer(Text(element, "text"), Span(element), element.GetProperty("found").GetDouble()),
                "number" => new NumberAnswer(Number(element.GetProperty("number")), Text(element, "unit"), Text(element, "text"), Span(element),
                    Optional(element, "found"), Optional(element, "confidence"),
                    element.TryGetProperty("interval", out var interval) && interval.ValueKind == JsonValueKind.Array ? (interval[0].GetDouble(), interval[1].GetDouble()) : null),
                "date" => new DateAnswer(
                    DateOnly.TryParseExact(element.GetProperty("date").GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
                    Text(element, "text"), Span(element), element.GetProperty("found").GetDouble(), Optional(element, "confidence")),
                "spans" => new SpansAnswer([.. element.GetProperty("spans").EnumerateArray().Select(static span => Span(span)!)], AtLeast(element), Presence(element)),
                "boxes" => new BoxesAnswer([.. element.GetProperty("boxes").EnumerateArray().Select(static box =>
                    new LocatedBox(Box(box.GetProperty("box")), box.GetProperty("found").GetDouble(), box.GetProperty("confidence").GetDouble()))], AtLeast(element), Presence(element)),
                "time" => new TimeAnswer(Optional(element, "start") is null ? null : Moment(element), element.GetProperty("found").GetDouble()),
                "times" => new TimesAnswer([.. element.GetProperty("times").EnumerateArray().Select(Moment)], AtLeast(element), Presence(element)),
                _ => null,
            };
        }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    internal static BoxCoordinates Box(JsonElement box) => new(box.GetProperty("top").GetDouble(), box.GetProperty("bottom").GetDouble(),
        box.GetProperty("left").GetDouble(), box.GetProperty("right").GetDouble());

    internal static double? Optional(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? Number(value) : null;

    private static double? Number(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetDouble();
    private static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) ? value.GetString() : null;
    private static bool AtLeast(JsonElement element) => element.GetProperty("at_least").GetBoolean();
    private static IReadOnlyList<double> Presence(JsonElement element) => [.. element.GetProperty("presence").EnumerateArray().Select(static value => value.GetDouble())];
    private static AudioMoment Moment(JsonElement element) => new(TimeSpan.FromSeconds(element.GetProperty("start").GetDouble()),
        TimeSpan.FromSeconds(element.GetProperty("end").GetDouble()), element.GetProperty("found").GetDouble());
    private static TextSpan Offsets(JsonElement span, string confidence) => new(span.GetProperty("text").GetString()!,
        span.GetProperty("start").GetInt32(), span.GetProperty("end").GetInt32(), span.GetProperty(confidence).GetDouble());

    private static TextSpan? Span(JsonElement element) => element.TryGetProperty("span", out var span) && span.ValueKind == JsonValueKind.Array
        ? new(element.GetProperty("text").GetString()!, span[0].GetInt32(), span[1].GetInt32(), element.GetProperty("found").GetDouble()) : null;
}
