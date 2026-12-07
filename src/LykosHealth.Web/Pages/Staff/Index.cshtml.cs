using LykosHealth.Web.Data;
using LykosHealth.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace LykosHealth.Web.Pages.Staff;

public class IndexModel(AppDbContext db) : PageModel
{
    public const int PageSize = 25;

    public enum SortOption { Newest, Oldest, ObservedNewest, ObservedOldest, Status }

    [BindProperty(SupportsGet = true)] public ReportCategory? Category { get; set; }
    [BindProperty(SupportsGet = true)] public ReportStatus? Status { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? To { get; set; }
    [BindProperty(SupportsGet = true)] public SortOption Sort { get; set; } = SortOption.Newest;
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNumber { get; set; } = 1;

    public record Row(int Id, string TrackingId, ReportCategory Category, ReportStatus Status, string LocationText,
        DateOnly ObservedDate, DateTimeOffset CreatedAt, int NoteCount, bool HasPhoto);

    public IReadOnlyList<Row> Rows { get; private set; } = [];
    public int Total { get; private set; }
    public int PageCount => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    public Dictionary<ReportStatus, int> Counts { get; private set; } = [];
    public bool HasFilters => Category is not null || Status is not null || From is not null || To is not null;

    public static string SortLabel(SortOption s) => s switch
    {
        SortOption.Newest => "Newest submitted first",
        SortOption.Oldest => "Oldest submitted first",
        SortOption.ObservedNewest => "Most recently observed first",
        SortOption.ObservedOldest => "Earliest observed first",
        SortOption.Status => "Status (New first)",
        _ => s.ToString(),
    };

    public async Task OnGetAsync(CancellationToken ct)
    {
        Counts = await db.Reports.GroupBy(r => r.Status)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var q = db.Reports.AsNoTracking().AsQueryable();
        if (Category is { } c) q = q.Where(r => r.Category == c);
        if (Status is { } s) q = q.Where(r => r.Status == s);
        // Date filters apply to the date the concern was observed.
        if (From is { } f) q = q.Where(r => r.ObservedDate >= f);
        if (To is { } t) q = q.Where(r => r.ObservedDate <= t);

        q = Sort switch
        {
            SortOption.Oldest => q.OrderBy(r => r.CreatedAt),
            SortOption.ObservedNewest => q.OrderByDescending(r => r.ObservedDate).ThenByDescending(r => r.CreatedAt),
            SortOption.ObservedOldest => q.OrderBy(r => r.ObservedDate).ThenBy(r => r.CreatedAt),
            // Status is stored as text; order by workflow position instead of alphabetically.
            SortOption.Status => q.OrderBy(r => r.Status == ReportStatus.New ? 0 : r.Status == ReportStatus.InReview ? 1 : 2)
                                  .ThenByDescending(r => r.CreatedAt),
            _ => q.OrderByDescending(r => r.CreatedAt),
        };

        Total = await q.CountAsync(ct);
        PageNumber = Math.Clamp(PageNumber, 1, PageCount);
        Rows = await q.Skip((PageNumber - 1) * PageSize).Take(PageSize)
            .Select(r => new Row(r.Id, r.TrackingId, r.Category, r.Status, r.LocationText, r.ObservedDate, r.CreatedAt,
                r.Notes.Count, r.PhotoKey != null))
            .ToListAsync(ct);
    }

    public Dictionary<string, string> RouteFor(int page)
    {
        var d = new Dictionary<string, string?>
        {
            ["Category"] = Category?.ToString(),
            ["Status"] = Status?.ToString(),
            ["From"] = From?.ToString("yyyy-MM-dd"),
            ["To"] = To?.ToString("yyyy-MM-dd"),
            ["Sort"] = Sort == SortOption.Newest ? null : Sort.ToString(),
            ["p"] = page == 1 ? null : page.ToString(),
        };
        return d.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value!);
    }
}
