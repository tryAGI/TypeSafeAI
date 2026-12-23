using System.Text.Json;
using System.Text.Json.Nodes;
using TypeSafeAI.Generated;

namespace TypeSafeAI;

internal static class HostedProvider
{
    internal static void Prepare(SystemOneProvider provider, SystemOneRequest request, JsonElement state,
        JsonElement questions, RequestOptions? options)
    {
        if (options?.Celeris is not null)
            throw new NotSupportedException("Celeris options require the Celeris profile.");
        if (request.Compression != RequestCompression.None || options?.EnableImages == true || options?.EnableLongContext == true)
            throw new NotSupportedException("This provider does not use TypeSafe's compression or experimental opt-in headers.");
        if (request.AdditionalProperties.ContainsKey("assets") || request.AdditionalProperties.ContainsKey("x_celeris"))
            throw new ArgumentException("TypeSafe assets and Celeris extensions require their respective provider profiles.", nameof(options));
        // Liquid accepts questions about media alone.
        if (state.ValueKind is not (JsonValueKind.String or JsonValueKind.Object or JsonValueKind.Array) &&
            !(provider == SystemOneProvider.Liquid && state.ValueKind == JsonValueKind.Null))
            throw new ArgumentException("State must be text, an object, or an array.", nameof(state));

        request.UseDecisionsPath = provider is SystemOneProvider.Perplexity or SystemOneProvider.Inception;
        if (provider == SystemOneProvider.Cloudflare)
        {
            if (request.Model.Any(static c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '.')))
                throw new ArgumentException("Use the short Workers AI model name, such as 'clef-omni'.", nameof(request));
            request.OperationPath = "ai/run/@cf/cloudflare/" + request.Model;
        }
        var (maxQuestions, minCriteria, maxChoices, maxLevels) = provider switch
        {
            SystemOneProvider.Perplexity => (int.MaxValue, 1, 255, 10),
            SystemOneProvider.Liquid => (128, 2, 255, 10),
            SystemOneProvider.Nace => (512, 1, 255, 255),
            SystemOneProvider.Cloudflare => (64, 2, 255, 10),
            SystemOneProvider.Inception => (int.MaxValue, 1, 255, 10),
            SystemOneProvider.Wity => (int.MaxValue, 2, 256, 10),
            SystemOneProvider.SubQ => (256, 2, 2500, 10),
            SystemOneProvider.Sage => (int.MaxValue, 2, 120, 26),
            SystemOneProvider.Vansa => (32, 2, 255, 32),
            SystemOneProvider.Fastino => (int.MaxValue, 2, 255, 255),
            SystemOneProvider.Amos => (int.MaxValue, 1, 255, int.MaxValue),
            SystemOneProvider.Milliseconds => (32, 2, 64, 10),
            SystemOneProvider.Instinct when request.Model == "instinct" => (int.MaxValue, 2, 26, int.MaxValue),
            _ => (int.MaxValue, 1, int.MaxValue, int.MaxValue),
        };
        if (questions.GetPropertyCount() > maxQuestions)
            throw new ArgumentException($"{provider} accepts up to {maxQuestions} questions.", nameof(questions));
        foreach (var property in questions.EnumerateObject())
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(property.Name);
            if ((provider is SystemOneProvider.SubQ or SystemOneProvider.Cloudflare) && property.Name.Length > 100 || provider == SystemOneProvider.Wity && property.Name.Length > 128)
                throw new ArgumentException("The question name exceeds this provider's length limit.", nameof(questions));
            var question = property.Value;
            var type = question.GetProperty("type").GetString();
            if (type is not ("noul" or "choice" or "score"))
            {
                if (!SupportsValueQuestion(provider, type))
                    throw new NotSupportedException($"{provider} does not support '{type}' questions through this profile.");
                ValidateValueQuestion(type, question, request, state, questions, options);
                continue;
            }
            if (type == "choice" && provider is not (SystemOneProvider.Liquid or SystemOneProvider.Compatible) && (question.TryGetProperty("multiple", out _) || question.TryGetProperty("order", out _)))
                throw new NotSupportedException($"{provider} does not support multiple-choice or ranked questions.");
            if (provider == SystemOneProvider.Fastino &&
                (!question.TryGetProperty("instructions", out var fastinoInstructions) || fastinoInstructions.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(fastinoInstructions.GetString())))
                throw new ArgumentException("GLiDE requires nonempty string instructions.", nameof(questions));
            if (provider == SystemOneProvider.Wity)
            {
                if (!question.TryGetProperty("instructions", out var instructions) || instructions.ValueKind != JsonValueKind.String || instructions.GetString()!.Length > 4000)
                    throw new ArgumentException("Wity requires string instructions of up to 4,000 characters.", nameof(questions));
            }
            if (type == "noul") continue;
            var criteria = question.GetProperty("criteria");
            var count = type == "choice" && criteria.ValueKind == JsonValueKind.Object ? criteria.GetPropertyCount() :
                type == "score" && criteria.ValueKind == JsonValueKind.Array ? criteria.GetArrayLength() : 0;
            var maximum = type == "choice" ? maxChoices : maxLevels;
            var minimum = provider == SystemOneProvider.Fastino && type == "score" ? 1 : minCriteria;
            if (count < minimum || count > maximum)
                throw new ArgumentException($"{provider} {type} requires {minimum} to {maximum} criteria.", nameof(questions));
        }
        if (provider == SystemOneProvider.Wity && (state.ValueKind == JsonValueKind.String ? state.GetString()!.Length : state.GetRawText().Length) > 32000)
            throw new ArgumentException("Wity state exceeds 32,000 characters.", nameof(state));
        request.MaximumRequestBytes = provider switch
        {
            SystemOneProvider.Perplexity => 32 * 1024 * 1024,
            SystemOneProvider.Inception => 20 * 1024 * 1024,
            SystemOneProvider.Wity => 12_000_000,
            SystemOneProvider.SubQ => 32 * 1024 * 1024,
            SystemOneProvider.Liquid => 4_500_000,
            SystemOneProvider.Nace => 4 * 1024 * 1024,
            SystemOneProvider.Vansa => 512_000,
            SystemOneProvider.Surd => 15_000_000,
            SystemOneProvider.Classifier => 1_000_000,
            _ => null,
        };
        AddClips(provider, request, options);
        if (options?.Images.Count is not > 0) return;
        var maxImages = provider switch
        {
            SystemOneProvider.Perplexity or SystemOneProvider.Liquid or SystemOneProvider.Nace or SystemOneProvider.MicrosoftDecision => 8,
            SystemOneProvider.Inception => 16,
            SystemOneProvider.Wity => 1,
            SystemOneProvider.SubQ => 16,
            SystemOneProvider.Cloudflare => 4,
            SystemOneProvider.Baseten => int.MaxValue,
            SystemOneProvider.Classifier when request.Model == "imajev-4b" => 2,
            _ => 0,
        };
        if (options.Images.Count > maxImages)
            throw new NotSupportedException($"The {provider} profile for '{request.Model}' accepts up to {maxImages} images through RequestOptions.Images.");
        var field = provider switch { SystemOneProvider.Wity => "image", SystemOneProvider.MicrosoftDecision => "assets", _ => "images" };
        if (request.AdditionalProperties.ContainsKey(field))
            throw new ArgumentException($"Configure {field} through typed options or ExtraBody, once.", nameof(options));
        var images = new JsonArray();
        var assets = new JsonObject();
        var inlineState = new JsonArray();
        if (provider is SystemOneProvider.Perplexity or SystemOneProvider.Inception)
        {
            if (state.ValueKind == JsonValueKind.Array)
                foreach (var item in state.EnumerateArray()) inlineState.Add(JsonNode.Parse(item.GetRawText()));
            else inlineState.Add(JsonNode.Parse(state.GetRawText()));
        }
        long totalBytes = 0;
        foreach (var (name, image) in options.Images)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(image);
            if (provider is not (SystemOneProvider.Perplexity or SystemOneProvider.Liquid or SystemOneProvider.SubQ or SystemOneProvider.Nace or SystemOneProvider.Cloudflare))
                image.RejectWebP(provider);
            totalBytes += image.Bytes.Length;
            if (provider == SystemOneProvider.Inception && image.Bytes.Length > 10 * 1024 * 1024 ||
                provider == SystemOneProvider.Liquid && image.Bytes.Length > 5 * 1024 * 1024 ||
                provider == SystemOneProvider.SubQ && (image.Bytes.Length > 4 * 1024 * 1024 || totalBytes > 23 * 1024 * 1024) ||
                provider == SystemOneProvider.Cloudflare && (image.Bytes.Length > 4 * 1024 * 1024 || totalBytes > 8 * 1024 * 1024))
                throw new ArgumentException("Images exceed this provider's decoded byte limit.", nameof(options));
            var mediaType = image.MediaType;
            var base64 = Convert.ToBase64String(image.Bytes);
            var url = MediaAsset.DataUrl(mediaType, image.Bytes);
            if (provider == SystemOneProvider.MicrosoftDecision)
                assets.Add(name, new JsonObject { ["type"] = "image", ["format"] = image.Format, ["data_base64"] = base64 });
            else if (provider is SystemOneProvider.Perplexity or SystemOneProvider.Inception or SystemOneProvider.Baseten)
            {
                inlineState.Add((JsonNode)new JsonObject { ["type"] = "text", ["text"] = "Image named " + name + ":" });
                inlineState.Add((JsonNode)new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = url } });
            }
            else if (provider == SystemOneProvider.SubQ)
                images.Add((JsonNode)new JsonObject { ["mediaType"] = mediaType, ["base64"] = base64 });
            else images.Add((JsonNode)JsonValue.Create(url)!);
        }
        if (provider is SystemOneProvider.Perplexity or SystemOneProvider.Inception)
            request.State = AnyOf<string, object, IList<object>>.FromValue2(JsonContent.FromNode(inlineState).Value);
        else if (provider == SystemOneProvider.Baseten)
            request.State = AnyOf<string, object, IList<object>>.FromValue2(JsonContent.FromNode(AddUserMessage(state, inlineState)).Value);
        else if (provider == SystemOneProvider.MicrosoftDecision) request.AdditionalProperties[field] = JsonContent.FromNode(assets).Value;
        else request.AdditionalProperties[field] = JsonContent.FromNode(provider == SystemOneProvider.Wity ? images[0]!.DeepClone() : images).Value;
    }

    private static bool SupportsValueQuestion(SystemOneProvider provider, string? type) => provider switch
    {
        SystemOneProvider.Inception => type == "extract",
        SystemOneProvider.Perplexity => type == "locate",
        SystemOneProvider.Liquid => type is "text" or "number" or "date" or "spans" or "box" or "boxes" or "time" or "times",
        _ => false,
    };

    private static void ValidateValueQuestion(string? type, JsonElement question, SystemOneRequest request, JsonElement state,
        JsonElement questions, RequestOptions? options)
    {
        var images = options?.Images.Count ?? 0;
        switch (type)
        {
            case "extract" when images > 0:
                throw new NotSupportedException("Mercury extract questions cannot be combined with images.");
            case "extract" when state.ValueKind == JsonValueKind.Object && !question.TryGetProperty("source", out _):
                throw new ArgumentException("An extract question needs Source when state is an object.", nameof(question));
            case "locate" when images > 0 || state.ValueKind != JsonValueKind.String:
                throw new NotSupportedException("Perplexity locate questions need a text state without images.");
            case "locate" when questions.GetPropertyCount() > 128:
                throw new ArgumentException("Perplexity accepts up to 128 questions when one of them is locate.", nameof(questions));
            // Raw ExtraBody media and inline state images stay server-validated.
            case "box" or "boxes" when images != 1 && !request.AdditionalProperties.ContainsKey("images") && state.ValueKind != JsonValueKind.Array:
                throw new ArgumentException("Liquid box questions need exactly one image.", nameof(options));
            case "time" or "times" when options?.Audio.Count != 1 && !request.AdditionalProperties.ContainsKey("audio"):
                throw new ArgumentException("Liquid time questions need exactly one audio clip.", nameof(options));
        }
    }

    private static void AddClips(SystemOneProvider provider, SystemOneRequest request, RequestOptions? options)
    {
        var audio = options?.Audio ?? [];
        var videos = options?.Videos ?? [];
        if (audio.Count == 0 && videos.Count == 0) return;
        var omni = provider == SystemOneProvider.Cloudflare && request.Model.StartsWith("clef-omni", StringComparison.Ordinal);
        if (provider != SystemOneProvider.Liquid && !omni || provider == SystemOneProvider.Liquid && videos.Count > 0)
            throw new NotSupportedException($"The {provider} profile for '{request.Model}' does not accept the supplied audio or video.");
        if (audio.Count > (omni ? 4 : 8) || videos.Count > 2)
            throw new NotSupportedException($"The {provider} profile accepts up to {(omni ? "4 audio clips and 2 videos" : "8 audio clips")}.");
        if (omni && (audio.Any(static clip => clip.MediaType is not ("audio/wav" or "audio/mpeg"))))
            throw new NotSupportedException("Clef-Omni audio is documented for WAV and MP3 only.");
        if (omni && (audio.Any(static clip => clip.Bytes.Length > 8 * 1024 * 1024) ||
            audio.Sum(static clip => (long)clip.Bytes.Length) + videos.Sum(static clip => (long)clip.Bytes.Length) > 16 * 1024 * 1024))
            throw new ArgumentException("Audio and video exceed Clef-Omni's decoded byte limits.", nameof(options));
        AddArray("audio", audio.Select(static clip => MediaAsset.DataUrl(clip.MediaType, clip.Bytes)));
        AddArray("videos", videos.Select(static clip => MediaAsset.DataUrl(clip.MediaType, clip.Bytes)));

        void AddArray(string field, IEnumerable<string> urls)
        {
            var array = new JsonArray();
            foreach (var url in urls) array.Add((JsonNode)JsonValue.Create(url)!);
            if (array.Count == 0) return;
            if (request.AdditionalProperties.ContainsKey(field))
                throw new ArgumentException($"Configure {field} through typed options or ExtraBody, once.", nameof(options));
            request.AdditionalProperties[field] = JsonContent.FromNode(array).Value;
        }
    }

    private static JsonObject AddUserMessage(JsonElement state, JsonArray images)
    {
        // Baseten reads images from OpenAI-style user messages. Keep an existing conversation and add one turn.
        if (state.ValueKind == JsonValueKind.Object && state.TryGetProperty("messages", out var existing) && existing.ValueKind == JsonValueKind.Array)
        {
            var conversation = JsonNode.Parse(state.GetRawText())!.AsObject();
            conversation["messages"]!.AsArray().Add((JsonNode)new JsonObject { ["role"] = "user", ["content"] = images });
            return conversation;
        }
        images.Insert(0, new JsonObject { ["type"] = "text", ["text"] = state.ValueKind == JsonValueKind.String ? state.GetString() : state.GetRawText() });
        return new JsonObject { ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = images }) };
    }
}
