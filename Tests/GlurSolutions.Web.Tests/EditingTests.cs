using GlurSolutions.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace GlurSolutions.Web.Tests;

/// <summary>Edits that must not be lost, reversed or crash (audit items M2, M6, M7 and L7).</summary>
[Collection("app")]
public class EditingTests(AdminApp app) : IAsyncLifetime
{
    public Task InitializeAsync() => app.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    // ---------- M2: an old tab cannot replace a newer draft ----------

    private static (string, string)[] Highlight(string title) =>
    [
        ("Highlights.index", "0"), ("Highlights[0].Keep", "true"), ("Highlights[0].Area", "Design"), ("Highlights[0].Version", "1.0.0"),
        ("Highlights[0].Title", title), ("Highlights[0].Problem", "Problem"), ("Highlights[0].Fix", "Fix")
    ];

    private Task<string?> DraftAsync(int projectId) =>
        app.UseDbAsync(db => db.HighlightDrafts.Where(d => d.ProjectId == projectId).Select(d => d.ContentJson).SingleOrDefaultAsync());

    [Theory]
    [InlineData("SaveDraft")]
    [InlineData("Publish")]
    public async Task An_old_tab_saves_nothing_and_keeps_its_text(string action)
    {
        var id = await app.ProjectIdAsync("one");
        var browser = await app.SignInAsync();
        var oldTab = await browser.GetAsync($"/Admin/Highlights/{id}");
        await app.UseDbAsync(db => { db.HighlightDrafts.Add(new HighlightDraft { ProjectId = id, BlobName = "o/n/d.json", ContentJson = "{\"Mode\":\"newer\"}" }); return db.SaveChangesAsync(); });
        app.Storage.Blobs["highlight-drafts/o/n/d.json"] = "{}";

        var page = await browser.PostAsync(oldTab, $"/Admin/Highlights/{id}?handler={action}", Highlight("Typed in the old tab"));
        Assert.Contains("Nothing was saved.", page);
        Assert.Contains("Typed in the old tab", page);
        Assert.Contains("data-unsaved=\"true\"", page);

        // Trying again from that page must not get through either
        Assert.Contains("Nothing was saved.", await browser.PostAsync(page, $"/Admin/Highlights/{id}?handler={action}", Highlight("Again")));
        Assert.Contains("newer", await DraftAsync(id));
        Assert.Contains("highlight-drafts/o/n/d.json", app.Storage.Blobs.Keys);
        Assert.Equal(0, await app.UseDbAsync(db => db.ProjectHighlights.CountAsync()));
    }

    [Fact]
    public async Task An_old_tab_cannot_discard_a_newer_draft_or_undo_a_publish()
    {
        var id = await app.ProjectIdAsync("one");
        var url = $"/Admin/Highlights/{id}";
        var browser = await app.SignInAsync();
        await browser.SubmitAsync(url, url + "?handler=SaveDraft", Highlight("First"));
        var oldTab = await browser.GetAsync(url);
        await browser.SubmitAsync(url, url + "?handler=SaveDraft", Highlight("Second"));

        Assert.Contains("Nothing was discarded", await browser.PostAsync(oldTab, url + "?handler=Discard"));
        Assert.Contains("Second", await DraftAsync(id));

        Assert.Contains("Published 1 highlight", await browser.SubmitAsync(url, url + "?handler=Publish", Highlight("Live")));
        Assert.Contains("Nothing was saved.", await browser.PostAsync(oldTab, url + "?handler=Publish", Highlight("Old")));
        Assert.Equal("Live", await app.UseDbAsync(db => db.ProjectHighlights.Select(h => h.Title).SingleAsync()));

        Assert.Contains("Published 1 highlight", await browser.SubmitAsync(url, url + "?handler=Publish", Highlight("Newest")));
    }

    // ---------- M6: skills can trade keys ----------

    [Fact]
    public async Task Skill_keys_can_be_swapped_and_passed_on()
    {
        await app.UseDbAsync(db =>
        {
            db.Technologies.AddRange(new[] { "a", "b", "c", "d" }.Select((k, i) => new Technology { Key = k, Label = k.ToUpper(), SortOrder = i + 1 }));
            return db.SaveChangesAsync();
        });
        var skills = await app.UseDbAsync(db => db.Technologies.AsNoTracking().OrderBy(t => t.SortOrder).ToListAsync());
        // A and B swap, C takes D's key, D gets a new one, and a new skill takes the key C had
        string[] keys = ["b", "a", "d", "e"];
        var fields = skills.SelectMany((s, i) => new[] { ("Rows.index", $"{i}"), ($"Rows[{i}].Id", $"{s.Id}"), ($"Rows[{i}].Key", keys[i]), ($"Rows[{i}].Label", s.Label) })
            .Concat([("Rows.index", "9"), ("Rows[9].Id", "0"), ("Rows[9].Key", "c"), ("Rows[9].Label", "New")]).ToArray();

        var page = await (await app.SignInAsync()).SubmitAsync("/Admin/Technologies", "/Admin/Technologies", fields);
        Assert.Contains("Saved skills: 4 updated, 1 added.", page);
        Assert.Equal(["A=b", "B=a", "C=d", "D=e", "New=c"],
            await app.UseDbAsync(db => db.Technologies.OrderBy(t => t.SortOrder).Select(t => t.Label + "=" + t.Key).ToListAsync()));
        Assert.Null(await app.PendingAsync());
        Assert.Contains("\"key\":\"e\"", app.Storage.Blobs["snapshots/technologies.json"]);
    }

    // ---------- M7: an error does not lose what was ticked ----------

    [Theory]
    [InlineData("Notes")]
    [InlineData("Slides")]
    [InlineData("Slideshows")]
    [InlineData("Technologies")]
    public async Task Delete_ticks_and_the_unsaved_state_survive_an_error(string name)
    {
        var projectId = await app.ProjectIdAsync("one");
        var show = new Slideshow { ProjectId = projectId, Heading = "Show", Slides = [new Slide { StageLabel = "S", Title = "T", Caption = "C" }] };
        var skill = new Technology { Key = "k", Label = "K" };
        await app.UseDbAsync(db => { db.Add(show); db.Add(skill); return db.SaveChangesAsync(); });
        var noteId = await app.UseDbAsync(db => db.ProjectNotes.Where(n => n.ProjectId == projectId).Select(n => n.Id).SingleAsync());
        var (url, rowId) = name switch
        {
            "Notes" => ($"/Admin/Notes/{projectId}", noteId),
            "Slides" => ($"/Admin/Slides/{show.Id}", show.Slides[0].Id),
            "Slideshows" => ($"/Admin/Slideshows/{projectId}", show.Id),
            _ => ("/Admin/Technologies", skill.Id)
        };
        var tooLong = new string('x', 200);
        var browser = await app.SignInAsync();
        Assert.Contains("data-unsaved=\"false\"", await browser.GetAsync(url));

        var page = await browser.SubmitAsync(url, url, ("Rows.index", "0"), ("Rows[0].Id", $"{rowId}"), ("Rows[0].Delete", "true"),
            ("Rows.index", "1"), ("Rows[1].Id", "0"), ("Rows[1].Heading", tooLong), ("Rows[1].Title", tooLong), ("Rows[1].Label", tooLong));

        Assert.Contains("Nothing was saved.", page);
        Assert.Contains("name=\"Rows[0].Delete\" value=\"true\" checked", page);
        Assert.DoesNotContain("name=\"Rows[1].Delete\" value=\"true\" checked", page);
        Assert.Contains("data-unsaved=\"true\"", page);
    }

    [Fact]
    public async Task The_project_page_is_unsaved_after_an_error()
    {
        var page = await (await app.SignInAsync()).SubmitAsync("/Admin/Project", "/Admin/Project", ("Input.Title", "Only a title"));
        Assert.Contains("data-unsaved=\"true\"", page);
    }

    // ---------- L7: the button does what it says ----------

    [Fact]
    public async Task Unpublishing_twice_does_not_publish_again()
    {
        var id = await app.ProjectIdAsync("one");
        var browser = await app.SignInAsync();
        var oldTab = await browser.GetAsync("/Admin");
        Assert.Contains("is now a draft", await browser.PostAsync(oldTab, $"/Admin?handler=SetPublished&id={id}", ("published", "false")));
        Assert.Contains("was already a draft", await browser.PostAsync(oldTab, $"/Admin?handler=SetPublished&id={id}", ("published", "false")));
        Assert.False(await app.UseDbAsync(db => db.Projects.Where(p => p.Id == id).Select(p => p.IsPublished).SingleAsync()));
        Assert.Contains("is now published", await browser.SubmitAsync("/Admin", $"/Admin?handler=SetPublished&id={id}", ("published", "true")));
    }
}
