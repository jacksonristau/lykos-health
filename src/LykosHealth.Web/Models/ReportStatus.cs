using System.ComponentModel.DataAnnotations;

namespace LykosHealth.Web.Models;

public enum ReportStatus
{
    [Display(Name = "New")] New,
    [Display(Name = "In review")] InReview,
    [Display(Name = "Resolved")] Resolved,
}
