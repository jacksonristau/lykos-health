using System.ComponentModel.DataAnnotations;

namespace LykosHealth.Web.Models;

/// <summary>Form model for the public submit page. Validated server-side.</summary>
public class ReportInput
{
    [Required(ErrorMessage = "Choose a category.")]
    [Display(Name = "Category")]
    public ReportCategory? Category { get; set; }

    [Required(ErrorMessage = "Describe the concern.")]
    [StringLength(4000, MinimumLength = 10, ErrorMessage = "Description must be between {2} and {1} characters.")]
    [Display(Name = "Description")]
    public string? Description { get; set; }

    [Required(ErrorMessage = "Enter the address or location.")]
    [StringLength(300, MinimumLength = 3, ErrorMessage = "Location must be between {2} and {1} characters.")]
    [Display(Name = "Address or location")]
    public string? LocationText { get; set; }

    [Required(ErrorMessage = "Enter the date you observed the concern.")]
    [DataType(DataType.Date)]
    [RecentDate(MaxYearsAgo = 2)]
    [Display(Name = "Date observed")]
    public DateOnly? ObservedDate { get; set; }

    [EmailAddress(ErrorMessage = "Enter a valid email address, or leave it blank.")]
    [StringLength(254)]
    [Display(Name = "Contact email (optional)")]
    public string? ContactEmail { get; set; }

    [RegularExpression(PhotoKeyRules.Pattern, ErrorMessage = "The photo upload was not recognized. Please try attaching it again.")]
    public string? PhotoKey { get; set; }
}

public static class PhotoKeyRules
{
    public const string Pattern = @"^uploads/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\.(jpg|png)$";
}

/// <summary>Date must not be in the future (1 day grace for time zones) and not older than MaxYearsAgo.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class RecentDateAttribute : ValidationAttribute
{
    public int MaxYearsAgo { get; set; } = 2;

    protected override ValidationResult? IsValid(object? value, ValidationContext ctx)
    {
        if (value is not DateOnly d) return ValidationResult.Success;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        string[] members = ctx.MemberName is null ? [] : [ctx.MemberName];
        if (d > today.AddDays(1)) return new ValidationResult("Date observed cannot be in the future.", members);
        if (d < today.AddYears(-MaxYearsAgo))
            return new ValidationResult($"Date observed must be within the last {MaxYearsAgo} years.", members);
        return ValidationResult.Success;
    }
}
