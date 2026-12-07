using System.Net;
using System.Text.RegularExpressions;
using LykosHealth.Web.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace LykosHealth.Tests.Integration;

/// <summary>
/// Starts a throwaway PostgreSQL container, applies the real EF Core migrations, and hosts the app
/// in-memory with WebApplicationFactory. Shared by all integration tests (one container per run).
/// </summary>
public sealed class AppFixture : IAsyncLifetime
{
    public const string AdminEmail = "admin@test.local";
    public const string AdminSeedPassword = "seed-password-for-tests";

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .WithDatabase("lykos_test")
        .Build();

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        var cs = _db.GetConnectionString();

        await using (var ctx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs).Options))
            await ctx.Database.MigrateAsync();

        // Program reads these while building the host, so set them as environment variables.
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", cs);
        Environment.SetEnvironmentVariable("Seed__AdminEmail", AdminEmail);
        Environment.SetEnvironmentVariable("Seed__AdminPassword", AdminSeedPassword);
        Environment.SetEnvironmentVariable("RateLimits__PublicPerMinute", "10000");
        Environment.SetEnvironmentVariable("RateLimits__LoginPerMinute", "10000");

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Testing"));
        _ = Factory.Server; // start host (runs the seeder)
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _db.DisposeAsync();
    }

    public HttpClient CreateClient() => Factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"), // auth cookies are Secure-only outside Development
        AllowAutoRedirect = false,
        HandleCookies = true,
    });

    public const string AdminPassword = "admin-chosen-passphrase";
    private readonly SemaphoreSlim _adminLock = new(1, 1);
    private bool _adminPasswordChanged;

    /// <summary>A client signed in as the seeded admin (changes the temporary password on first use).</summary>
    public async Task<HttpClient> AdminClientAsync()
    {
        var client = CreateClient();
        await _adminLock.WaitAsync();
        try
        {
            if (_adminPasswordChanged) await client.SignInAsync(AdminEmail, AdminPassword);
            else
            {
                await client.SignInAsync(AdminEmail, AdminSeedPassword, AdminPassword);
                _adminPasswordChanged = true;
            }
        }
        finally { _adminLock.Release(); }
        return client;
    }

    public T WithDb<T>(Func<AppDbContext, T> f)
    {
        using var scope = Factory.Services.CreateScope();
        return f(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}

[CollectionDefinition(Name)]
public class AppCollection : ICollectionFixture<AppFixture>
{
    public const string Name = "app";
}

public static partial class Html
{
    [GeneratedRegex("<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    public static async Task<string> GetTokenAsync(this HttpClient client, string url)
    {
        var res = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var m = TokenRegex().Match(await res.Content.ReadAsStringAsync());
        Assert.True(m.Success, $"No antiforgery token on {url}");
        return WebUtility.HtmlDecode(m.Groups[1].Value);
    }

    public static async Task<HttpResponseMessage> PostFormAsync(this HttpClient client, string url, string token,
        params (string Key, string Value)[] fields)
    {
        var form = fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value))
            .Append(new("__RequestVerificationToken", token));
        return await client.PostAsync(url, new FormUrlEncodedContent(form));
    }

    public static async Task<HttpResponseMessage> FollowAsync(this HttpClient client, HttpResponseMessage res)
    {
        Assert.True((int)res.StatusCode is >= 300 and < 400, $"Expected redirect, got {(int)res.StatusCode}");
        return await client.GetAsync(res.Headers.Location);
    }

    /// <summary>Signs in; if the account has a temporary password, changes it to newPassword.</summary>
    public static async Task SignInAsync(this HttpClient client, string email, string password, string? newPassword = null)
    {
        var token = await client.GetTokenAsync("/Account/Login");
        var res = await client.PostFormAsync("/Account/Login", token, ("Input.Email", email), ("Input.Password", password));
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        if (res.Headers.Location!.OriginalString.Contains("ChangePassword"))
        {
            Assert.NotNull(newPassword);
            token = await client.GetTokenAsync("/Account/ChangePassword");
            var cp = await client.PostFormAsync("/Account/ChangePassword", token,
                ("Input.CurrentPassword", password), ("Input.NewPassword", newPassword!), ("Input.ConfirmPassword", newPassword!));
            Assert.Contains("Your password has been changed", await cp.Content.ReadAsStringAsync());
        }
    }
}
