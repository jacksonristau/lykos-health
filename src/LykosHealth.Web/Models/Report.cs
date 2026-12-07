using System.ComponentModel.DataAnnotations;

namespace LykosHealth.Web.Models;

public class Report
{
    public int Id { get; set; }

    [MaxLength(16)]
    public required string TrackingId { get; set; }

    public ReportCategory Category { get; set; }

    [MaxLength(4000)]
    public required string Description { get; set; }

    [MaxLength(300)]
    public required string LocationText { get; set; }

    public DateOnly ObservedDate { get; set; }

    [MaxLength(254)]
    public string? ContactEmail { get; set; }

    [MaxLength(200)]
    public string? PhotoKey { get; set; }

    public ReportStatus Status { get; set; } = ReportStatus.New;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Optimistic concurrency token (PostgreSQL xmin system column).</summary>
    public uint Version { get; set; }

    public List<ReportNote> Notes { get; set; } = [];

    /// <summary>Key of the EXIF-stripped copy written by the upload validator Lambda.</summary>
    public string? SanitizedPhotoKey =>
        PhotoKey is { } k && k.StartsWith("uploads/", StringComparison.Ordinal) ? "sanitized/" + k["uploads/".Length..] : null;
}
