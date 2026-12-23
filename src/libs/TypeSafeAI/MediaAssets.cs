namespace TypeSafeAI;

/// <summary>An audio clip for providers that listen to it directly, without a transcript.</summary>
public sealed class AudioAsset
{
    internal const int MaximumBytes = 16 * 1024 * 1024;

    private AudioAsset(byte[] bytes, string format)
    {
        MediaAsset.RequireSize(bytes.LongLength, MaximumBytes);
        MediaType = format.ToUpperInvariant() switch
        {
            "WAV" => "audio/wav",
            "MP3" => "audio/mpeg",
            "FLAC" => "audio/flac",
            "OGG" => "audio/ogg",
            _ => throw new ArgumentException("Only WAV, MP3, FLAC, and OGG audio is supported.", nameof(format)),
        };
        Bytes = bytes;
    }

    public string MediaType { get; }
    internal byte[] Bytes { get; }

    /// <summary>Copies encoded audio bytes. Format is wav, mp3, flac, or ogg.</summary>
    public static AudioAsset FromBytes(ReadOnlySpan<byte> bytes, string format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return new(bytes.ToArray(), format);
    }

    /// <summary>Reads an audio file, taking the format from its extension.</summary>
    public static async Task<AudioAsset> FromFileAsync(string path, CancellationToken cancellationToken = default) =>
        new(await MediaAsset.ReadAsync(path, MaximumBytes, cancellationToken).ConfigureAwait(false), Path.GetExtension(path).TrimStart('.'));
}

/// <summary>A short video for providers that watch it directly.</summary>
public sealed class VideoAsset
{
    internal const int MaximumBytes = 16 * 1024 * 1024;

    private VideoAsset(byte[] bytes, string format)
    {
        MediaAsset.RequireSize(bytes.LongLength, MaximumBytes);
        MediaType = format.ToUpperInvariant() switch
        {
            "MP4" => "video/mp4",
            "WEBM" => "video/webm",
            _ => throw new ArgumentException("Only MP4 and WebM video is supported.", nameof(format)),
        };
        Bytes = bytes;
    }

    public string MediaType { get; }
    internal byte[] Bytes { get; }

    /// <summary>Copies encoded video bytes. Format is mp4 or webm.</summary>
    public static VideoAsset FromBytes(ReadOnlySpan<byte> bytes, string format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return new(bytes.ToArray(), format);
    }

    /// <summary>Reads a video file, taking the format from its extension.</summary>
    public static async Task<VideoAsset> FromFileAsync(string path, CancellationToken cancellationToken = default) =>
        new(await MediaAsset.ReadAsync(path, MaximumBytes, cancellationToken).ConfigureAwait(false), Path.GetExtension(path).TrimStart('.'));
}

internal static class MediaAsset
{
    internal static void RequireSize(long length, int maximum)
    {
        if (length == 0 || length > maximum)
            throw new ArgumentException($"Media must contain between 1 byte and {maximum} bytes.");
    }

    internal static async Task<byte[]> ReadAsync(string path, int maximum, CancellationToken cancellationToken)
    {
        RequireSize(new FileInfo(path).Length, maximum);
        return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
    }

    internal static string DataUrl(string mediaType, byte[] bytes) =>
        "data:" + mediaType + ";base64," + Convert.ToBase64String(bytes);
}
