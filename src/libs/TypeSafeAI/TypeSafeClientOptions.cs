using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace TypeSafeAI;

/// <summary>Configuration for <see cref="TypeSafeClient"/>.</summary>
public sealed class TypeSafeClientOptions
{
    /// <summary>Controls provider-specific request encoding and capability validation.</summary>
    public SystemOneProvider Provider { get; set; }
    public Uri BaseUri { get; set; } = new("https://api.typesafe.ai/");
    public string DefaultModel { get; set; } = "jev-latest";
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);
    public RetryPolicy Retry { get; set; } = new();
    public IDictionary<string, string> DefaultHeaders { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public ILoggerFactory? LoggerFactory { get; set; }
    public bool EnableTelemetry { get; set; } = true;
    /// <summary>Optional request compression for bodies of at least 1 KiB. Defaults to none.</summary>
    public RequestCompression Compression { get; set; }
}

/// <summary>Retry policy backed by AutoSDK's generated transport.</summary>
public sealed class RetryPolicy
{
    public static RetryPolicy None => new() { MaxAttempts = 1 };
    public int MaxAttempts { get; set; } = 3;
    public TimeSpan InitialDelay { get; set; } = TimeSpan.FromMilliseconds(500);
    public TimeSpan MaximumDelay { get; set; } = TimeSpan.FromSeconds(30);
    public double BackoffMultiplier { get; set; } = 2;
    public double JitterRatio { get; set; } = 0.2;
    public bool UseRetryAfterHeader { get; set; } = true;
    public ISet<System.Net.HttpStatusCode> HttpStatuses { get; } = new HashSet<System.Net.HttpStatusCode>(
        Enumerable.Range(500, 100).Append(408).Append(429).Select(static code => (System.Net.HttpStatusCode)code));
    public bool RetryConnectionErrors { get; set; } = true;
    public bool RetryTimeouts { get; set; } = true;
    public Func<Exception, bool>? Predicate { get; set; }
    public TimeSpan? TotalTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan MaximumRetryAfter { get; set; } = TimeSpan.FromSeconds(60);
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;
}

/// <summary>Per-call timeout, retry, header, query, auth, and body overrides.</summary>
public sealed class RequestOptions
{
    /// <summary>Celeris-specific explanation and image resolution options.</summary>
    public CelerisDecisionOptions? Celeris { get; set; }
    public TimeSpan? Timeout { get; set; }
    public RetryPolicy? Retry { get; set; }
    public IDictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public IDictionary<string, string> QueryParameters { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public IDictionary<string, JsonElement> ExtraBody { get; } = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
    /// <summary>Images keyed by their references in state, instructions, or criteria.</summary>
    public IDictionary<string, ImageAsset> Images { get; } = new Dictionary<string, ImageAsset>(StringComparer.Ordinal);
    /// <summary>Audio clips in order. Supported by Liquid d1 and Clef-Omni.</summary>
    public IList<AudioAsset> Audio { get; } = [];
    /// <summary>Videos in order. Supported by Clef-Omni.</summary>
    public IList<VideoAsset> Videos { get; } = [];
    /// <summary>Send images as base64 JSON instead of the default multipart upload.</summary>
    public bool UseBase64Images { get; set; }
    /// <summary>Enable the experimental images header even when no image assets are supplied.</summary>
    public bool EnableImages { get; set; }
    /// <summary>Opt in to the provider's experimental larger context limits for this request.</summary>
    public bool EnableLongContext { get; set; }
    /// <summary>Overrides client compression. Bodies below 1 KiB remain uncompressed.</summary>
    public RequestCompression? Compression { get; set; }
    public string? ApiKey { get; set; }
}
