using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace LykosHealth.Web.Models;

public static class EnumExtensions
{
    public static string DisplayName(this Enum value) =>
        value.GetType().GetMember(value.ToString()).FirstOrDefault()?.GetCustomAttribute<DisplayAttribute>()?.Name
        ?? value.ToString();
}
