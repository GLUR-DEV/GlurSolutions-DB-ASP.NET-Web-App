using GlurSolutions.Web.Data;
using GlurSolutions.Web.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GlurSolutions.Web.Pages.Admin;

// The slideshows of one project (normally one "Process" and one "Improvement"); the pictures live on the Slides page.
// One Save button saves every row on the page.
public class SlideshowsModel(AppDbContext db) : AdminPageModel
{
    public class SlideshowRow
    {
        public int Id { get; set; }              // 0 = a new slideshow
        public SlideshowKind Kind { get; set; }
        public string? Heading { get; set; }
        public bool Delete { get; set; }
    }

    [BindProperty] public List<SlideshowRow> Rows { get; set; } = [];

    /// <summary>The "Show legacy slideshow" checkbox. Null when the form did not send it, because it was greyed out.</summary>
    [BindProperty] public bool? ShowLegacySlideshow { get; set; }

    /// <summary>The setting as saved in the database; the row labels follow this one, not an unsaved tick.</summary>
    public bool SavedShowLegacySlideshow { get; private set; }

    /// <summary>The setting only applies while the project has published highlights.</summary>
    public bool HasHighlights { get; private set; }

    /// <summary>Whether the website leaves out slideshows of this kind. Highlights always replace the Improvement one.</summary>
    public bool IsHidden(SlideshowKind kind) =>
        HasHighlights && (kind == SlideshowKind.Improvement || !SavedShowLegacySlideshow);

    public int ProjectId { get; private set; }
    public string ProjectTitle { get; private set; } = "";
    public string ProjectSlug { get; private set; } = "";

    /// <summary>How many slides each slideshow has (slideshow id to count).</summary>
    public Dictionary<int, int> SlideCounts { get; private set; } = new();

    /// <summary>The saved kind of each slideshow (slideshow id to kind), for the "Hidden on website" labels.</summary>
    public Dictionary<int, SlideshowKind> SavedKinds { get; private set; } = new();

    public async Task<IActionResult> OnGetAsync(int projectId)
    {
        if (!await LoadHeaderAsync(projectId)) return NotFound();

        var items = await db.Slideshows.AsNoTracking()
            .Where(s => s.ProjectId == projectId)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.Kind, s.Heading, Count = s.Slides.Count })
            .ToListAsync();

        Rows = items.Select(s => new SlideshowRow { Id = s.Id, Kind = s.Kind, Heading = s.Heading }).ToList();
        SlideCounts = items.ToDictionary(s => s.Id, s => s.Count);
        SavedKinds = items.ToDictionary(s => s.Id, s => s.Kind);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int projectId)
    {
        if (!await LoadHeaderAsync(projectId)) return NotFound();

        var existing = await db.Slideshows.Where(s => s.ProjectId == projectId).ToListAsync();
        var byId = existing.ToDictionary(s => s.Id);
        SavedKinds = existing.ToDictionary(s => s.Id, s => s.Kind);
        SlideCounts = await db.Slideshows.AsNoTracking()
            .Where(s => s.ProjectId == projectId)
            .Select(s => new { s.Id, Count = s.Slides.Count })
            .ToDictionaryAsync(s => s.Id, s => s.Count);

        var toAdd = new List<(SlideshowKind Kind, string Heading, int Sort)>();
        var toChange = new List<(Slideshow Show, SlideshowKind Kind, string Heading, int Sort)>();
        var toRemove = new List<Slideshow>();

        var position = 0;
        var nextSort = 0;   // the order on the page is the saved order: 1, 2, 3 ...
        foreach (var row in Rows)
        {
            position++;
            Slideshow? current = null;
            if (row.Id != 0 && !byId.TryGetValue(row.Id, out current)) continue;   // already gone (or not this project's)

            if (row.Delete)
            {
                if (current is not null) toRemove.Add(current);   // its slides go too (cascade in the database)
                continue;
            }

            var heading = row.Heading?.Trim();
            if (current is null && string.IsNullOrEmpty(heading)) continue;   // an empty "new" row

            if (string.IsNullOrEmpty(heading) || heading.Length > 120)
            {
                Errors.Add($"Slideshow {position}: enter a heading of up to 120 characters.");
                continue;
            }

            if (current is null) toAdd.Add((row.Kind, heading, ++nextSort));
            else toChange.Add((current, row.Kind, heading, ++nextSort));
        }

        if (Errors.Count > 0) return Page();   // nothing saved; the form keeps what was typed

        var updated = 0;
        foreach (var (show, kind, heading, sort) in toChange)
        {
            if (show.Kind == kind && show.Heading == heading && show.SortOrder == sort) continue;
            show.Kind = kind;
            show.Heading = heading;
            show.SortOrder = sort;
            updated++;
        }
        foreach (var (kind, heading, sort) in toAdd)
            db.Slideshows.Add(new Slideshow { ProjectId = projectId, Kind = kind, Heading = heading, SortOrder = sort });
        db.Slideshows.RemoveRange(toRemove);

        // Ignored when the checkbox was greyed out, or the highlights were removed while this page was open
        var toggled = HasHighlights && ShowLegacySlideshow is { } wanted && wanted != SavedShowLegacySlideshow;
        if (toggled)
        {
            var project = await db.Projects.FirstAsync(p => p.Id == projectId);
            project.ShowLegacySlideshow = ShowLegacySlideshow == true;
        }

        var rowChanges = updated + toAdd.Count + toRemove.Count;
        if (rowChanges == 0 && !toggled)
        {
            Flash("No changes to save.");
            return RedirectToPage(new { projectId });
        }

        await db.SaveChangesAsync();
        await RefreshSnapshotAsync();
        var messages = new List<string>();
        if (rowChanges > 0) messages.Add(Summarise("slideshows", updated, toAdd.Count, toRemove.Count));
        if (toggled) messages.Add($"The legacy slideshow is now {(ShowLegacySlideshow == true ? "shown on" : "hidden from")} the website.");
        Flash(string.Join(" ", messages));
        return RedirectToPage(new { projectId });
    }

    private async Task<bool> LoadHeaderAsync(int projectId)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId);
        if (project is null) return false;
        ProjectId = project.Id;
        ProjectTitle = project.Title;
        ProjectSlug = project.Slug;
        SavedShowLegacySlideshow = project.ShowLegacySlideshow;
        HasHighlights = await db.ProjectHighlights.AnyAsync(h => h.ProjectId == projectId);
        return true;
    }
}
