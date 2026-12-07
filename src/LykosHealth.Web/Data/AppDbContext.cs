using LykosHealth.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LykosHealth.Web.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<ReportNote> ReportNotes => Set<ReportNote>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<Report>(e =>
        {
            e.HasIndex(r => r.TrackingId).IsUnique();
            e.HasIndex(r => new { r.Status, r.CreatedAt });
            e.Property(r => r.Category).HasConversion<string>().HasMaxLength(32);
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(r => r.Version).IsRowVersion();
            e.Ignore(r => r.SanitizedPhotoKey);
        });

        b.Entity<ReportNote>(e =>
        {
            e.HasOne(n => n.Report).WithMany(r => r.Notes).HasForeignKey(n => n.ReportId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(n => n.Author).WithMany().HasForeignKey(n => n.AuthorId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(n => new { n.ReportId, n.CreatedAt });
        });
    }
}
