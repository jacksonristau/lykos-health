using System.Net;
using LykosHealth.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace LykosHealth.Tests.Integration;

[Collection(AppCollection.Name)]
public class PublicFlowTests(AppFixture app)
{
    internal static async Task<string> SubmitReportAsync(HttpClient client, string description = "Rodent droppings near food prep area",
        string category = "FoodSafety", string? email = null)
    {
        var token = await client.GetTokenAsync("/Report/Submit");
        var fields = new List<(string, string)>
        {
            ("Input.Category", category), ("Input.Description", description), ("Input.LocationText", "42 Test Ave"),
            ("Input.ObservedDate", DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd")),
        };
        if (email is not null) fields.Add(("Input.ContactEmail", email));
        var res = await client.PostFormAsync("/Report/Submit", token, fields.ToArray());
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var location = res.Headers.Location!.OriginalString;
        Assert.Contains("/Report/Confirmation?id=LH-", location);
        return location[(location.IndexOf("id=", StringComparison.Ordinal) + 3)..];
    }

    [Fact]
    public async Task Submit_ThenConfirmation_ThenStatusLookup()
    {
        var client = app.CreateClient();
        var id = await SubmitReportAsync(client, email: "resident@example.com");

        var confirm = await client.GetStringAsync($"/Report/Confirmation?id={id}");
        Assert.Contains(id, confirm);

        var status = await client.GetStringAsync($"/Status?id={id.ToLowerInvariant()}");
        Assert.Contains("status--new", status);
        Assert.Contains("Food safety", status);
        // Lookup must not leak private details.
        Assert.DoesNotContain("resident@example.com", status);
        Assert.DoesNotContain("Rodent droppings", status);

        var saved = app.WithDb(db => db.Reports.AsNoTracking().Single(r => r.TrackingId == id));
        Assert.Equal(ReportStatus.New, saved.Status);
        Assert.Equal("resident@example.com", saved.ContactEmail);
    }

    [Fact]
    public async Task InvalidSubmission_ShowsErrorSummaryLinkedToFields()
    {
        var client = app.CreateClient();
        var token = await client.GetTokenAsync("/Report/Submit");
        var res = await client.PostFormAsync("/Report/Submit", token, ("Input.Description", "short"));
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("class=\"error-summary\"", html);
        Assert.Contains("href=\"#category-0\"", html);
        Assert.Contains("aria-describedby=\"description-hint Description-error\"", html);
        Assert.Contains("aria-invalid=\"true\"", html);
        Assert.StartsWith("Error:", System.Text.RegularExpressions.Regex.Match(html, "<title>([^<]*)").Groups[1].Value);
    }

    [Fact]
    public async Task Submit_WithoutAntiforgeryToken_IsRejected()
    {
        var client = app.CreateClient();
        var res = await client.PostAsync("/Report/Submit", new FormUrlEncodedContent([new("Input.Category", "Sanitation")]));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Submit_WithForeignPhotoKey_IsRejected()
    {
        var client = app.CreateClient();
        var token = await client.GetTokenAsync("/Report/Submit");
        var res = await client.PostFormAsync("/Report/Submit", token,
            ("Input.Category", "Sanitation"), ("Input.Description", "Overflowing bins all week"),
            ("Input.LocationText", "1 Main St"), ("Input.ObservedDate", DateTime.UtcNow.ToString("yyyy-MM-dd")),
            ("Input.PhotoKey", "sanitized/00000000-0000-0000-0000-000000000000.jpg"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("The photo upload was not recognized", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnknownTrackingId_ShowsNotFoundMessage()
    {
        var html = await app.CreateClient().GetStringAsync("/Status?id=LH-ZZZZZZZZ");
        Assert.Contains("couldn&#x27;t find a report", html);
    }

    [Fact]
    public async Task SecurityHeaders_ArePresent()
    {
        var res = await app.CreateClient().GetAsync("/");
        Assert.Contains("frame-ancestors 'none'", res.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
    }
}
