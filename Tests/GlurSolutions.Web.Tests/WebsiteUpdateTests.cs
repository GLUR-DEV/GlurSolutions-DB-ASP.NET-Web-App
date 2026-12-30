using System.Net;
using GlurSolutions.Web.Data.Entities;
using GlurSolutions.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace GlurSolutions.Web.Tests;

/// <summary>Keeping the live website in step with the database (audit items H1, H2, M1 and L8).</summary>
[Collection("app")]
public class WebsiteUpdateTests(AdminApp app) : IAsyncLifetime
{
    private const string OutOfDate = "does not show your latest saved changes";

    public Task InitializeAsync() => app.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<SnapshotOutcome> RefreshAsync()
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SnapshotService>().RefreshAsync();
    }

    private async Task<string> SaveNoteAsync(AdminBrowser browser, string body)
    {
        var projectId = await app.ProjectIdAsync("one");
        var noteId = await app.UseDbAsync(db => db.ProjectNotes.Where(n => n.ProjectId == projectId).Select(n => n.Id).SingleAsync());
        var page = $"/Admin/Notes/{projectId}";
        return await browser.SubmitAsync(page, page, ("Rows.index", "0"), ("Rows[0].Id", $"{noteId}"),
            ("Rows[0].Kind", "Feedback"), ("Rows[0].Heading", "Heading"), ("Rows[0].Body", body));
    }

    // ---------- H1: a local copy cannot change the live website ----------

    [Theory]
    [InlineData("Development", null, false)]
    [InlineData("Development", "true", true)]
    [InlineData("Production", null, true)]
    [InlineData("Production", "false", false)]
    public void Updates_are_off_in_development_unless_switched_on(string environment, string? setting, bool expected)
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection([new("Snapshot:Enabled", setting)]).Build();
        Assert.Equal(expected, new SnapshotService(null!, null!, cfg, new Env(environment), null!).IsEnabled);
    }

    [Fact]
    public async Task When_off_a_save_never_touches_storage()
    {
        await using var off = app.With(("Snapshot:Enabled", "false"));
        var page = await SaveNoteAsync(await app.SignInAsync(off), "Changed");

        Assert.Contains("Saved notes: 1 updated.", page);
        Assert.Contains("Website updates are off in this copy", page);
        Assert.DoesNotContain(OutOfDate, page);

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://localhost/internal/snapshot") { Headers = { { "X-Snapshot-Key", AdminApp.SnapshotKey } } };
        Assert.Equal(HttpStatusCode.Conflict, (await off.CreateClient().SendAsync(request)).StatusCode);
        Assert.Empty(app.Storage.Requests);
    }

    [Fact]
    public async Task The_container_can_be_changed()
    {
        await using var other = app.With(("Snapshot:Container", "snapshots-dev"));
        await SaveNoteAsync(await app.SignInAsync(other), "Changed");

        Assert.Contains("snapshots-dev/projects.json", app.Storage.Blobs.Keys);
        Assert.DoesNotContain(app.Storage.Blobs.Keys, k => k.StartsWith("snapshots/"));
    }

    [Fact]
    public async Task Files_of_projects_that_are_gone_are_deleted()
    {
        app.Storage.Blobs["snapshots/project-gone.json"] = "{}";
        Assert.Equal(SnapshotOutcome.Updated, await RefreshAsync());
        Assert.Equal(["snapshots/project-one.json", "snapshots/project-two.json", "snapshots/projects.json", "snapshots/technologies.json"], app.Storage.Blobs.Keys.Order());
    }

    [Fact]
    public async Task With_nothing_published_only_known_projects_are_deleted()
    {
        await app.UseDbAsync(db => db.Projects.ExecuteUpdateAsync(set => set.SetProperty(p => p.IsPublished, false)));
        app.Storage.Blobs["snapshots/project-one.json"] = "{}";
        app.Storage.Blobs["snapshots/project-unknown.json"] = "{}";

        Assert.Equal(SnapshotOutcome.UpdatedWithLeftovers, await RefreshAsync());
        Assert.DoesNotContain("snapshots/project-one.json", app.Storage.Blobs.Keys);
        Assert.Contains("snapshots/project-unknown.json", app.Storage.Blobs.Keys);
    }

    // ---------- H2: a failed update is remembered ----------

    [Fact]
    public async Task A_failed_update_is_retried_by_saving_again()
    {
        var browser = await app.SignInAsync();
        app.Storage.Failing = true;
        var failed = await SaveNoteAsync(browser, "Edited");
        Assert.Contains("Saved, but the website could not be updated.", failed);
        Assert.Contains(OutOfDate, failed);
        Assert.NotNull(await app.PendingAsync());

        app.Storage.Failing = false;
        var again = await SaveNoteAsync(browser, "Edited");
        Assert.Contains("No changes to save. The website was out of date and has been updated.", again);
        Assert.DoesNotContain(OutOfDate, again);
        Assert.Contains("Edited", app.Storage.Blobs["snapshots/project-one.json"]);
        Assert.Null(await app.PendingAsync());
    }

    [Fact]
    public async Task The_banner_button_updates_the_website_and_returns_to_the_page()
    {
        var browser = await app.SignInAsync();
        app.Storage.Failing = true;
        await SaveNoteAsync(browser, "Edited");
        var stillFailing = await browser.SubmitAsync("/Admin/Technologies", "/Admin/UpdateWebsite", ("returnUrl", "/Admin/Technologies"));
        Assert.Contains("The website could not be updated. Try again", stillFailing);
        Assert.Contains(OutOfDate, stillFailing);

        app.Storage.Failing = false;
        var page = await browser.SubmitAsync("/Admin/Technologies", "/Admin/UpdateWebsite", ("returnUrl", "/Admin/Technologies"));
        Assert.Contains("<h1>Skills</h1>", page);
        Assert.Contains("The website is up to date.", page);
        Assert.DoesNotContain(OutOfDate, page);
    }

    [Fact]
    public async Task The_button_never_leads_to_another_site()
    {
        var page = await (await app.SignInAsync()).SubmitAsync("/Admin", "/Admin/UpdateWebsite", ("returnUrl", "https://example.com/Admin"));
        Assert.Contains("<h1>Projects</h1>", page);
    }

    [Fact]
    public async Task A_change_saved_during_an_update_stays_pending()
    {
        await app.UseDbAsync(async db => { (await db.Projects.FirstAsync()).Title = "First change"; await db.SaveChangesAsync(); });
        app.Storage.OnUpload = async name =>
        {
            if (name.EndsWith("/projects.json"))
                await app.UseDbAsync(async db => { (await db.Projects.FirstAsync()).Title = "Second change"; await db.SaveChangesAsync(); });
        };
        await RefreshAsync();
        Assert.NotNull(await app.PendingAsync());
    }

    [Fact]
    public async Task A_highlight_draft_does_not_count_as_a_website_change()
    {
        var id = await app.ProjectIdAsync("one");
        await app.UseDbAsync(db => { db.HighlightDrafts.Add(new HighlightDraft { ProjectId = id, ContentJson = "{}" }); return db.SaveChangesAsync(); });
        Assert.Null(await app.PendingAsync());
    }

    // ---------- M1: one message does not replace another ----------

    [Fact]
    public async Task Publishing_while_storage_is_down_shows_both_problems()
    {
        var id = await app.ProjectIdAsync("one");
        await app.UseDbAsync(db => { db.HighlightDrafts.Add(new HighlightDraft { ProjectId = id, BlobName = "o/n/d.json", ContentJson = "{}" }); return db.SaveChangesAsync(); });
        var browser = await app.SignInAsync();
        app.Storage.Failing = true;

        var page = await browser.SubmitAsync($"/Admin/Highlights/{id}", $"/Admin/Highlights/{id}?handler=Publish",
            ("Highlights.index", "0"), ("Highlights[0].Keep", "true"), ("Highlights[0].Area", "Design"), ("Highlights[0].Version", "1.0.0"),
            ("Highlights[0].Title", "Title"), ("Highlights[0].Problem", "Problem"), ("Highlights[0].Fix", "Fix"));

        Assert.Contains("Published 1 highlight", page);
        Assert.Contains("Saved, but the website could not be updated.", page);
        Assert.Contains("the draft's file could not be deleted from Azure", page);
    }

    // ---------- L8: order ----------

    [Fact]
    public async Task The_list_is_uploaded_after_the_project_files()
    {
        await RefreshAsync();
        Assert.Equal(["PUT snapshots/technologies.json", "PUT snapshots/project-one.json", "PUT snapshots/project-two.json", "PUT snapshots/projects.json"],
            app.Storage.Requests.Where(r => r.StartsWith("PUT")));
    }

    [Fact]
    public async Task Two_updates_never_overlap()
    {
        app.Storage.OnUpload = _ => Task.Delay(30);
        await Task.WhenAll(RefreshAsync(), RefreshAsync());

        var requests = app.Storage.Requests.ToList();
        Assert.Equal(10, requests.Count);     // four uploads and a listing, twice
        Assert.Equal(requests.Take(5), requests.Skip(5));
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
