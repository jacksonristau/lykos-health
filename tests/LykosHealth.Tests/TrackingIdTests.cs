using LykosHealth.Web.Services;

namespace LykosHealth.Tests;

public class TrackingIdTests
{
    [Fact]
    public void New_HasExpectedFormat()
    {
        var id = TrackingIdGenerator.New();
        Assert.Matches("^LH-[0-9A-HJKMNP-TV-Z]{8}$", id);
    }

    [Fact]
    public void New_IsUniqueAcrossManyCalls()
    {
        var ids = Enumerable.Range(0, 10_000).Select(_ => TrackingIdGenerator.New()).ToHashSet();
        Assert.Equal(10_000, ids.Count);
    }

    [Theory]
    [InlineData("LH-7K3M9QX2", "LH-7K3M9QX2")]
    [InlineData("  lh-7k3m9qx2 ", "LH-7K3M9QX2")]
    [InlineData("7K3M9QX2", "LH-7K3M9QX2")]
    [InlineData("LH-7K3M9QXO", "LH-7K3M9QX0")] // O read as zero
    [InlineData("LH-7K3M9QXI", "LH-7K3M9QX1")] // I read as one
    public void Normalize_AcceptsCommonVariants(string input, string expected) =>
        Assert.Equal(expected, TrackingIdGenerator.Normalize(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("LH-123")]
    [InlineData("LH-7K3M9QX2X")]
    [InlineData("LH-7K3M9QU2")] // U not in alphabet
    [InlineData("'; DROP TABLE")]
    public void Normalize_RejectsInvalid(string? input) => Assert.Null(TrackingIdGenerator.Normalize(input));
}
