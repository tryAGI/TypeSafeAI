using System.Net.Http.Headers;
using System.Text.Json.Serialization;

namespace TypeSafeAI.Generated;

public sealed partial class SystemOneRequest
{
    [JsonIgnore]
    internal (string Part, ImageAsset Image)[]? MultipartImages { get; set; }
    [JsonIgnore]
    internal RequestCompression Compression { get; set; }
    [JsonIgnore]
    internal int? MaximumRequestBytes { get; set; }
    [JsonIgnore]
    internal bool UseDecisionsPath { get; set; }
    /// <summary>Replaces v1/systemone at the end of the generated path.</summary>
    [JsonIgnore]
    internal string? OperationPath { get; set; }
}

public partial class RawTypeSafeClient
{
    partial void PrepareSystemoneV1SystemonePostRequest(
        HttpClient httpClient,
        HttpRequestMessage httpRequestMessage,
        SystemoneV1SystemonePostTypeSafeDangerZoneImages? typeSafeDangerZoneImages,
        SystemoneV1SystemonePostTypeSafeDangerZoneLongContext? typeSafeDangerZoneLongContext,
        SystemOneRequest request)
    {
        if (request.UseDecisionsPath)
        {
            // Keep the generated base prefix and query; change only this operation's final segment.
            var uri = httpRequestMessage.RequestUri!;
            var builder = new UriBuilder(uri) { Path = uri.AbsolutePath[..^"systemone".Length] + "decisions" };
            httpRequestMessage.RequestUri = builder.Uri;
        }
        if (request.OperationPath is { } operation)
        {
            var uri = httpRequestMessage.RequestUri!;
            httpRequestMessage.RequestUri = new UriBuilder(uri) { Path = uri.AbsolutePath[..^"v1/systemone".Length] + operation }.Uri;
        }
        if (request.MaximumRequestBytes is { } maximum && httpRequestMessage.Content!.Headers.ContentLength > maximum)
            throw new ArgumentException($"The encoded request exceeds the provider's {maximum}-byte body limit.", nameof(request));
        if (request.MultipartImages is { Length: > 0 } images)
        {
            var multipart = new MultipartFormDataContent();
            // Transfer ownership of the generated JSON content; disposing the request disposes all parts.
            multipart.Add(httpRequestMessage.Content!, "request");
            foreach (var (part, image) in images)
            {
                var content = new ByteArrayContent(image.Bytes);
                content.Headers.ContentType = new MediaTypeHeaderValue(image.Format == "png" ? "image/png" : "image/jpeg");
                multipart.Add(content, part, part + "." + image.Format);
            }
            httpRequestMessage.Content = multipart;
        }
        if (request.Compression == RequestCompression.Gzip && httpRequestMessage.Content!.Headers.ContentLength >= 1024)
            httpRequestMessage.Content = new GzipRequestContent(httpRequestMessage.Content);
    }

    partial void ProcessSystemoneV1SystemonePostResponseContent(
        HttpClient httpClient, HttpResponseMessage httpResponseMessage, ref string content)
    {
        // Workers AI returns the decision inside {"result": ..., "success": true}.
        if (!httpResponseMessage.IsSuccessStatusCode ||
            httpResponseMessage.RequestMessage?.RequestUri?.AbsolutePath.Contains("/ai/run/@cf/", StringComparison.Ordinal) != true) return;
        using var document = System.Text.Json.JsonDocument.Parse(content, new() { MaxDepth = JsonContent.EnvelopeMaxDepth });
        if (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
            document.RootElement.TryGetProperty("result", out var result) && result.ValueKind == System.Text.Json.JsonValueKind.Object)
            content = result.GetRawText();
    }
}
