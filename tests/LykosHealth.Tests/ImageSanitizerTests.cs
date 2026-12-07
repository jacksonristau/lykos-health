using LykosHealth.UploadValidator;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace LykosHealth.Tests;

public class ImageSanitizerTests
{
    /// <summary>Builds a JPEG with EXIF GPS coordinates and an orientation tag (rotate 90°).</summary>
    internal static byte[] JpegWithGps(int width = 40, int height = 20, ushort orientation = 6)
    {
        using var img = new Image<Rgba32>(width, height, new Rgba32(200, 30, 30));
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.GPSLatitudeRef, "N");
        exif.SetValue(ExifTag.GPSLatitude, [new Rational(47, 1), new Rational(36, 1), new Rational(22, 1)]);
        exif.SetValue(ExifTag.GPSLongitudeRef, "W");
        exif.SetValue(ExifTag.GPSLongitude, [new Rational(122, 1), new Rational(19, 1), new Rational(55, 1)]);
        exif.SetValue(ExifTag.Make, "TestCam");
        exif.SetValue(ExifTag.Orientation, orientation);
        img.Metadata.ExifProfile = exif;
        using var ms = new MemoryStream();
        img.Save(ms, new JpegEncoder());
        return ms.ToArray();
    }

    [Fact]
    public void TestImage_ActuallyContainsGps()
    {
        using var img = Image.Load(JpegWithGps());
        Assert.NotNull(img.Metadata.ExifProfile);
        Assert.True(img.Metadata.ExifProfile!.TryGetValue(ExifTag.GPSLatitude, out _));
    }

    [Fact]
    public void Jpeg_GpsAndExifAreRemoved()
    {
        var result = ImageSanitizer.Sanitize(new MemoryStream(JpegWithGps()), DetectedType.Jpeg);

        Assert.Equal("image/jpeg", result.ContentType);
        using var clean = Image.Load(result.Data);
        var exif = clean.Metadata.ExifProfile;
        Assert.True(exif is null || !exif.TryGetValue(ExifTag.GPSLatitude, out _));
        Assert.True(exif is null || !exif.TryGetValue(ExifTag.Make, out _));
        Assert.Null(clean.Metadata.XmpProfile);
        Assert.Null(clean.Metadata.IptcProfile);
    }

    [Fact]
    public void Jpeg_OrientationIsAppliedToPixels()
    {
        // 40x20 with "rotate 90" orientation should come out 20x40.
        var result = ImageSanitizer.Sanitize(new MemoryStream(JpegWithGps(40, 20, orientation: 6)), DetectedType.Jpeg);
        Assert.Equal(20, result.Width);
        Assert.Equal(40, result.Height);
    }

    [Fact]
    public void Png_IsReencodedWithoutMetadata()
    {
        using var img = new Image<Rgba32>(10, 10);
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Make, "TestCam");
        img.Metadata.ExifProfile = exif;
        using var ms = new MemoryStream();
        img.Save(ms, new PngEncoder());

        var result = ImageSanitizer.Sanitize(new MemoryStream(ms.ToArray()), DetectedType.Png);

        Assert.Equal("image/png", result.ContentType);
        using var clean = Image.Load(result.Data);
        Assert.True(clean.Metadata.ExifProfile is null || !clean.Metadata.ExifProfile.TryGetValue(ExifTag.Make, out _));
    }

    [Fact]
    public void LargeImage_IsDownscaled()
    {
        using var img = new Image<Rgba32>(5000, 1000);
        using var ms = new MemoryStream();
        img.Save(ms, new JpegEncoder());
        var result = ImageSanitizer.Sanitize(new MemoryStream(ms.ToArray()), DetectedType.Jpeg);
        Assert.Equal(ImageSanitizer.MaxDimension, result.Width);
    }

    [Fact]
    public void TruncatedJpeg_Throws()
    {
        var bytes = JpegWithGps().AsSpan(0, 30).ToArray(); // valid magic bytes, garbage after
        Assert.ThrowsAny<Exception>(() => ImageSanitizer.Sanitize(new MemoryStream(bytes), DetectedType.Jpeg));
    }
}
