namespace LykosHealth.UploadValidator;

public enum DetectedType { Unknown, Jpeg, Png }

public record ValidationResult(bool IsValid, DetectedType Type, string? Reason);

/// <summary>Validates uploads by their real content (magic bytes), not by name or Content-Type.</summary>
public static class FileSignature
{
    public const long MaxBytes = 5 * 1024 * 1024;
    public const int HeaderLength = 8;

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static DetectedType Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith(Png)) return DetectedType.Png;
        if (header.StartsWith(Jpeg)) return DetectedType.Jpeg;
        return DetectedType.Unknown;
    }

    public static ValidationResult Validate(string key, long size, ReadOnlySpan<byte> header)
    {
        if (size <= 0) return new(false, DetectedType.Unknown, "empty file");
        if (size > MaxBytes) return new(false, DetectedType.Unknown, $"too large ({size} bytes > {MaxBytes})");

        var type = Detect(header);
        if (type == DetectedType.Unknown) return new(false, type, "not a JPEG or PNG");

        var ext = Path.GetExtension(key).ToLowerInvariant();
        var expected = type == DetectedType.Jpeg ? ".jpg" : ".png";
        if (ext != expected && !(type == DetectedType.Jpeg && ext == ".jpeg"))
            return new(false, type, $"extension {ext} does not match content ({type})");

        return new(true, type, null);
    }
}
