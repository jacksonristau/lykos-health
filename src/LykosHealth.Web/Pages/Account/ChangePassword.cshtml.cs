using System.ComponentModel.DataAnnotations;
using LykosHealth.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace LykosHealth.Web.Pages.Account;

public class ChangePasswordModel(UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn) : PageModel
{
    public class InputModel
    {
        [Required(ErrorMessage = "Enter your current password.")]
        [DataType(DataType.Password)]
        public string? CurrentPassword { get; set; }

        [Required(ErrorMessage = "Enter a new password.")]
        [StringLength(128, MinimumLength = 12, ErrorMessage = "New password must be at least {2} characters.")]
        [DataType(DataType.Password)]
        public string? NewPassword { get; set; }

        [Required(ErrorMessage = "Confirm your new password.")]
        [Compare(nameof(NewPassword), ErrorMessage = "The new passwords don't match.")]
        [DataType(DataType.Password)]
        public string? ConfirmPassword { get; set; }
    }

    [BindProperty] public InputModel Input { get; set; } = new();
    public bool Required => PasswordChange.IsRequired(User);
    public bool Changed { get; private set; }
    public List<(string FieldId, string Message)> Errors { get; } = [];

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (ModelState.IsValid)
        {
            var user = await users.GetUserAsync(User);
            if (user is null) return Challenge();

            var result = await users.ChangePasswordAsync(user, Input.CurrentPassword!, Input.NewPassword!);
            if (result.Succeeded)
            {
                var claim = (await users.GetClaimsAsync(user)).FirstOrDefault(c => c.Type == PasswordChange.ClaimType);
                if (claim is not null) await users.RemoveClaimAsync(user, claim);
                await signIn.RefreshSignInAsync(user);
                Changed = true;
                Input = new();
                return Page();
            }
            foreach (var e in result.Errors)
                ModelState.AddModelError(e.Code.Contains("Mismatch") ? "Input.CurrentPassword" : "Input.NewPassword",
                    e.Code == "PasswordMismatch" ? "Your current password is incorrect." : e.Description);
        }

        foreach (var f in new[] { nameof(InputModel.CurrentPassword), nameof(InputModel.NewPassword), nameof(InputModel.ConfirmPassword) })
            if (ModelState.TryGetValue($"Input.{f}", out var e) && e.Errors.Count > 0)
                foreach (var err in e.Errors) Errors.Add(($"Input_{f}", err.ErrorMessage));
        Input = new();
        return Page();
    }
}
