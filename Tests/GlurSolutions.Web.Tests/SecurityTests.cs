using System.Net;
using GlurSolutions.Web.Pages.Admin;
using GlurSolutions.Web.Security;
using GlurSolutions.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GlurSolutions.Web.Tests;

/// <summary>Nothing private gets published, and the login limit holds (audit items M4, M5, M8, L5 and L9).</summary>
[Collection("app")]
public class SecurityTests(AdminApp app) : IAsyncLifetime
{
    public Task InitializeAsync() => app.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    // ---------- M4: confirming a warning only covers that text ----------

    private static (string, string)[] Highlight(string problem, string confirmed = "", string title = "Title", string milestone = "Text") =>
    [
        ("CheckedTexts", confirmed),
        ("Highlights.index", "0"), ("Highlights[0].Keep", "true"), ("Highlights[0].Area", "Design"), ("Highlights[0].Version", "1.0.0"),
        ("Highlights[0].Title", title), ("Highlights[0].Problem", problem), ("Highlights[0].Fix", "Fix"),
        ("Milestones.index", "0"), ("Milestones[0].Keep", "true"), ("Milestones[0].Date", "2026-01-01"), ("Milestones[0].Version", "1.0.0"),
        ("Milestones[0].Text", milestone)
    ];

    [Fact]
    public async Task Confirming_a_warning_does_not_cover_text_typed_afterwards()
    {
        const string email = "Mail someone@example.com";
        var url = $"/Admin/Highlights/{await app.ProjectIdAsync("one")}";
        var publish = url + "?handler=Publish";
        var browser = await app.SignInAsync();

        var page = await browser.SubmitAsync(url, publish, Highlight(email));
        Assert.Contains("contains an email address", page);
        var confirmed = AdminBrowser.Hidden(page, "CheckedTexts");
        Assert.NotEmpty(confirmed);

        // The same highlight with other sensitive text, and new sensitive text elsewhere
        page = await browser.PostAsync(page, publish, Highlight("password: hunter2222", confirmed));
        Assert.Contains("looks like a password or key", page);
        page = await browser.PostAsync(page, publish, Highlight(email, confirmed, milestone: "Call +64 21 123 4567"));
        Assert.Contains("contains a phone number", page);
        Assert.Contains("contains an email address", page);
        Assert.Equal(0, await app.UseDbAsync(db => db.ProjectHighlights.CountAsync()));

        // The exact text goes through, also when something harmless elsewhere was changed
        Assert.Contains("Published 1 highlight", await browser.PostAsync(page, publish, Highlight(email, confirmed, milestone: "Harmless")));
    }

    // ---------- M5 and L5: picture addresses ----------

    [Theory]
    [InlineData(null, true)]
    [InlineData("images/x.png", true)]
    [InlineData("/images/x.png", true)]
    [InlineData("https://a.blob.core.windows.net/pictures/x.webp", true)]
    [InlineData("https://example.com/x.png?width=300&design=2", true)]
    [InlineData("//other-site/x.png", false)]
    [InlineData("///other-site/x.png", false)]
    [InlineData("../x.png", false)]
    [InlineData("http://example.com/x.png", false)]
    [InlineData("https://a.blob.core.windows.net/pictures/x.webp?sv=2024&sig=abc%3D", false)]
    [InlineData("https://a.blob.core.windows.net/pictures/x.webp?SIG=abc", false)]
    public void Picture_addresses(string? address, bool accepted) =>
        Assert.Equal(accepted, AdminValidation.ImagePathProblem(address) is null);

    [Fact]
    public async Task An_access_key_is_refused_on_every_page_that_takes_a_picture()
    {
        const string address = "https://a.blob.core.windows.net/p/x.webp?sv=1&sig=secret";
        var row = new HighlightRow { ImagePath = "https://a.blob.core.windows.net/p/x.webp", ImageFullPath = address };
        Assert.Contains(HighlightRules.Check(row), p => p.Contains("access key"));

        var project = $"/Admin/Project/{await app.ProjectIdAsync("one")}";
        var show = new Data.Entities.Slideshow { ProjectId = await app.ProjectIdAsync("one"), Heading = "Show" };
        await app.UseDbAsync(db => { db.Add(show); return db.SaveChangesAsync(); });
        var slides = $"/Admin/Slides/{show.Id}";
        var browser = await app.SignInAsync();
        Assert.Contains("access key", await browser.SubmitAsync(project, project, ("Input.CoverImagePath", address)));
        Assert.Contains("access key", await browser.SubmitAsync(slides, slides, ("Rows.index", "0"), ("Rows[0].Id", "0"),
            ("Rows[0].StageLabel", "S"), ("Rows[0].Title", "T"), ("Rows[0].Caption", "C"), ("Rows[0].ImagePath", address)));
    }

    // ---------- M8: the login limit ----------

    [Fact]
    public async Task Many_logins_at_once_get_five_checks_and_lock_out_nobody_else()
    {
        await using var factory = app.With();       // a login limit of its own
        var attacker = app.Open(factory, "203.0.113.1");
        var page = await attacker.GetAsync("/Admin/Login");
        var answers = await Task.WhenAll(Enumerable.Range(0, 60).Select(_ => attacker.SendAsync(page, "/Admin/Login", AdminApp.Login("wrong"))));
        Assert.Equal(LoginThrottle.MaxAttempts, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
        Assert.Equal(60 - LoginThrottle.MaxAttempts, answers.Count(a => a.StatusCode == HttpStatusCode.TooManyRequests));

        // Locked out even with the right password; somebody else is not
        Assert.Equal(HttpStatusCode.TooManyRequests, (await attacker.SendAsync(page, "/Admin/Login", AdminApp.Login())).StatusCode);
        Assert.Contains("Sign out", await app.Open(factory, "203.0.113.2").SubmitAsync("/Admin/Login", "/Admin/Login", AdminApp.Login()));
    }

    [Fact]
    public void A_right_password_clears_the_count_and_failures_elsewhere_do_not_matter()
    {
        var throttle = new LoginThrottle();
        for (var i = 0; i < 200; i++) Assert.True(throttle.TryAttempt($"198.51.100.{i}", out _));
        for (var round = 0; round < 3; round++)
        {
            for (var i = 0; i < LoginThrottle.MaxAttempts; i++) Assert.True(throttle.TryAttempt("203.0.113.1", out _));
            throttle.Reset("203.0.113.1");      // the fifth one was right
        }
    }

    [Fact]
    public void Addresses_on_one_IPv6_network_count_as_one()
    {
        var throttle = new LoginThrottle();
        for (var i = 1; i <= LoginThrottle.MaxAttempts; i++) Assert.True(throttle.TryAttempt($"2001:db8:1:2::{i}", out _));
        Assert.False(throttle.TryAttempt("2001:db8:1:2:ffff::9", out var wait));
        Assert.True(wait > TimeSpan.FromMinutes(14));
        Assert.True(throttle.TryAttempt("2001:db8:1:3::1", out _));
    }

    // ---------- L9: in Development, only this computer ----------

    [Theory]
    [InlineData("127.0.0.1", null, HttpStatusCode.OK)]
    [InlineData("::1", "192.168.1.50", HttpStatusCode.OK)]
    [InlineData("192.168.1.50", null, HttpStatusCode.NotFound)]
    [InlineData("192.168.1.50", "127.0.0.1", HttpStatusCode.NotFound)]
    public async Task Another_computer_cannot_pretend_to_be_this_one(string connection, string? header, HttpStatusCode expected)
    {
        // Only the security part of the app, so that Development does not load the real user secrets
        var builder = WebApplication.CreateEmptyBuilder(new() { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddAdminSecurity(builder.Configuration);
        builder.Services.Configure<AdminOptions>(o => (o.Username, o.PasswordHash) = ("tester", "hash"));
        await using var small = builder.Build();
        small.Use((ctx, next) => { ctx.Connection.RemoteIpAddress = IPAddress.Parse(connection); return next(ctx); });
        small.UseProxyHeaders();
        small.UseRouting();
        small.UseAdminSecurity();
        small.MapGet("/Admin/Login", () => "ok");
        await small.StartAsync();

        var request = new HttpRequestMessage(HttpMethod.Get, "/Admin/Login");
        if (header is not null) request.Headers.Add("X-Forwarded-For", header);
        Assert.Equal(expected, (await small.GetTestClient().SendAsync(request)).StatusCode);
    }
}
