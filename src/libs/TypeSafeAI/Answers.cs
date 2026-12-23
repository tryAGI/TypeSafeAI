using System.Collections.ObjectModel;
using System.Text.Json;

namespace TypeSafeAI;

/// <summary>A System One answer.</summary>
public abstract record Answer(string Type)
{
    /// <summary>The exact server payload, retained for replay and forward compatibility.</summary>
    public JsonElement RawJson { get; init; }
}

/// <summary>A yes/true probability.</summary>
public sealed record NoulAnswer(double Noul) : Answer("noul")
{
    public bool IsTrue(double threshold = 0.5) => Noul >= threshold;
}

/// <summary>A selected choice and its full probability distribution.</summary>
public sealed record ChoiceAnswer(
    string Choice,
    double Confidence,
    IReadOnlyDictionary<string, double> Probabilities) : Answer("choice")
{
    /// <summary>Options from most to least likely, when ranking was requested.</summary>
    public IReadOnlyList<string> Order { get; init; } = [];

    public TEnum AsEnum<TEnum>(bool ignoreCase = true) where TEnum : struct, Enum =>
        EnumLabels<TEnum>.TryParse(Choice, out var value, ignoreCase) ? value
            : throw new TypeSafeResponseValidationException($"Unknown choice label '{Choice}' for {typeof(TEnum).Name}.");

    public double Probability(string choice) => Probabilities.TryGetValue(choice, out var probability) ? probability : 0;
}

/// <summary>An expected score, legend, and score-level probability distribution.</summary>
public sealed record ScoreAnswer(
    double Score,
    double Confidence,
    IReadOnlyDictionary<string, JsonElement> Legend,
    IReadOnlyDictionary<string, double> Probabilities) : Answer("score")
{
    public int Nearest => checked((int)Math.Round(Score, MidpointRounding.AwayFromZero));
    public TEnum MostLikelyAsEnum<TEnum>() where TEnum : struct, Enum => EnumLabels<TEnum>.AtIndex(MostLikely);
    public TEnum NearestAsEnum<TEnum>() where TEnum : struct, Enum => EnumLabels<TEnum>.AtIndex(Nearest);
    public double Probability(int index) => Probabilities.TryGetValue(index.ToString(System.Globalization.CultureInfo.InvariantCulture), out var value) ? value : 0;
    public int MostLikely => Probabilities.Count == 0
        ? checked((int)Math.Round(Score, MidpointRounding.AwayFromZero))
        : int.Parse(Probabilities.MaxBy(static pair => pair.Value).Key, System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Edges measured from the top-left, as fractions of the image width and height.</summary>
public sealed record BoxCoordinates(double Top, double Bottom, double Left, double Right);

/// <summary>One bounding box and its confidence. Jev returns a box even when the target is absent.</summary>
public sealed record BoxAnswer(BoxCoordinates Box, double Confidence) : Answer("box")
{
    /// <summary>The probability that the target is in the image, when the provider reports it.</summary>
    public double? Found { get; init; }
}

/// <summary>Liquid's answer when a Box target is not in the image. Read box answers by pattern when absence is possible.</summary>
public sealed record BoxNotFoundAnswer(double Found) : Answer("box");

/// <summary>An answer type added by the service after this SDK was published.</summary>
public sealed record RawAnswer(string Discriminator, JsonElement Value) : Answer(Discriminator);

/// <summary>Input and output token accounting.</summary>
// Nullable counts preserve "not reported" rather than presenting unknown usage as zero.
public sealed record Usage(int? InputTokens, int? OutputTokens);

/// <summary>Answers keyed by the caller's question names.</summary>
public sealed class AnswerCollection : ReadOnlyDictionary<string, Answer>
{
    internal AnswerCollection(IDictionary<string, Answer> dictionary) : base(dictionary) { }

    public IReadOnlyDictionary<string, NoulAnswer> Nouls => OfType<NoulAnswer>();
    public IReadOnlyDictionary<string, ChoiceAnswer> Choices => OfType<ChoiceAnswer>();
    public IReadOnlyDictionary<string, BoxAnswer> Boxes => OfType<BoxAnswer>();
    public IReadOnlyDictionary<string, ScoreAnswer> Scores => OfType<ScoreAnswer>();

    public TAnswer Get<TAnswer>(string name) where TAnswer : Answer =>
        this.TryGetValue(name, out var answer) && answer is TAnswer typed
            ? typed
            : throw new KeyNotFoundException($"Answer '{name}' is missing or is not a {typeof(TAnswer).Name}.");

    private IReadOnlyDictionary<string, TAnswer> OfType<TAnswer>() where TAnswer : Answer =>
        this.Where(static pair => pair.Value is TAnswer)
            .ToDictionary(static pair => pair.Key, static pair => (TAnswer)pair.Value, StringComparer.Ordinal);
}
