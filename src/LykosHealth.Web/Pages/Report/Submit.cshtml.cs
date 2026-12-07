using LykosHealth.Web.Data;
using LykosHealth.Web.Models;
using LykosHealth.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LykosHealth.Web.Pages.Report;

[EnableRateLimiting("public-submit")]
public class SubmitModel(AppDbContext db, IPhotoUploadService uploads, ILogger<SubmitModel> logger) : PageModel
{
    private const int MaxTrackingIdAttempts = 5;

    [BindProperty]
    public ReportInput Input { get; set; } = new();

    public bool PhotoUploadsEnabled => uploads.IsConfigured;

    /// <summary>Ordered list of (field id, message) for the error summary.</summary>
    public IReadOnlyList<(string FieldId, string Message)> Errors { get; private set; } = [];

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            Errors = CollectErrors();
            return Page();
        }

        var now = DateTimeOffset.UtcNow;
        for (var attempt = 1; ; attempt++)
        {
            var report = new Models.Report
            {
                TrackingId = TrackingIdGenerator.New(),
                Category = Input.Category!.Value,
                Description = Input.Description!.Trim(),
                LocationText = Input.LocationText!.Trim(),
                ObservedDate = Input.ObservedDate!.Value,
                ContactEmail = string.IsNullOrWhiteSpace(Input.ContactEmail) ? null : Input.ContactEmail.Trim(),
                PhotoKey = string.IsNullOrWhiteSpace(Input.PhotoKey) ? null : Input.PhotoKey,
                Status = ReportStatus.New,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Reports.Add(report);
            try
            {
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Report {TrackingId} submitted (category {Category}, photo {HasPhoto})",
                    report.TrackingId, report.Category, report.PhotoKey is not null);
                return RedirectToPage("Confirmation", new { id = report.TrackingId });
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
                                               && attempt < MaxTrackingIdAttempts)
            {
                db.Entry(report).State = EntityState.Detached;
                logger.LogWarning("Tracking ID collision on attempt {Attempt}; retrying", attempt);
            }
        }
    }

    /// <summary>Returns a short-lived presigned S3 PUT URL. Anti-forgery is enforced (POST handler).</summary>
    public IActionResult OnPostPresign([FromForm] string contentType)
    {
        var result = uploads.CreateUploadUrl(contentType ?? "");
        if (result is null) return BadRequest(new { error = "Only JPEG and PNG photos are accepted." });
        return new JsonResult(new { url = result.Url, key = result.Key, contentType = result.ContentType });
    }

    public string? ErrorFor(string field) =>
        ModelState.TryGetValue($"Input.{field}", out var e) && e.Errors.Count > 0 ? e.Errors[0].ErrorMessage : null;

    private List<(string, string)> CollectErrors()
    {
        // Keep the summary in the same order as the form fields.
        string[] order = [nameof(ReportInput.Category), nameof(ReportInput.Description), nameof(ReportInput.LocationText),
                          nameof(ReportInput.ObservedDate), nameof(ReportInput.ContactEmail), nameof(ReportInput.PhotoKey)];
        var list = new List<(string, string)>();
        foreach (var f in order)
        {
            var msg = ErrorFor(f);
            if (msg is null) continue;
            if (f == nameof(ReportInput.ObservedDate) && msg.Contains("is not valid")) msg = "Enter a real date, like 2026-11-28.";
            list.Add((FieldId(f), msg));
        }
        return list;
    }

    public static string FieldId(string field) => field switch
    {
        nameof(ReportInput.Category) => "category-0",
        nameof(ReportInput.PhotoKey) => "photo",
        _ => $"Input_{field}",
    };
}
