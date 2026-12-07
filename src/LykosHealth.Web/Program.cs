using System.Threading.RateLimiting;
using Amazon.S3;
using LykosHealth.Web.Data;
using LykosHealth.Web.Models;
using LykosHealth.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// In AWS, configuration (connection string, bucket name, seed admin) comes from SSM Parameter Store.
// Parameters under /lykos/prod/ map to config keys, e.g. /lykos/prod/ConnectionStrings/Default.
var ssmPath = builder.Configuration["Ssm:Path"];
if (!string.IsNullOrEmpty(ssmPath))
{
    builder.Configuration.AddSystemsManager(ssmPath, reloadAfter: TimeSpan.FromMinutes(10));
}

builder.Services.AddRazorPages(o =>
{
    o.Conventions.AuthorizeFolder("/Staff", Policies.StaffArea);
    o.Conventions.AuthorizeFolder("/Admin", Policies.AdminArea);
    o.Conventions.AuthorizePage("/Account/ChangePassword");
}).AddMvcOptions(o => o.Filters.Add<RequirePasswordChangeFilter>());

// Persist Data Protection keys (antiforgery + auth cookies) so restarts don't sign people out.
var keyPath = builder.Configuration["DataProtection:KeyPath"];
if (!string.IsNullOrEmpty(keyPath))
{
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(keyPath))
        .SetApplicationName("LykosHealth");
}

// If no connection string is configured (e.g. the EF migrations bundle, which passes --connection),
// register Npgsql without one; EF will fail loudly at first use if it is still missing.
var connectionString = builder.Configuration.GetConnectionString("Default");
builder.Services.AddDbContext<AppDbContext>(o =>
{
    if (string.IsNullOrEmpty(connectionString)) o.UseNpgsql();
    else o.UseNpgsql(connectionString);
});

// ---- Identity: hashed + salted passwords (PBKDF2), lockout, role-based authorization ----
builder.Services.AddIdentity<IdentityUser, IdentityRole>(o =>
    {
        o.Password.RequiredLength = 12;
        o.Password.RequireNonAlphanumeric = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireDigit = false;
        o.Password.RequiredUniqueChars = 4;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        o.Lockout.AllowedForNewUsers = true;
        o.User.RequireUniqueEmail = true;
        o.SignIn.RequireConfirmedAccount = false;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "lykos.auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
    o.LoginPath = "/Account/Login";
    o.LogoutPath = "/Account/Logout";
    o.AccessDeniedPath = "/Account/AccessDenied";
});
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(5));

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.StaffArea, p => p.RequireRole(Roles.Staff, Roles.Admin))
    .AddPolicy(Policies.AdminArea, p => p.RequireRole(Roles.Admin));

builder.Services.AddScoped<IdentitySeeder>();

// ---- S3 photos ----
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection("Storage"));
if (!string.IsNullOrEmpty(builder.Configuration["Storage:BucketName"]))
{
    // Credentials come from the EC2 instance role (IMDSv2); no keys are stored anywhere.
    builder.Services.AddAWSService<IAmazonS3>();
    builder.Services.AddSingleton<IPhotoUploadService, PhotoUploadService>();
}
else
{
    builder.Services.AddSingleton<IPhotoUploadService, DisabledPhotoUploadService>();
}

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // Nginx runs on the same host and proxies to Kestrel on loopback.
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

// ---- Rate limiting (per client IP) ----
var publicPermits = builder.Configuration.GetValue("RateLimits:PublicPerMinute", 20);
var loginPermits = builder.Configuration.GetValue("RateLimits:LoginPerMinute", 5);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("public-submit", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = publicPermits, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = loginPermits, Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(180));
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/StatusCode/{0}");

var bucket = app.Configuration["Storage:BucketName"];
var region = app.Configuration["AWS:Region"] ?? Environment.GetEnvironmentVariable("AWS_REGION") ?? "us-east-2";
var s3Origins = string.IsNullOrEmpty(bucket) ? "" : $" https://{bucket}.s3.{region}.amazonaws.com https://{bucket}.s3.amazonaws.com";
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["Referrer-Policy"] = "no-referrer";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    h["Content-Security-Policy"] =
        $"default-src 'self'; img-src 'self' data: blob:{s3Origins}; connect-src 'self'{s3Origins}; " +
        "style-src 'self'; script-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    if (ctx.Request.Path.StartsWithSegments("/Staff") || ctx.Request.Path.StartsWithSegments("/Admin") ||
        ctx.Request.Path.StartsWithSegments("/Account"))
    {
        h.CacheControl = "no-store";
    }
    await next();
});

app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/healthz");
app.MapRazorPages();

if (!app.Configuration.GetValue("Seed:Skip", false))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync();
}

app.Run();

public partial class Program;
