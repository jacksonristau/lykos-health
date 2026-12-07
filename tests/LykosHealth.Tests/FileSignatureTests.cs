using LykosHealth.UploadValidator;

namespace LykosHealth.Tests;

public class FileSignatureTests
{
    private static readonly byte[] JpegHeader = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46];
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] TextHeader = "hello wo"u8.ToArray();
    private static readonly byte[] GifHeader = "GIF89a\0\0"u8.ToArray();

    [Fact] public void Jpeg_IsValid() => Assert.True(FileSignature.Validate("uploads/a.jpg", 1000, JpegHeader).IsValid);
    [Fact] public void Png_IsValid() => Assert.True(FileSignature.Validate("uploads/a.png", 1000, PngHeader).IsValid);

    [Fact]
    public void TextRenamedToJpg_IsInvalid()
    {
        var r = FileSignature.Validate("uploads/a.jpg", 1000, TextHeader);
        Assert.False(r.IsValid);
        Assert.Equal(DetectedType.Unknown, r.Type);
    }

    [Fact] public void Gif_IsInvalid() => Assert.False(FileSignature.Validate("uploads/a.png", 1000, GifHeader).IsValid);

    [Fact]
    public void PngNamedJpg_IsInvalid() => Assert.False(FileSignature.Validate("uploads/a.jpg", 1000, PngHeader).IsValid);

    [Fact]
    public void TooLarge_IsInvalid() =>
        Assert.False(FileSignature.Validate("uploads/a.jpg", FileSignature.MaxBytes + 1, JpegHeader).IsValid);

    [Fact] public void Empty_IsInvalid() => Assert.False(FileSignature.Validate("uploads/a.jpg", 0, []).IsValid);

    [Fact]
    public void TruncatedHeader_IsInvalid() =>
        Assert.False(FileSignature.Validate("uploads/a.png", 4, PngHeader.AsSpan(0, 4)).IsValid);
}
