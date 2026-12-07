using System.ComponentModel.DataAnnotations;
using LykosHealth.Web.Models;
using LykosHealth.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace LykosHealth.Web.Pages.Admin;

public class StaffModel(UserManager<IdentityUser> users, ILogger<StaffModel> logger) : PageModel
{
    public record Account(string Id, string Email, bool IsAdmin, bool IsDisabled, bool IsLockedOut, bool MustChangePassword, bool IsSelf);

    public class NewAccountInput
    {
        [Required(ErrorMessage = "Enter an email address.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        [StringLength(254)]
        public string? Email { get; set; }

        public bool MakeAdmin { get; set; }
    }

    [BindProperty] public NewAccountInput Input { get; set; } = new();

    public IReadOnlyList<Account> Accounts { get; private set; } = [];
    public string? Message { get; private set; }
    public string? ErrorMessage { get; private set; }
    public List<(string FieldId, string Message)> Errors { get; } = [];

    /// <summary>Set only in the POST response that created/reset an account. Shown once, never stored.</summary>
    public (string Email, string Password)? IssuedPassword { get; private set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (!ModelState.IsValid)
        {
            if (ModelState.TryGetValue("Input.Email", out var e) && e.Errors.Count > 0) Errors.Add(("Input_Email", e.Errors[0].ErrorMessage));
            await LoadAsync();
            return Page();
        }

        var email = Input.Email!.Trim();
        if (await users.FindByEmailAsync(email) is not null)
        {
            Errors.Add(("Input_Email", "An account with that email address already exists."));
            await LoadAsync();
            return Page();
        }

        var password = PasswordChange.GenerateTemporary();
        var user = new IdentityUser { UserName = email, Email = email, EmailConfirmed = true };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            foreach (var err in result.Errors) Errors.Add(("Input_Email", err.Description));
            await LoadAsync();
            return Page();
        }
        await users.AddToRoleAsync(user, Roles.Staff);
        if (Input.MakeAdmin) await users.AddToRoleAsync(user, Roles.Admin);
        await users.AddClaimAsync(user, PasswordChange.RequiredClaim);

        logger.LogInformation("Admin {AdminId} created staff account {UserId} (admin: {IsAdmin})", users.GetUserId(User), user.Id, Input.MakeAdmin);
        IssuedPassword = (email, password);
        Message = $"Account created for {email}.";
        Input = new();
        ModelState.Clear();
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAdminAsync(string userId, bool grant) =>
        await ChangeAsync(userId, async user =>
        {
            var r = grant ? await users.AddToRoleAsync(user, Roles.Admin) : await users.RemoveFromRoleAsync(user, Roles.Admin);
            return r.Succeeded ? $"{user.Email} is {(grant ? "now an admin" : "no longer an admin")}." : null;
        });

    public async Task<IActionResult> OnPostDisableAsync(string userId, bool disable) =>
        await ChangeAsync(userId, async user =>
        {
            await users.SetLockoutEnabledAsync(user, true);
            var r = await users.SetLockoutEndDateAsync(user, disable ? DateTimeOffset.MaxValue : null);
            if (!disable) await users.ResetAccessFailedCountAsync(user);
            // Changing the security stamp signs the user out everywhere within the validation interval.
            await users.UpdateSecurityStampAsync(user);
            return r.Succeeded ? $"{user.Email} has been {(disable ? "disabled" : "enabled")}." : null;
        });

    public async Task<IActionResult> OnPostResetAsync(string userId)
    {
        string? password = null;
        var result = await ChangeAsync(userId, async user =>
        {
            password = PasswordChange.GenerateTemporary();
            var token = await users.GeneratePasswordResetTokenAsync(user);
            var r = await users.ResetPasswordAsync(user, token, password);
            if (!r.Succeeded) return null;
            if (!(await users.GetClaimsAsync(user)).Any(c => c.Type == PasswordChange.ClaimType))
                await users.AddClaimAsync(user, PasswordChange.RequiredClaim);
            await users.ResetAccessFailedCountAsync(user);
            IssuedPassword = (user.Email!, password);
            return $"Password reset for {user.Email}.";
        }, redirectOnSuccess: false);
        return result;
    }

    private async Task<IActionResult> ChangeAsync(string userId, Func<IdentityUser, Task<string?>> change, bool redirectOnSuccess = true)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null) return NotFound();
        if (user.Id == users.GetUserId(User))
        {
            ErrorMessage = "You can't change your own account here. Ask another admin.";
            await LoadAsync();
            return Page();
        }

        var message = await change(user);
        logger.LogInformation("Admin {AdminId} changed account {UserId}: {Message}", users.GetUserId(User), user.Id, message ?? "failed");
        if (message is null)
        {
            ErrorMessage = "That change couldn't be saved. Try again.";
            await LoadAsync();
            return Page();
        }
        if (redirectOnSuccess)
        {
            TempData["Message"] = message;
            return RedirectToPage();
        }
        Message = message;
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        Message ??= TempData["Message"] as string;
        var selfId = users.GetUserId(User);
        var admins = (await users.GetUsersInRoleAsync(Roles.Admin)).Select(u => u.Id).ToHashSet();
        var mustChange = (await users.GetUsersForClaimAsync(PasswordChange.RequiredClaim)).Select(u => u.Id).ToHashSet();
        var all = await users.Users.OrderBy(u => u.Email).ToListAsync();
        var now = DateTimeOffset.UtcNow;
        Accounts = all.Select(u => new Account(u.Id, u.Email ?? u.UserName ?? "(no email)", admins.Contains(u.Id),
            u.LockoutEnd == DateTimeOffset.MaxValue,
            u.LockoutEnd is { } end && end > now && end != DateTimeOffset.MaxValue,
            mustChange.Contains(u.Id), u.Id == selfId)).ToList();
    }
}
