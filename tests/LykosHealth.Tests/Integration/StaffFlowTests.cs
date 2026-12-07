using System.Net;
using System.Text.RegularExpressions;
using LykosHealth.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace LykosHealth.Tests.Integration;

[Collection(AppCollection.Name)]
public partial class StaffFlowTests(AppFixture app)
{
    [GeneratedRegex(@"<p class=""tracking-id""><code>([^<]+)</code>")]
    private static partial Regex IssuedPassword();

    private async Task<HttpClient> NewStaffClientAsync(bool admin = false)
    {
        var adminClient = await app.AdminClientAsync();
        var email = $"staff-{Guid.NewGuid():N}@test.local";
        var token = await adminClient.GetTokenAsync("/Admin/Staff");
        var fields = new List<(string, string)> { ("Input.Email", email) };
        if (admin) fields.Add(("Input.MakeAdmin", "true"));
        var res = await adminClient.PostFormAsync("/Admin/Staff?handler=Create", token, fields.ToArray());
        var html = await res.Content.ReadAsStringAsync();
        var temp = WebUtility.HtmlDecode(IssuedPassword().Match(html).Groups[1].Value);
        Assert.False(string.IsNullOrEmpty(temp), "temporary password not shown");

        var client = app.CreateClient();
        await client.SignInAsync(email, temp, "staff-member-passphrase");
        return client;
    }

    private int ReportId(string trackingId) => app.WithDb(db => db.Reports.Single(r => r.TrackingId == trackingId).Id);

    [Theory]
    [InlineData("/Staff")]
    [InlineData("/Staff/Report/1")]
    [InlineData("/Admin/Staff")]
    public async Task ProtectedPages_RedirectAnonymousToLogin(string url)
    {
        var res = await app.CreateClient().GetAsync(url);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("https://localhost/Account/Login", res.Headers.Location!.ToString());
    }

    [Fact]
    public async Task SeededAdmin_MustChangeTemporaryPassword()
    {
        // AdminClientAsync performs the forced change on first use; afterwards the dashboard loads.
        var admin = await app.AdminClientAsync();
        var res = await admin.GetAsync("/Staff");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task NewStaff_CannotReachDashboardUntilPasswordChanged()
    {
        var adminClient = await app.AdminClientAsync();
        var email = $"pending-{Guid.NewGuid():N}@test.local";
        var token = await adminClient.GetTokenAsync("/Admin/Staff");
        var html = await (await adminClient.PostFormAsync("/Admin/Staff?handler=Create", token, ("Input.Email", email))).Content.ReadAsStringAsync();
        var temp = WebUtility.HtmlDecode(IssuedPassword().Match(html).Groups[1].Value);

        var client = app.CreateClient();
        var loginToken = await client.GetTokenAsync("/Account/Login");
        await client.PostFormAsync("/Account/Login", loginToken, ("Input.Email", email), ("Input.Password", temp));

        var res = await client.GetAsync("/Staff");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Contains("/Account/ChangePassword", res.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Staff_CannotAccessAdminPages()
    {
        var staff = await NewStaffClientAsync();
        var res = await staff.GetAsync("/Admin/Staff");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Contains("/Account/AccessDenied", res.Headers.Location!.ToString());
    }

    [Fact]
    public async Task WrongPassword_FiveTimes_LocksAccount()
    {
        var adminClient = await app.AdminClientAsync();
        var email = $"lock-{Guid.NewGuid():N}@test.local";
        var token = await adminClient.GetTokenAsync("/Admin/Staff");
        var html = await (await adminClient.PostFormAsync("/Admin/Staff?handler=Create", token, ("Input.Email", email))).Content.ReadAsStringAsync();
        var temp = WebUtility.HtmlDecode(IssuedPassword().Match(html).Groups[1].Value);

        var client = app.CreateClient();
        for (var i = 0; i < 5; i++)
        {
            var t = await client.GetTokenAsync("/Account/Login");
            await client.PostFormAsync("/Account/Login", t, ("Input.Email", email), ("Input.Password", "wrong-password-123"));
        }
        var t2 = await client.GetTokenAsync("/Account/Login");
        var res = await client.PostFormAsync("/Account/Login", t2, ("Input.Email", email), ("Input.Password", temp));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("Too many failed attempts", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnknownUser_GetsGenericError()
    {
        var client = app.CreateClient();
        var t = await client.GetTokenAsync("/Account/Login");
        var res = await client.PostFormAsync("/Account/Login", t, ("Input.Email", "nobody@test.local"), ("Input.Password", "whatever-password"));
        Assert.Contains("The email or password is incorrect.", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Dashboard_FiltersByCategoryAndStatus()
    {
        var resident = app.CreateClient();
        var housing = await PublicFlowTests.SubmitReportAsync(resident, "Mold throughout apartment walls", "UnsafeHousing");
        var food = await PublicFlowTests.SubmitReportAsync(resident, "Fridge not cold at corner store", "FoodSafety");

        var staff = await NewStaffClientAsync();
        var html = await staff.GetStringAsync("/Staff?Category=UnsafeHousing&Status=New");
        Assert.Contains(housing, html);
        Assert.DoesNotContain(food, html);

        var sorted = await staff.GetStringAsync("/Staff?Sort=Oldest");
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/Staff?Sort=Status")).StatusCode);
        Assert.Contains("<table", sorted);
    }

    [Fact]
    public async Task Staff_ChangesStatus_AndAddsNote()
    {
        var trackingId = await PublicFlowTests.SubmitReportAsync(app.CreateClient(), "Sewage smell from drain outside");
        var id = ReportId(trackingId);
        var staff = await NewStaffClientAsync();
        var url = $"/Staff/Report/{id}";

        // New -> Resolved is not allowed
        var token = await staff.GetTokenAsync(url);
        var version = app.WithDb(db => db.Reports.AsNoTracking().Single(r => r.Id == id).Version);
        var bad = await staff.PostFormAsync($"{url}?handler=Status", token, ("to", "Resolved"), ("version", version.ToString()));
        Assert.Contains("can&#x27;t be moved to Resolved", await bad.Content.ReadAsStringAsync());

        // New -> In review
        var ok = await staff.PostFormAsync($"{url}?handler=Status", token, ("to", "InReview"), ("version", version.ToString()));
        var page = await (await staff.FollowAsync(ok)).Content.ReadAsStringAsync();
        Assert.Contains("Status changed to In review", page);
        Assert.Equal(ReportStatus.InReview, app.WithDb(db => db.Reports.AsNoTracking().Single(r => r.Id == id).Status));

        // Stale version (the form loaded before the change) is rejected
        var stale = await staff.PostFormAsync($"{url}?handler=Status", token, ("to", "Resolved"), ("version", version.ToString()));
        Assert.Contains("Someone else updated this report", await stale.Content.ReadAsStringAsync());

        // Note
        var noteRes = await staff.PostFormAsync($"{url}?handler=Note", token, ("NoteBody", "Called the property manager."));
        var withNote = await (await staff.FollowAsync(noteRes)).Content.ReadAsStringAsync();
        Assert.Contains("Called the property manager.", withNote);
        Assert.Contains("Status changed from New to In review.", withNote); // audit note

        // Resident sees the new status, but not the notes
        var publicStatus = await app.CreateClient().GetStringAsync($"/Status?id={trackingId}");
        Assert.Contains("status--inreview", publicStatus);
        Assert.DoesNotContain("property manager", publicStatus);
    }

    [Fact]
    public async Task EmptyNote_IsRejected()
    {
        var trackingId = await PublicFlowTests.SubmitReportAsync(app.CreateClient());
        var url = $"/Staff/Report/{ReportId(trackingId)}";
        var staff = await NewStaffClientAsync();
        var token = await staff.GetTokenAsync(url);
        var res = await staff.PostFormAsync($"{url}?handler=Note", token, ("NoteBody", "   "));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("Enter a note.", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Admin_DisablesAccount_UserCanNoLongerSignIn()
    {
        var adminClient = await app.AdminClientAsync();
        var email = $"disable-{Guid.NewGuid():N}@test.local";
        var token = await adminClient.GetTokenAsync("/Admin/Staff");
        var html = await (await adminClient.PostFormAsync("/Admin/Staff?handler=Create", token, ("Input.Email", email))).Content.ReadAsStringAsync();
        var temp = WebUtility.HtmlDecode(IssuedPassword().Match(html).Groups[1].Value);
        var userId = app.WithDb(db => db.Users.Single(u => u.Email == email).Id);

        var res = await adminClient.PostFormAsync("/Admin/Staff?handler=Disable", token, ("userId", userId), ("disable", "true"));
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);

        var client = app.CreateClient();
        var t = await client.GetTokenAsync("/Account/Login");
        var login = await client.PostFormAsync("/Account/Login", t, ("Input.Email", email), ("Input.Password", temp));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode); // stays on login page
    }

    [Fact]
    public async Task Admin_CannotDemoteThemselves()
    {
        var adminClient = await app.AdminClientAsync();
        var token = await adminClient.GetTokenAsync("/Admin/Staff");
        var selfId = app.WithDb(db => db.Users.Single(u => u.Email == AppFixture.AdminEmail).Id);
        var res = await adminClient.PostFormAsync("/Admin/Staff?handler=Admin", token, ("userId", selfId), ("grant", "false"));
        Assert.Contains("You can&#x27;t change your own account here", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SignOut_EndsSession()
    {
        var staff = await NewStaffClientAsync();
        var token = await staff.GetTokenAsync("/Staff");
        var res = await staff.PostFormAsync("/Account/Logout", token);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await staff.GetAsync("/Staff")).StatusCode);
    }
}
