using LykosHealth.Web.Data;
using LykosHealth.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace LykosHealth.Web.Pages.Report;

public class ConfirmationModel(AppDbContext db) : PageModel
{
    public string TrackingId { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(string? id, CancellationToken ct)
    {
        var normalized = TrackingIdGenerator.Normalize(id);
        if (normalized is null || !await db.Reports.AnyAsync(r => r.TrackingId == normalized, ct))
            return RedirectToPage("/Status");
        TrackingId = normalized;
        return Page();
    }
}
