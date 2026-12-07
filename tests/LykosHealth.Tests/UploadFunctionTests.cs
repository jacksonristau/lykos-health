using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using LykosHealth.UploadValidator;
using NSubstitute;

namespace LykosHealth.Tests;

public class UploadFunctionTests
{
    private const string Bucket = "test-bucket";

    private static IAmazonS3 S3With(string key, byte[] content)
    {
        var s3 = Substitute.For<IAmazonS3>();
        s3.GetObjectMetadataAsync(Bucket, key, Arg.Any<CancellationToken>())
            .Returns(new GetObjectMetadataResponse { ContentLength = content.Length });
        s3.GetObjectAsync(Bucket, key, Arg.Any<CancellationToken>())
            .Returns(_ => new GetObjectResponse { ResponseStream = new MemoryStream(content) });
        return s3;
    }

    [Fact]
    public async Task ValidJpeg_IsSanitizedAndOriginalDeleted()
    {
        const string key = "uploads/0b1c2d3e-0000-4000-8000-000000000000.jpg";
        var s3 = S3With(key, ImageSanitizerTests.JpegWithGps());

        var outcome = await new Function(s3).ProcessAsync(Bucket, key);

        Assert.True(outcome.valid);
        Assert.Equal("sanitized/0b1c2d3e-0000-4000-8000-000000000000.jpg", outcome.sanitizedKey);
        await s3.Received(1).PutObjectAsync(Arg.Is<PutObjectRequest>(r =>
            r.Key == outcome.sanitizedKey && r.ContentType == "image/jpeg"), Arg.Any<CancellationToken>());
        await s3.Received(1).DeleteObjectAsync(Bucket, key, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TextFileNamedJpg_IsDeletedNotSanitized()
    {
        const string key = "uploads/0b1c2d3e-0000-4000-8000-000000000001.jpg";
        var s3 = S3With(key, "this is not an image"u8.ToArray());

        var outcome = await new Function(s3).ProcessAsync(Bucket, key);

        Assert.False(outcome.valid);
        await s3.DidNotReceive().PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>());
        await s3.Received(1).DeleteObjectAsync(Bucket, key, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CorruptJpeg_IsRejected()
    {
        const string key = "uploads/0b1c2d3e-0000-4000-8000-000000000002.jpg";
        var s3 = S3With(key, ImageSanitizerTests.JpegWithGps().AsSpan(0, 30).ToArray());

        var outcome = await new Function(s3).ProcessAsync(Bucket, key);

        Assert.False(outcome.valid);
        Assert.StartsWith("could not decode", outcome.reason);
        await s3.DidNotReceive().PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HeaderOnlyJpeg_IsRejectedNotCrashed()
    {
        // Regression: ImageSharp throws NullReferenceException for SOI + APP0 + EOI with no image data.
        const string key = "uploads/0b1c2d3e-0000-4000-8000-000000000004.jpg";
        byte[] bytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00, 0xFF, 0xD9];
        var s3 = S3With(key, bytes);

        var outcome = await new Function(s3).ProcessAsync(Bucket, key);

        Assert.False(outcome.valid);
        await s3.DidNotReceive().PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>());
        await s3.Received(1).DeleteObjectAsync(Bucket, key, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OversizedFile_IsRejectedWithoutDownloading()
    {
        const string key = "uploads/0b1c2d3e-0000-4000-8000-000000000003.jpg";
        var s3 = Substitute.For<IAmazonS3>();
        s3.GetObjectMetadataAsync(Bucket, key, Arg.Any<CancellationToken>())
            .Returns(new GetObjectMetadataResponse { ContentLength = FileSignature.MaxBytes + 1 });

        var outcome = await new Function(s3).ProcessAsync(Bucket, key);

        Assert.False(outcome.valid);
        await s3.DidNotReceive().GetObjectAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await s3.Received(1).DeleteObjectAsync(Bucket, key, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AlreadyDeletedObject_IsSkipped()
    {
        const string key = "uploads/gone.jpg";
        var s3 = Substitute.For<IAmazonS3>();
        s3.GetObjectMetadataAsync(Bucket, key, Arg.Any<CancellationToken>())
            .Returns<GetObjectMetadataResponse>(_ => throw new AmazonS3Exception("nf") { StatusCode = HttpStatusCode.NotFound });

        var outcome = await new Function(s3).ProcessAsync(Bucket, key);
        Assert.Equal("upload_skipped", outcome.evt);
    }
}
