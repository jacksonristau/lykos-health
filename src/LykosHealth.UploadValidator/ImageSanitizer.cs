using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Processing;

namespace LykosHealth.UploadValidator;

public record SanitizeResult(byte[] Data, string ContentType, int Width, int Height);

/// <summary>
/// Re-encodes an image with all metadata removed (EXIF incl. GPS, IPTC, XMP). Orientation from EXIF is
/// applied to the pixels first so photos don't end up sideways. Decoding the full image also proves
/// the file is a real, intact image rather than just something with the right magic bytes.
/// </summary>
public static class ImageSanitizer
{
    public const int MaxPixels = 24_000_000;   // decompression-bomb guard (~24 MP; fits the 512 MB Lambda)
    public const int MaxDimension = 4096;      // downscale anything larger on the long edge

    public static SanitizeResult Sanitize(Stream input, DetectedType type)
    {
        var decoderOptions = new DecoderOptions { MaxFrames = 1 };

        var info = Image.Identify(decoderOptions, input);
        if ((long)info.Width * info.Height > MaxPixels)
            throw new InvalidImageContentException($"Image is too large ({info.Width}x{info.Height}).");
        input.Position = 0;

        using var image = Image.Load(decoderOptions, input);
        image.Mutate(x =>
        {
            x.AutoOrient();
            if (image.Width > MaxDimension || image.Height > MaxDimension)
                x.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(MaxDimension, MaxDimension) });
        });

        image.Metadata.ExifProfile = null;
        image.Metadata.IptcProfile = null;
        image.Metadata.XmpProfile = null;
        foreach (var frame in image.Frames)
        {
            frame.Metadata.ExifProfile = null;
            frame.Metadata.IptcProfile = null;
            frame.Metadata.XmpProfile = null;
        }

        using var output = new MemoryStream();
        string contentType;
        if (type == DetectedType.Png)
        {
            image.Metadata.GetPngMetadata().TextData.Clear();
            image.Save(output, new PngEncoder());
            contentType = "image/png";
        }
        else
        {
            image.Save(output, new JpegEncoder { Quality = 85 });
            contentType = "image/jpeg";
        }
        return new SanitizeResult(output.ToArray(), contentType, image.Width, image.Height);
    }
}
