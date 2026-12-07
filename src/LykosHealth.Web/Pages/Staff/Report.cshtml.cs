using System.ComponentModel.DataAnnotations;
using LykosHealth.Web.Data;
using LykosHealth.Web.Models;
using LykosHealth.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace LykosHealth.Web.Pages.Staff;

public class ReportModel(AppDbContext db, IPhotoUploadService photos, UserManager<IdentityUser> users,
    ILogger<ReportModel> logger) : PageModel
{
    public Models.Report Item { get; private set; } = null!;
    public string? PhotoUrl { get; private set; }

    public record NoteView(string Author, string Body, DateTimeOffset CreatedAt);
    public IReadOnlyList<NoteView> Notes { get; private set; } = [];

    [BindProperty]
    [Required(ErrorMessage = "Enter a note.")]
    [StringLength(4000, ErrorMessage = "Notes can be up to {1} characters.")]
    public string? NoteBody { get; set; }

    public string? Message { get; private set; }
    public string? ErrorMessage { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken ct)
    {
        if (!await LoadAsync(id, ct)) return NotFound();
        Message = TempData["Message"] as string;
        return Page();
    }

    public async Task<IActionResult> OnPostStatusAsync(int id, ReportStatus to, uint version, CancellationToken ct)
    {
        var report = await db.Reports.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (report is null) return NotFound();

        if (report.Version != version)
            return await Conflict(id, ct);

        if (!StatusTransitions.CanTransition(report.Status, to))
        {
            await LoadAsync(id, ct);
            ErrorMessage = $"A report that is {report.Status.DisplayName()} can't be moved to {to.DisplayName()}.";
            return Page();
        }

        var userId = users.GetUserId(User)!;
        var from = report.Status;
        report.Status = to;
        report.UpdatedAt = DateTimeOffset.UtcNow;
        db.ReportNotes.Add(new ReportNote
        {
            ReportId = report.Id, AuthorId = userId, CreatedAt = report.UpdatedAt,
            Body = $"Status changed from {from.DisplayName()} to {to.DisplayName()}.",
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return await Conflict(id, ct);
        }

        logger.LogInformation("Report {TrackingId} status {From} -> {To} by {UserId}", report.TrackingId, from, to, userId);
        TempData["Message"] = $"Status changed to {to.DisplayName()}.";
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostNoteAsync(int id, CancellationToken ct)
    {
        if (!await db.Reports.AnyAsync(r => r.Id == id, ct)) return NotFound();
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(NoteBody))
        {
            await LoadAsync(id, ct);
            ErrorMessage = ModelState[nameof(NoteBody)]?.Errors.FirstOrDefault()?.ErrorMessage ?? "Enter a note.";
            return Page();
        }

        db.ReportNotes.Add(new ReportNote
        {
            ReportId = id, AuthorId = users.GetUserId(User)!, Body = NoteBody.Trim(), CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        TempData["Message"] = "Note added.";
        return RedirectToPage(null, null, new { id }, "notes-heading");
    }

    private async Task<IActionResult> Conflict(int id, CancellationToken ct)
    {
        await LoadAsync(id, ct);
        ErrorMessage = "Someone else updated this report while you were viewing it. Review the current status and try again.";
        return Page();
    }

    private async Task<bool> LoadAsync(int id, CancellationToken ct)
    {
        var report = await db.Reports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (report is null) return false;
        Item = report;
        Notes = await db.ReportNotes.AsNoTracking()
            .Where(n => n.ReportId == id)
            .OrderBy(n => n.CreatedAt)
            .Select(n => new NoteView(n.Author!.Email ?? "Unknown", n.Body, n.CreatedAt))
            .ToListAsync(ct);
        PhotoUrl = await photos.CreateViewUrlAsync(report.SanitizedPhotoKey, ct);
        return true;
    }
}
