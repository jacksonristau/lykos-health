using System.ComponentModel.DataAnnotations;

namespace LykosHealth.Web.Models;

public enum ReportCategory
{
    [Display(Name = "Food safety")] FoodSafety,
    [Display(Name = "Unsafe housing")] UnsafeHousing,
    [Display(Name = "Sanitation")] Sanitation,
    [Display(Name = "Other")] Other,
}
