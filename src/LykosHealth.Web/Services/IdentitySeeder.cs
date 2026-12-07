using LykosHealth.Web.Models;
using Microsoft.AspNetCore.Identity;

namespace LykosHealth.Web.Services;

/// <summary>
/// Ensures the Staff/Admin roles exist and, if no Admin exists yet, creates the initial admin
/// from configuration (Seed:AdminEmail / Seed:AdminPassword, stored in SSM in production).
/// The seeded admin must change the password at first sign-in.
/// </summary>
public class IdentitySeeder(RoleManager<IdentityRole> roles, UserManager<IdentityUser> users,
    IConfiguration config, ILogger<IdentitySeeder> logger)
{
    public async Task SeedAsync()
    {
        foreach (var role in Roles.All)
            if (!await roles.RoleExistsAsync(role))
                await roles.CreateAsync(new IdentityRole(role));

        if ((await users.GetUsersInRoleAsync(Roles.Admin)).Count > 0) return;

        var email = config["Seed:AdminEmail"];
        var password = config["Seed:AdminPassword"];
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
        {
            logger.LogWarning("No admin account exists and Seed:AdminEmail/Seed:AdminPassword are not configured");
            return;
        }

        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new IdentityUser { UserName = email, Email = email, EmailConfirmed = true };
            var result = await users.CreateAsync(user, password);
            if (!result.Succeeded)
            {
                logger.LogError("Failed to create seed admin: {Errors}", string.Join("; ", result.Errors.Select(e => e.Description)));
                return;
            }
            await users.AddClaimAsync(user, PasswordChange.RequiredClaim);
        }
        foreach (var role in Roles.All)
            if (!await users.IsInRoleAsync(user, role))
                await users.AddToRoleAsync(user, role);
        logger.LogInformation("Seeded initial admin account");
    }
}
