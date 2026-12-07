using LykosHealth.Web.Data;
using LykosHealth.Web.Models;
using LykosHealth.Web.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace LykosHealth.Web.Pages;

[EnableRateLimiting("public-submit")]
public class StatusModel(AppDbContext db) : PageModel
{
    public string? Query { get; private set; }
    public string? Error { get; private set; }
    public StatusResult? Result { get; private set; }

    public record StatusResult(string TrackingId, ReportCategory Category, ReportStatus Status,
        DateTimeOffset SubmittedAt, DateTimeOffset UpdatedAt);

    public async Task OnGetAsync(string? id, CancellationToken ct)
    {
        Query = id;
        if (id is null) return;

        var normalized = TrackingIdGenerator.Normalize(id);
        if (normalized is null)
        {
            Error = "Enter a tracking ID in the format LH-XXXXXXXX.";
            return;
        }

        Result = await db.Reports.AsNoTracking()
            .Where(r => r.TrackingId == normalized)
            .Select(r => new StatusResult(r.TrackingId, r.Category, r.Status, r.CreatedAt, r.UpdatedAt))
            .FirstOrDefaultAsync(ct);

        if (Result is null) Error = $"We couldn't find a report with tracking ID {normalized}. Check the ID and try again.";
    }
}
