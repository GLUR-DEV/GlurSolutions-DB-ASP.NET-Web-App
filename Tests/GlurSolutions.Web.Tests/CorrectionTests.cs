using GlurSolutions.Web.Data;
using GlurSolutions.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace GlurSolutions.Web.Tests;

/// <summary>Messages, dates and lists that tell the truth (audit items L1, L4, L6 and L10).</summary>
[Collection("app")]
public class CorrectionTests(AdminApp app) : IAsyncLifetime
{
    public Task InitializeAsync() => app.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    // ---------- L1 ----------

    [Theory]
    [InlineData("true", "Created and published \"New\"")]
    [InlineData("false", "Created \"New\" as a draft")]
    public async Task A_new_project_says_whether_it_is_published(string published, string message)
    {
        var page = await (await app.SignInAsync()).SubmitAsync("/Admin/Project", "/Admin/Project",
            ("Input.Title", "New"), ("Input.Slug", "new"), ("Input.ShortDescription", "Short"), ("Input.IsPublished", published));
        Assert.Contains(message, page);
    }

    // ---------- L4 ----------

    private static readonly DateTime LongAgo = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private async Task<string[]> UpdatedByAsync(Func<AppDbContext, Task> change)
    {
        await app.UseDbAsync(db => db.Projects.ExecuteUpdateAsync(s => s.SetProperty(p => p.UpdatedUtc, LongAgo)));
        await app.UseDbAsync(async db => { await change(db); await db.SaveChangesAsync(); });
        return await app.UseDbAsync(db => db.Projects.Where(p => p.UpdatedUtc != LongAgo).OrderBy(p => p.Slug).Select(p => p.Slug).ToArrayAsync());
    }

    [Fact]
    public async Task Anything_on_a_project_page_updates_that_project_only()
    {
        var id = await app.ProjectIdAsync("one");
        var show = new Slideshow { ProjectId = id, Heading = "Show" };
        var skill = new Technology { Key = "k", Label = "K" };
        await app.UseDbAsync(db => { db.Add(skill); return db.SaveChangesAsync(); });

        Assert.Equal(["one"], await UpdatedByAsync(async db => (await db.ProjectNotes.FirstAsync(n => n.ProjectId == id)).Body = "Changed"));
        Assert.Equal(["one"], await UpdatedByAsync(async db => db.Remove(await db.ProjectNotes.FirstAsync(n => n.ProjectId == id))));
        Assert.Equal(["one"], await UpdatedByAsync(db => { db.Add(show); return Task.CompletedTask; }));
        Assert.Equal(["one"], await UpdatedByAsync(db => { db.Add(new Slide { SlideshowId = show.Id, StageLabel = "S", Title = "T", Caption = "C" }); return Task.CompletedTask; }));
        Assert.Equal(["one"], await UpdatedByAsync(async db => (await db.Slides.SingleAsync()).Title = "Changed"));
        Assert.Equal(["one"], await UpdatedByAsync(async db => db.Remove(await db.Slides.SingleAsync())));
        Assert.Equal(["one"], await UpdatedByAsync(db => { db.Add(new ProjectTechnology { ProjectId = id, TechnologyId = skill.Id }); return Task.CompletedTask; }));
        Assert.Equal(["one"], await UpdatedByAsync(db => { db.Add(new ProjectMilestone { ProjectId = id, Version = "1.0.0", Text = "T" }); return Task.CompletedTask; }));

        // Not on the page: a draft, and a skill's own name
        Assert.Empty(await UpdatedByAsync(db => { db.Add(new HighlightDraft { ProjectId = id, ContentJson = "{}" }); return Task.CompletedTask; }));
        Assert.Empty(await UpdatedByAsync(async db => (await db.Technologies.SingleAsync()).Label = "Changed"));

        // Deleting a project together with rows of it that are loaded
        Assert.Empty(await UpdatedByAsync(async db => db.Remove(await db.Projects.Include(p => p.Slideshows).SingleAsync(p => p.Id == id))));
    }

    // ---------- L6 ----------

    [Fact]
    public async Task Waiting_drafts_are_still_listed_after_an_error()
    {
        var url = $"/Admin/Highlights/{await app.ProjectIdAsync("one")}";
        await app.UseDbAsync(db => db.Projects.ExecuteUpdateAsync(s => s.SetProperty(p => p.Repository, "o/n")));
        app.Storage.Blobs["highlight-drafts/o/n/waiting.json"] = "{}";

        var page = await (await app.SignInAsync()).SubmitAsync(url, url + "?handler=Publish");
        Assert.Contains("Nothing was published.", page);
        Assert.Contains("o/n/waiting.json", page);
        Assert.DoesNotContain("No new drafts", page);
    }

    // ---------- L10 ----------

    private const string StillPublic = "still public";
    private static string Picture(string name) => $"https://a.blob.core.windows.net/p/highlights/{name}.webp";

    private static (string, string)[] Highlight(string picture) =>
    [
        ("Highlights.index", "0"), ("Highlights[0].Keep", "true"), ("Highlights[0].Area", "Design"), ("Highlights[0].Version", "1.0.0"),
        ("Highlights[0].Title", "Title"), ("Highlights[0].Problem", "Problem"), ("Highlights[0].Fix", "Fix"),
        ("Highlights[0].ImagePath", Picture(picture)), ("Highlights[0].ImageFullPath", Picture(picture + "-full")), ("Highlights[0].ImageAlt", "Alt")
    ];

    private static string Message(string page)
    {
        var start = page.IndexOf("Nothing here uses these pictures", StringComparison.Ordinal);
        return start < 0 ? "" : page[start..page.IndexOf("</div>", start, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task Pictures_left_behind_are_listed()
    {
        var id = await app.ProjectIdAsync("one");
        var url = $"/Admin/Highlights/{id}";
        var browser = await app.SignInAsync();

        var page = await browser.SubmitAsync(url, url + "?handler=Publish", Highlight("first"));
        Assert.Contains("Published 1 highlight", page);
        Assert.DoesNotContain(StillPublic, page);

        // Replaced by another picture
        var message = Message(await browser.SubmitAsync(url, url + "?handler=Publish", Highlight("second")));
        Assert.Contains(Picture("first"), message);
        Assert.Contains(Picture("first-full"), message);
        Assert.DoesNotContain("second", message);

        // Discarded, while the approved highlight still uses the other one
        await browser.SubmitAsync(url, url + "?handler=SaveDraft", Highlight("third"));
        message = Message(await browser.SubmitAsync(url, url + "?handler=Discard"));
        Assert.Contains(Picture("third"), message);
        Assert.DoesNotContain("second", message);

        // Removed, except for the one that is also the other project's card picture
        await app.UseDbAsync(db => db.Projects.Where(p => p.Slug == "two").ExecuteUpdateAsync(s => s.SetProperty(p => p.CoverImagePath, Picture("second"))));
        page = await browser.SubmitAsync(url, url + "?handler=Remove");
        Assert.Contains("Removed the highlights", page);
        Assert.Contains(Picture("second-full"), Message(page));
        Assert.DoesNotContain(Picture("second") + "\n", Message(page) + "\n");
    }

    [Fact]
    public async Task Deleting_a_project_lists_its_pictures()
    {
        var id = await app.ProjectIdAsync("one");
        var url = $"/Admin/Highlights/{id}";
        var browser = await app.SignInAsync();
        await browser.SubmitAsync(url, url + "?handler=Publish", Highlight("live"));
        await browser.SubmitAsync(url, url + "?handler=SaveDraft", Highlight("draft"));
        var message = Message(await browser.SubmitAsync("/Admin", $"/Admin?handler=Delete&id={id}"));
        Assert.Contains(Picture("live"), message);
        Assert.Contains(Picture("draft-full"), message);
    }

    [Fact]
    public async Task A_long_list_of_pictures_is_cut_short_and_fits_in_the_cookie()
    {
        var id = await app.ProjectIdAsync("one");
        var padding = new string('x', 150);
        await app.UseDbAsync(db =>
        {
            db.Add(new Slideshow { ProjectId = id, Heading = "Show", Slides = Enumerable.Range(10, 25)
                .Select(i => new Slide { StageLabel = "S", Title = "T", Caption = "C", ImagePath = Picture(i + padding) }).ToList() });
            return db.SaveChangesAsync();
        });
        var message = Message(await (await app.SignInAsync()).SubmitAsync("/Admin", $"/Admin?handler=Delete&id={id}"));
        Assert.Contains(Picture(10 + padding), message);
        Assert.Contains("(and 5 more)", message);
    }
}
