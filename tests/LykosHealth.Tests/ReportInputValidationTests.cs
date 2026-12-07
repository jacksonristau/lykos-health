using System.ComponentModel.DataAnnotations;
using LykosHealth.Web.Models;

namespace LykosHealth.Tests;

public class ReportInputValidationTests
{
    private static ReportInput Valid() => new()
    {
        Category = ReportCategory.FoodSafety,
        Description = "Raw chicken stored above salad at the deli counter.",
        LocationText = "123 Main St",
        ObservedDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1),
    };

    private static List<ValidationResult> Validate(ReportInput input)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(input, new ValidationContext(input), results, validateAllProperties: true);
        return results;
    }

    private static void AssertInvalid(ReportInput input, string member) =>
        Assert.Contains(Validate(input), r => r.MemberNames.Contains(member));

    [Fact]
    public void ValidInput_HasNoErrors() => Assert.Empty(Validate(Valid()));

    [Fact]
    public void MissingCategory_IsInvalid() { var i = Valid(); i.Category = null; AssertInvalid(i, nameof(i.Category)); }

    [Fact]
    public void ShortDescription_IsInvalid() { var i = Valid(); i.Description = "bad"; AssertInvalid(i, nameof(i.Description)); }

    [Fact]
    public void MissingLocation_IsInvalid() { var i = Valid(); i.LocationText = ""; AssertInvalid(i, nameof(i.LocationText)); }

    [Fact]
    public void FutureDate_IsInvalid()
    {
        var i = Valid(); i.ObservedDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5);
        AssertInvalid(i, nameof(i.ObservedDate));
    }

    [Fact]
    public void BadEmail_IsInvalid() { var i = Valid(); i.ContactEmail = "not-an-email"; AssertInvalid(i, nameof(i.ContactEmail)); }

    [Fact]
    public void ValidPhotoKey_IsAccepted()
    {
        var i = Valid(); i.PhotoKey = $"uploads/{Guid.NewGuid():D}.jpg";
        Assert.Empty(Validate(i));
    }

    [Theory]
    [InlineData("sanitized/0b1c2d3e-0000-4000-8000-000000000000.jpg")]
    [InlineData("uploads/../secret.jpg")]
    [InlineData("uploads/0b1c2d3e-0000-4000-8000-000000000000.exe")]
    [InlineData("https://evil.example/x.jpg")]
    public void ForeignPhotoKey_IsRejected(string key)
    {
        var i = Valid(); i.PhotoKey = key;
        AssertInvalid(i, nameof(i.PhotoKey));
    }
}
