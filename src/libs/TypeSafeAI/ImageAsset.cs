namespace TypeSafeAI;

/// <summary>A PNG, JPEG, or WebP upload. Prepare dimensions and orientation before sending. Not every provider accepts WebP.</summary>
public sealed class ImageAsset
{
    private readonly byte[] _bytes;

    private ImageAsset(byte[] bytes, string format)
    {
        if (bytes.Length == 0 || bytes.Length > 16 * 1024 * 1024)
            throw new ArgumentException("An image must contain between 1 byte and 16 MiB.", nameof(bytes));
        Format = format.ToLowerInvariant() switch
        {
            "png" => "png",
            "jpg" or "jpeg" => "jpg",
            "webp" => "webp",
            _ => throw new ArgumentException("Only PNG, JPEG, and WebP images are supported.", nameof(format)),
        };
        _bytes = bytes;
    }

    /// <summary>A unique reference to use as a string anywhere in the request's content.</summary>
    public string Reference { get; } = Guid.NewGuid().ToString();
    public string Format { get; }
    internal byte[] Bytes => _bytes;
    internal string MediaType => Format switch { "png" => "image/png", "webp" => "image/webp", _ => "image/jpeg" };

    internal void RejectWebP(SystemOneProvider provider)
    {
        if (Format == "webp") throw new NotSupportedException($"The {provider} profile accepts PNG and JPEG images only.");
    }

    /// <summary>Copies encoded image bytes so callers can safely reuse or modify their buffer.</summary>
    public static ImageAsset FromBytes(ReadOnlySpan<byte> bytes, string format) => new(bytes.ToArray(), format);

    /// <summary>Reads a PNG, JPEG, or WebP file. The SDK does not resize or rotate it.</summary>
    public static async Task<ImageAsset> FromFileAsync(string path, CancellationToken cancellationToken = default)
    {
        var format = Path.GetExtension(path).TrimStart('.');
        if (new FileInfo(path).Length > 16 * 1024 * 1024)
            throw new ArgumentException("An image cannot exceed 16 MiB.", nameof(path));
        return new ImageAsset(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false), format);
    }
}
