using System.ComponentModel.DataAnnotations;
using LykosHealth.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace LykosHealth.Web.Pages.Account;

[EnableRateLimiting("login")]
public class LoginModel(SignInManager<IdentityUser> signIn, ILogger<LoginModel> logger) : PageModel
{
    public class InputModel
    {
        [Required(ErrorMessage = "Enter your email address.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        public string? Email { get; set; }

        [Required(ErrorMessage = "Enter your password.")]
        [DataType(DataType.Password)]
        public string? Password { get; set; }
    }

    [BindProperty] public InputModel Input { get; set; } = new();
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public List<(string FieldId, string Message)> Errors { get; } = [];

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true) return LocalRedirect(SafeReturnUrl());
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            foreach (var f in new[] { nameof(InputModel.Email), nameof(InputModel.Password) })
                if (ModelState.TryGetValue($"Input.{f}", out var e) && e.Errors.Count > 0)
                    Errors.Add(($"Input_{f}", e.Errors[0].ErrorMessage));
            return Page();
        }

        var result = await signIn.PasswordSignInAsync(Input.Email!, Input.Password!, isPersistent: false, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            logger.LogInformation("Staff sign-in succeeded");
            var user = await signIn.UserManager.FindByEmailAsync(Input.Email!);
            var claims = user is null ? [] : await signIn.UserManager.GetClaimsAsync(user);
            if (claims.Any(c => c.Type == PasswordChange.ClaimType))
                return RedirectToPage("/Account/ChangePassword");
            return LocalRedirect(SafeReturnUrl());
        }

        // Same message for unknown user / wrong password / locked out, so accounts can't be enumerated.
        logger.LogWarning("Staff sign-in failed (locked out: {LockedOut})", result.IsLockedOut);
        Errors.Add(("Input_Email", result.IsLockedOut
            ? "Too many failed attempts. Try again in 15 minutes."
            : "The email or password is incorrect."));
        Input.Password = null;
        return Page();
    }

    private string SafeReturnUrl() =>
        !string.IsNullOrEmpty(ReturnUrl) && Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : "/Staff";
}
