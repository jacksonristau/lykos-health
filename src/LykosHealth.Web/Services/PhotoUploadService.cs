using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;

namespace LykosHealth.Web.Services;

public class StorageOptions
{
    public string BucketName { get; set; } = "";
    public int PresignMinutes { get; set; } = 5;
}

public record PresignResult(string Url, string Key, string ContentType);

public interface IPhotoUploadService
{
    bool IsConfigured { get; }
    PresignResult? CreateUploadUrl(string contentType);

    /// <summary>Short-lived GET URL for a sanitized photo, or null if it doesn't exist (still processing or rejected).</summary>
    Task<string?> CreateViewUrlAsync(string? sanitizedKey, CancellationToken ct = default);
}

public class PhotoUploadService(IAmazonS3 s3, IOptions<StorageOptions> options) : IPhotoUploadService
{
    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = "jpg",
        ["image/png"] = "png",
    };

    public bool IsConfigured => !string.IsNullOrEmpty(options.Value.BucketName);

    public PresignResult? CreateUploadUrl(string contentType)
    {
        if (!IsConfigured || !Extensions.TryGetValue(contentType, out var ext)) return null;

        var key = $"uploads/{Guid.NewGuid():D}.{ext}";
        var url = s3.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = options.Value.BucketName,
            Key = key,
            Verb = HttpVerb.PUT,
            ContentType = contentType.ToLowerInvariant(),
            Expires = DateTime.UtcNow.AddMinutes(options.Value.PresignMinutes),
        });
        return new PresignResult(url, key, contentType.ToLowerInvariant());
    }

    public async Task<string?> CreateViewUrlAsync(string? sanitizedKey, CancellationToken ct = default)
    {
        if (!IsConfigured || sanitizedKey is null || !sanitizedKey.StartsWith("sanitized/", StringComparison.Ordinal)) return null;
        try
        {
            await s3.GetObjectMetadataAsync(options.Value.BucketName, sanitizedKey, ct);
        }
        catch (AmazonS3Exception e) when (e.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden)
        {
            return null;
        }
        return await s3.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = options.Value.BucketName,
            Key = sanitizedKey,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.AddMinutes(options.Value.PresignMinutes),
        });
    }
}

/// <summary>Used when no bucket is configured (e.g. local dev): the photo field is hidden.</summary>
public class DisabledPhotoUploadService : IPhotoUploadService
{
    public bool IsConfigured => false;
    public PresignResult? CreateUploadUrl(string contentType) => null;
    public Task<string?> CreateViewUrlAsync(string? sanitizedKey, CancellationToken ct = default) => Task.FromResult<string?>(null);
}
