using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace LykosHealth.Web.Models;

public class ReportNote
{
    public int Id { get; set; }

    public int ReportId { get; set; }
    public Report? Report { get; set; }

    [MaxLength(450)]
    public required string AuthorId { get; set; }
    public IdentityUser? Author { get; set; }

    [MaxLength(4000)]
    public required string Body { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
