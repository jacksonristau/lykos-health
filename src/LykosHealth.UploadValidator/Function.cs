using System.Text.Json;
using Amazon.Lambda.Core;
using Amazon.Lambda.S3Events;
using Amazon.S3;
using Amazon.S3.Model;

[assembly: LambdaSerializer(typeof(Amazon.Lambda.Serialization.SystemTextJson.DefaultLambdaJsonSerializer))]

namespace LykosHealth.UploadValidator;

/// <summary>
/// Triggered by S3 ObjectCreated on uploads/.
///   1. Checks size and real file type (magic bytes).
///   2. Decodes the image and re-encodes it without EXIF/GPS/IPTC/XMP metadata.
///   3. Writes the clean copy to sanitized/&lt;same name&gt;.
///   4. Deletes the original upload (valid or not), so un-sanitized photos never persist.
/// </summary>
public class Function
{
    private readonly IAmazonS3 _s3;

    public Function() : this(new AmazonS3Client()) { }

    public Function(IAmazonS3 s3) => _s3 = s3;

    public async Task FunctionHandler(S3Event evnt, ILambdaContext context)
    {
        foreach (var record in evnt.Records ?? [])
        {
            var bucket = record.S3.Bucket.Name;
            var key = Uri.UnescapeDataString(record.S3.Object.Key.Replace('+', ' '));
            if (!key.StartsWith("uploads/", StringComparison.Ordinal)) continue;

            var outcome = await ProcessAsync(bucket, key);
            context.Logger.LogInformation(JsonSerializer.Serialize(outcome));
        }
    }

    public record Outcome(string evt, string bucket, string key, bool valid, string type, string? reason,
        string? sanitizedKey, long? originalBytes, long? sanitizedBytes);

    internal async Task<Outcome> ProcessAsync(string bucket, string key)
    {
        GetObjectMetadataResponse head;
        try
        {
            head = await _s3.GetObjectMetadataAsync(bucket, key);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return new("upload_skipped", bucket, key, false, "unknown", "object no longer exists", null, null, null);
        }

        var size = head.ContentLength;
        ValidationResult check;
        byte[]? content = null;

        if (size <= 0 || size > FileSignature.MaxBytes)
        {
            check = FileSignature.Validate(key, size, ReadOnlySpan<byte>.Empty);
        }
        else
        {
            using var obj = await _s3.GetObjectAsync(bucket, key);
            using var buffer = new MemoryStream((int)size);
            await obj.ResponseStream.CopyToAsync(buffer);
            content = buffer.ToArray();
            check = FileSignature.Validate(key, content.LongLength, content.AsSpan(0, Math.Min(content.Length, FileSignature.HeaderLength)));
        }

        if (!check.IsValid || content is null)
        {
            await _s3.DeleteObjectAsync(bucket, key);
            return new("upload_rejected", bucket, key, false, check.Type.ToString().ToLowerInvariant(), check.Reason, null, size, null);
        }

        SanitizeResult clean;
        try
        {
            clean = ImageSanitizer.Sanitize(new MemoryStream(content, writable: false), check.Type);
        }
        // Any decode failure means "not a usable image". ImageSharp can throw more than its own exception
        // types on malformed input (e.g. NullReferenceException on a header-only JPEG), so catch broadly.
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await _s3.DeleteObjectAsync(bucket, key);
            return new("upload_rejected", bucket, key, false, check.Type.ToString().ToLowerInvariant(),
                "could not decode image: " + e.Message, null, size, null);
        }

        var sanitizedKey = SanitizedKeyFor(key);
        await _s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = sanitizedKey,
            InputStream = new MemoryStream(clean.Data, writable: false),
            ContentType = clean.ContentType,
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
        });
        await _s3.DeleteObjectAsync(bucket, key);

        return new("upload_sanitized", bucket, key, true, check.Type.ToString().ToLowerInvariant(), null,
            sanitizedKey, size, clean.Data.LongLength);
    }

    public static string SanitizedKeyFor(string uploadKey) => "sanitized/" + uploadKey["uploads/".Length..];
}
