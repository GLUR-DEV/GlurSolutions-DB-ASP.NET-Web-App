using GlurSolutions.Web.Data;
using GlurSolutions.Web.Data.Entities;
using GlurSolutions.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace GlurSolutions.Web.Pages.Admin;

public class AdminIndexModel(AppDbContext db) : AdminPageModel
{
    public record Row(int Id, string Slug, string Title, bool IsPublished,
        int Slideshows, int Slides, int Notes, DateTime UpdatedUtc);

    public List<Row> Projects { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Projects = await db.Projects
            .AsNoTracking()
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
            .Select(p => new Row(
                p.Id, p.Slug, p.Title, p.IsPublished,
                p.Slideshows.Count,
                p.Slideshows.SelectMany(s => s.Slides).Count(),
                p.Notes.Count,
                p.UpdatedUtc))
            .ToListAsync();
    }

    // Saves the order the projects were dragged into: the first one listed gets 1, the next 2, and so on.
    public async Task<IActionResult> OnPostSaveOrderAsync(List<int> order)
    {
        var projects = await db.Projects.ToListAsync();
        var byId = projects.ToDictionary(p => p.Id);

        var ranked = new List<Project>();
        var seen = new HashSet<int>();
        foreach (var id in order)
            if (byId.TryGetValue(id, out var project) && seen.Add(id)) ranked.Add(project);

        // A project that was not on the submitted page (for example one added in another tab) keeps its place after the rest
        ranked.AddRange(projects.Where(p => !seen.Contains(p.Id)).OrderBy(p => p.SortOrder).ThenBy(p => p.Id));

        var changed = 0;
        for (var i = 0; i < ranked.Count; i++)
        {
            if (ranked[i].SortOrder == i + 1) continue;
            ranked[i].SortOrder = i + 1;
            changed++;
        }

        if (changed == 0)
        {
            await NothingToSaveAsync("The order was already saved.");
            return RedirectToPage();
        }

        await db.SaveChangesAsync();
        await RefreshSnapshotAsync();
        Flash("Saved the project order.");
        return RedirectToPage();
    }

    // Publish or hide a project on the live website. The button says which, so an old tab can never do the opposite.
    public async Task<IActionResult> OnPostSetPublishedAsync(int id, bool published)
    {
        var project = await db.Projects.FindAsync(id);
        if (project is null) return NotFound();

        if (project.IsPublished == published)
        {
            await NothingToSaveAsync($"\"{project.Title}\" was already {(published ? "published" : "a draft (hidden from the website)")}.");
            return RedirectToPage();
        }

        project.IsPublished = published;
        await db.SaveChangesAsync();
        await RefreshSnapshotAsync();
        Flash($"\"{project.Title}\" is now {(project.IsPublished ? "published" : "a draft (hidden from the website)")}.");
        return RedirectToPage();
    }

    // Deleting a project also deletes its slideshows, slides, notes and skill links (cascade in the database)
    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var project = await db.Projects.FindAsync(id);
        if (project is null) return NotFound();

        var pictures = await PicturesOfAsync(project);
        db.Projects.Remove(project);
        await db.SaveChangesAsync();
        await RefreshSnapshotAsync();
        Flash($"Deleted \"{project.Title}\".");
        await MentionUnusedPicturesAsync(db, pictures);
        return RedirectToPage();
    }

    private async Task<List<string?>> PicturesOfAsync(Project project)
    {
        List<string?> pictures = [project.CoverImagePath];
        pictures.AddRange(await db.Slides.Where(s => s.Slideshow.ProjectId == project.Id).Select(s => s.ImagePath).ToListAsync());
        foreach (var h in await db.ProjectHighlights.AsNoTracking().Where(h => h.ProjectId == project.Id).ToListAsync())
            pictures.AddRange([h.ImagePath, h.ImageFullPath, h.BeforeImagePath, h.BeforeImageFullPath]);
        if (await db.HighlightDrafts.Where(d => d.ProjectId == project.Id).Select(d => d.ContentJson).FirstOrDefaultAsync() is { } json)
            pictures.AddRange((JsonSerializer.Deserialize<ReviewContent>(json) ?? new()).AllPictures());
        return pictures;
    }
}
