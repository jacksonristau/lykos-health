using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace LykosHealth.Web.Services;

public static class PasswordChange
{
    public const string ClaimType = "lykos:password_change_required";
    public static Claim RequiredClaim => new(ClaimType, "true");

    public static bool IsRequired(ClaimsPrincipal user) => user.HasClaim(ClaimType, "true");

    /// <summary>Random temporary password for new/reset staff accounts (shown once to the admin).</summary>
    public static string GenerateTemporary()
    {
        const string alphabet = "ABCDEFGHJKMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";
        return string.Create(16, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        });
    }
}

/// <summary>Sends users with a temporary password to the change-password page before anything else.</summary>
public class RequirePasswordChangeFilter : IAsyncPageFilter
{
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        var path = context.ActionDescriptor.ViewEnginePath;
        var protectedArea = path.StartsWith("/Staff/", StringComparison.Ordinal) || path.StartsWith("/Admin/", StringComparison.Ordinal);
        if (protectedArea && PasswordChange.IsRequired(context.HttpContext.User))
        {
            context.Result = new RedirectToPageResult("/Account/ChangePassword");
            return;
        }
        await next();
    }
}
