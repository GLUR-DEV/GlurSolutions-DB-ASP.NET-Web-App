using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GlurSolutions.Web.Data;
using GlurSolutions.Web.Data.Entities;
using GlurSolutions.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GlurSolutions.Web.Pages.Admin;

// A project's highlights and timeline. DevAssist's draft files are imported here, reviewed, and published.
// Everything on the page is either approved (in the project's own tables, on the website) or a draft (one saved
// HighlightDraft row, never on the website). Only Publish turns one into the other.
[RequestSizeLimit(4 * 1024 * 1024)]
public class HighlightsModel(AppDbContext db, HighlightStorage storage) : AdminPageModel
{
    [BindProperty] public List<HighlightRow> Highlights { get; set; } = [];
    [BindProperty] public List<MilestoneRow> Milestones { get; set; } = [];
    [BindProperty] public SuggestionSet Suggestions { get; set; } = new();
    /// <summary>The texts the admin was warned about and ticked as fine to be public (see TextId). It only covers those exact
    /// texts, so anything sensitive that is typed afterwards gets a warning of its own.</summary>
    [BindProperty] public string? CheckedTexts { get; set; }
    /// <summary>What ticking the box on this page confirms.</summary>
    public string WarnedTexts { get; private set; } = "";

    /// <summary>What the page was opened with (see CurrentStamp). Sent back with the form, so that an old tab cannot replace
    /// or delete something newer.</summary>
    [BindProperty] public string? Stamp { get; set; }
    /// <summary>Nothing was saved, because the highlights were changed in another tab.</summary>
    public bool IsStale { get; private set; }

    public Project Project { get; private set; } = null!;
    public HighlightDraft? Draft => Project.HighlightDraft;
    public ReviewContent? DraftContent { get; private set; }
    public int LiveCount => Project.Highlights.Count;
    public bool CanUpload => storage.CanUploadPictures;

    /// <summary>Draft files waiting in Azure. Null when they could not be listed. While a draft is open, only retaken
    /// pictures are listed, because they can be added to it.</summary>
    public List<DraftFileInfo>? Waiting { get; private set; } = [];

    public List<(int Id, string Label)> NewSkills { get; private set; } = [];
    public List<string> UnknownSkills { get; private set; } = [];
    public List<(string Url, string? Alt)> Pictures { get; private set; } = [];
    public bool AskAboutWarnings { get; private set; }

    public async Task<IActionResult> OnGetAsync(int projectId)
    {
        if (!await LoadAsync(projectId)) return NotFound();
        Stamp = CurrentStamp;

        if (DraftContent is { } draft)
        {
            Highlights = draft.Highlights;
            Milestones = draft.Milestones;
            Suggestions = draft.Suggestions;
        }
        else
        {
            Highlights = ApprovedHighlights();
            Milestones = ApprovedMilestones();
        }
        return await ShowAsync();
    }

    // A picture that is still in the private drafts container, for the previews on this page
    public async Task<IActionResult> OnGetDraftPictureAsync(int projectId, string? picture)
    {
        var repository = await db.Projects.Where(p => p.Id == projectId).Select(p => p.Repository).FirstOrDefaultAsync();
        return repository is not null && await storage.ReadDraftPictureAsync(repository, picture) is { } webp ? File(webp, "image/webp") : NotFound();
    }

    // Copies a DevAssist draft file into a saved draft. Nothing on the website changes.
    public async Task<IActionResult> OnPostImportAsync(int projectId, string? file)
    {
        if (!await LoadAsync(projectId)) return NotFound();
        var pictures = HighlightStorage.IsPictureUpdate(file);
        if (Draft is not null && !pictures) return Back("Publish or discard the open draft before importing another.");
        if (Project.Repository is not { } repository || !HighlightStorage.BelongsTo(file, repository))
            return Back("That draft does not belong to this project.");
        if (string.IsNullOrWhiteSpace(Project.ChangelogUrl))
            return Back("Add the changelog container address on the Details tab first. It is used to check the versions a draft names.");

        var (text, problem) = await storage.ReadDraftAsync(file!);
        if (text is null) return Back(problem!);
        var versions = await storage.ListVersionsAsync(Project.ChangelogUrl);
        if (versions is null) return Back("The project's changelogs could not be read, so the draft's versions cannot be checked. Try again.");

        if (pictures) return await AddPicturesAsync(file!, text, repository, versions);

        var (content, problems) = HighlightDraftParser.Parse(file!, text, repository, versions);
        if (content is null) return Back(Rejected(problems));
        if (!await DropMissingPicturesAsync(file!, content.Highlights)) return Back(PicturesUnreadable);

        if (content.Mode == "changes")
        {
            // What is already approved stays ticked at the top; the additions start unticked below it
            content.Highlights.InsertRange(0, ApprovedHighlights());
            var current = ApprovedMilestones();
            var room = HighlightRules.MaxMilestones - current.Count;
            foreach (var added in content.Milestones) added.Keep = room-- > 0;
            content.Milestones = InOrder(current.Concat(content.Milestones));
        }
        else content.Milestones = InOrder(content.Milestones);

        SaveDraftRow(content, file);
        await db.SaveChangesAsync();
        Flash("Draft imported. Tick the highlights to keep, then publish. Nothing on the website has changed yet.");
        return RedirectToPage(new { projectId });
    }

    // Retaken pictures go onto the matching highlights of the open draft. Without one, a draft is started from what is approved.
    private async Task<IActionResult> AddPicturesAsync(string file, string text, string repository, IReadOnlySet<string> versions)
    {
        if (DraftContent?.PictureFiles.Contains(file) == true) return Back("Those pictures are already in the open draft.");
        var (rows, problems) = HighlightDraftParser.ParsePictures(file, text, repository, versions);
        if (rows.Count == 0) return Back(Rejected(problems));
        if (!await DropMissingPicturesAsync(file, rows)) return Back(PicturesUnreadable);

        var content = DraftContent ?? new ReviewContent { Highlights = ApprovedHighlights(), Milestones = ApprovedMilestones() };
        var changed = new List<string>();
        foreach (var row in rows)
            if (content.Highlights.FirstOrDefault(h => h.Key == row.Key) is { } match)
            {
                // A retake that did not work out keeps the pictures that were there: what it made is offered beside them, or it only says why
                if (row.ImagePath is not null) match.TakePictures(row);
                else if (row.Unused is not null) match.Unused = row.Unused;
                else match.PictureNote = row.PictureNote;
                changed.Add($"\"{match.Title}\"");
            }
        if (changed.Count == 0)
            return Back("These pictures are for highlights that are not on this page. If they belong to a draft listed here, import that draft first.");

        content.PictureFiles.Add(file);
        SaveDraftRow(content, Draft?.BlobName);
        await db.SaveChangesAsync();
        Flash($"New pictures imported for {string.Join(", ", changed)}. Check them, then publish. Nothing on the website has changed yet.");
        return RedirectToPage(new { projectId = Project.Id });
    }

    private const string PicturesUnreadable = "The draft's pictures could not be read from Azure. Try again.";

    private static string Rejected(List<string> problems) =>
        $"The draft was rejected. {string.Join(" ", problems.Take(5))}{(problems.Count > 5 ? $" (and {problems.Count - 5} more)" : "")}";

    // A picture that never arrived must not block the rest of the draft. False when storage could not be read.
    private async Task<bool> DropMissingPicturesAsync(string file, List<HighlightRow> rows)
    {
        var sets = rows.SelectMany(r => new[] { r, r.Unused }).OfType<PictureSet>().ToList();
        if (!sets.SelectMany(s => s.PicturePaths).Any(p => p is not null)) return true;
        if (await storage.ListDraftPicturesAsync(file) is not { } uploaded) return false;
        foreach (var set in sets)
        {
            var had = (set.ImagePath, set.BeforeImagePath);
            set.ReplacePictures(p => p is not null && uploaded.Contains(p) ? p : null);
            if (set.ImagePath is null) set.BeforeImagePath = null;     // a Before picture means nothing on its own
            set.TidyPictures();
            if (had != (set.ImagePath, set.BeforeImagePath)) set.PictureNote = "A picture was missing from the draft's files.";
        }
        foreach (var row in rows.Where(r => r.Unused is { HasPicture: false }))
        {
            row.PictureNote = $"{row.PictureNote} (The unused picture was missing from the draft's files.)".TrimStart();
            row.Unused = null;
        }
        return true;
    }

    // Removes a draft file that was never imported
    public async Task<IActionResult> OnPostDeleteFileAsync(int projectId, string? file)
    {
        if (!await LoadAsync(projectId)) return NotFound();
        if (Project.Repository is not { } repository || !HighlightStorage.BelongsTo(file, repository))
            return Back("That draft does not belong to this project.");
        if (Draft is not null && (Draft.BlobName == file || DraftContent!.PictureFiles.Contains(file!)))
            return Back("That file is part of the open draft. Discard the draft instead.");
        if (!await storage.TryDeleteDraftAsync(file!)) return Back("The draft could not be deleted from Azure. Try again.");
        Flash("Deleted the draft.");
        return RedirectToPage(new { projectId });
    }

    // Keeps the edits for later, finished or not
    public async Task<IActionResult> OnPostSaveDraftAsync(int projectId)
    {
        if (!await LoadAsync(projectId)) return NotFound();
        if (Stamp != CurrentStamp) return await StaleAsync();
        SaveDraftRow(Posted(), Draft?.BlobName);
        await db.SaveChangesAsync();
        Flash("Draft saved. Nothing on the website has changed.");
        return RedirectToPage(new { projectId });
    }

    public async Task<IActionResult> OnPostDiscardAsync(int projectId)
    {
        if (!await LoadAsync(projectId)) return NotFound();
        if (Draft is not { } draft) return RedirectToPage(new { projectId });
        if (Stamp != CurrentStamp) return Back("Nothing was discarded, because this draft was changed in another tab. This is the current version.");
        db.HighlightDrafts.Remove(draft);
        await db.SaveChangesAsync();
        Flash("Draft discarded. The approved highlights are unchanged.");
        await MentionUnusedPicturesAsync(db, DraftContent!.AllPictures());
        await DeleteSourceAsync(draft);
        return RedirectToPage(new { projectId });
    }

    // Takes every approved highlight and milestone off the project. An open draft is kept.
    public async Task<IActionResult> OnPostRemoveAsync(int projectId)
    {
        if (!await LoadAsync(projectId)) return NotFound();
        var pictures = ApprovedPictures();
        db.ProjectHighlights.RemoveRange(Project.Highlights);
        db.ProjectMilestones.RemoveRange(Project.Milestones);
        await db.SaveChangesAsync();
        await RefreshSnapshotAsync();
        Flash("Removed the highlights and timeline from the website.");
        await MentionUnusedPicturesAsync(db, pictures);
        return RedirectToPage(new { projectId });
    }

    public async Task<IActionResult> OnPostPublishAsync(int projectId)
    {
        if (!await LoadAsync(projectId)) return NotFound();
        if (Stamp != CurrentStamp) return await StaleAsync();
        var posted = Posted();

        var highlights = posted.Highlights.Where(h => h.Keep).ToList();
        foreach (var h in highlights) h.TidyPictures();      // before anything is copied, so nothing left of a removed picture gets out
        var milestones = posted.Milestones.Where(m => m.Keep).ToList();

        if (highlights.Count == 0) Errors.Add("Tick at least one highlight to publish.");
        if (highlights.Count > HighlightRules.MaxHighlights)
            Errors.Add($"{highlights.Count} highlights are ticked. A project page shows up to {HighlightRules.MaxHighlights}.");
        if (milestones.Count > HighlightRules.MaxMilestones)
            Errors.Add($"{milestones.Count} milestones are ticked. The timeline shows up to {HighlightRules.MaxMilestones}.");
        for (var i = 0; i < posted.Highlights.Count; i++)
            if (posted.Highlights[i] is { Keep: true } h)
                Errors.AddRange(HighlightRules.Check(h).Select(p => $"Highlight {i + 1}{Name(h.Title)}: {p}"));
        for (var i = 0; i < posted.Milestones.Count; i++)
            if (posted.Milestones[i] is { Keep: true } m)
                Errors.AddRange(HighlightRules.Check(m).Select(p => $"Milestone {i + 1}{Name(m.Version)}: {p}"));
        Errors.AddRange(HighlightRules.Check(posted.Suggestions).Select(p => $"Project details: {p}"));

        if (Errors.Count == 0)
        {
            var warnings = new List<(string Id, string Message)>();
            void Warn(string start, IEnumerable<string?> texts)
            {
                if (SensitiveText.Find(texts) is { Count: > 0 } found) warnings.Add((TextId(texts), $"{start} {string.Join(" and ", found)}."));
            }
            foreach (var h in highlights) Warn($"Highlight{Name(h.Title)} contains", h.PublicText);
            foreach (var m in milestones) Warn($"Milestone{Name(m.Version)} contains", [m.Text]);
            Warn("The suggested project details contain", TickedText(posted.Suggestions));

            var alreadyChecked = (CheckedTexts ?? "").Split(',');
            if (warnings.Any(w => !alreadyChecked.Contains(w.Id)))
            {
                Errors.AddRange(warnings.Select(w => w.Message));
                WarnedTexts = string.Join(",", warnings.Select(w => w.Id));
                AskAboutWarnings = true;
            }
        }

        // Last, once nothing else can stop it: the ticked pictures leave the private container
        if (Errors.Count == 0 && await PublishPicturesAsync(highlights) is { } pictureProblem) Errors.Add(pictureProblem);

        if (Errors.Count > 0)
        {
            // Nothing saved; the form keeps what was typed
            Highlights = posted.Highlights;
            Milestones = posted.Milestones;
            Suggestions = posted.Suggestions;
            return await ShowAsync();
        }

        // Before anything is replaced: the approved ones, the saved draft's, and what was on the page but not ticked
        var pictures = ApprovedPictures().Concat(DraftContent?.AllPictures() ?? []).Concat(posted.AllPictures()).ToList();
        db.ProjectHighlights.RemoveRange(Project.Highlights);
        db.ProjectMilestones.RemoveRange(Project.Milestones);
        HighlightRules.EnsureKeys(highlights);
        var sort = 0;
        foreach (var h in highlights)
            db.ProjectHighlights.Add(new ProjectHighlight
            {
                ProjectId = projectId, SortOrder = ++sort,
                Area = h.Area!.Trim(), Version = HighlightRules.CleanVersion(h.Version)!, Title = h.Title!.Trim(),
                Problem = h.Problem!.Trim(), Fix = h.Fix!.Trim(), Result = AdminValidation.Clean(h.Result),
                Skills = AdminValidation.Clean(string.Join(", ", HighlightRules.Tags(h.Skills))),
                LinkUrl = AdminValidation.Clean(h.LinkUrl), Key = h.Key,
                ImagePath = AdminValidation.Clean(h.ImagePath), ImageFullPath = AdminValidation.Clean(h.ImageFullPath), ImageAlt = AdminValidation.Clean(h.ImageAlt),
                BeforeImagePath = AdminValidation.Clean(h.BeforeImagePath), BeforeImageFullPath = AdminValidation.Clean(h.BeforeImageFullPath),
                BeforeImageAlt = AdminValidation.Clean(h.BeforeImageAlt), BeforeVersion = HighlightRules.CleanVersion(h.BeforeVersion),
                SampleData = h.SampleData
            });
        sort = 0;
        foreach (var m in InOrder(milestones))
        {
            HighlightRules.TryDate(m.Date, out var date);
            db.ProjectMilestones.Add(new ProjectMilestone
            {
                ProjectId = projectId, SortOrder = ++sort, Date = date, Version = HighlightRules.CleanVersion(m.Version)!, Text = m.Text!.Trim()
            });
        }
        await ApplyAsync(posted.Suggestions);

        var draft = Draft;
        if (draft is not null) db.HighlightDrafts.Remove(draft);
        await db.SaveChangesAsync();
        await RefreshSnapshotAsync();

        var message = $"Published {highlights.Count} {(highlights.Count == 1 ? "highlight" : "highlights")} and {milestones.Count} {(milestones.Count == 1 ? "milestone" : "milestones")}.";
        if (!Project.IsPublished) message += " The project itself is still a draft, so visitors cannot see it yet.";
        Flash(message);
        await MentionUnusedPicturesAsync(db, pictures);
        if (draft is not null) await DeleteSourceAsync(draft);
        return RedirectToPage(new { projectId });
    }

    // One picture, already converted to WebP by the page's script. Answers with JSON, as the page itself does not reload.
    public async Task<IActionResult> OnPostPictureAsync(int projectId, IFormFile? picture)
    {
        var slug = await db.Projects.Where(p => p.Id == projectId).Select(p => p.Slug).FirstOrDefaultAsync();
        if (slug is null) return NotFound();
        if (!storage.CanUploadPictures) return Problem("Picture uploads are not set up (Storage:PicturesContainerSas).");
        if (picture is null || picture.Length == 0) return Problem("No picture was received.");
        if (picture.Length > HighlightStorage.MaxPictureBytes) return Problem("The picture is too large (max 3 MB).");

        using var buffer = new MemoryStream();
        await picture.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        if (!HighlightStorage.IsWebp(bytes)) return Problem("That file is not a WebP picture.");

        var url = await storage.TryUploadPictureAsync(slug, bytes);
        return url is null ? Problem("The picture could not be saved to Azure. Check that the upload key has not expired.") : new JsonResult(new { url });

        static JsonResult Problem(string message) => new(new { error = message }) { StatusCode = 400 };
    }

    // Copies the pictures that are still private to the public container and points the rows at the copies.
    // Returns why it failed, if it did. What was copied by then keeps its new address, so trying again only copies the rest.
    private async Task<string?> PublishPicturesAsync(List<HighlightRow> rows)
    {
        var waiting = rows.SelectMany(r => r.PicturePaths).Where(HighlightStorage.IsDraftPicture).Select(p => p!).Distinct().ToList();
        if (waiting.Count == 0) return null;
        if (!storage.CanUploadPictures)
            return "DevAssist's pictures cannot be published, because picture uploads are not set up (Storage:PicturesContainerSas). Set it up, or remove those pictures.";
        if (Project.Repository is not { } repository) return "Fill in the GitHub repository on the Details tab again. It is needed to find DevAssist's pictures.";

        var copies = new ConcurrentDictionary<string, string>();
        var unreadable = 0;
        await Parallel.ForEachAsync(waiting, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (address, _) =>
        {
            if (await storage.ReadDraftPictureAsync(repository, address) is not { } webp) Interlocked.Increment(ref unreadable);
            else if (await storage.TryUploadPictureAsync(Project.Slug, webp) is { } url) copies[address] = url;
        });
        foreach (var row in rows) row.ReplacePictures(p => p is not null && copies.TryGetValue(p, out var url) ? url : p);

        var failed = waiting.Count - copies.Count;
        if (failed == 0) return null;
        return $"{failed} of {waiting.Count} pictures could not be {(unreadable > 0 ? "read from the draft" : "saved to the public container. Check that the upload key has not expired")}. Try again, or remove those pictures.";
    }

    /// <summary>Why a card cannot be published yet, and anything sensitive in it.</summary>
    public static (List<string> Problems, List<string> Warnings) Review(HighlightRow row) =>
        row.IsBlank ? ([], []) : (HighlightRules.Check(row), SensitiveText.Find(row.PublicText));

    // ---------- Helpers ----------

    // Changes whenever the draft is saved, imported or removed, and whenever highlights are published (which gives them new ids)
    private string CurrentStamp =>
        $"{Draft?.SavedUtc.Ticks ?? 0}-{Project.Highlights.Select(h => h.Id).DefaultIfEmpty().Max()}-{Project.Milestones.Select(m => m.Id).DefaultIfEmpty().Max()}";

    // Shows the form as it was typed. It keeps its old stamp, so it cannot be saved over the newer version by trying again.
    private async Task<IActionResult> StaleAsync()
    {
        IsStale = true;
        Errors.Add("The highlights of this project were changed in another tab after this page was opened. What you typed is still below.");
        var posted = Posted();
        (Highlights, Milestones, Suggestions) = (posted.Highlights, posted.Milestones, posted.Suggestions);
        return await ShowAsync();
    }

    private async Task<bool> LoadAsync(int projectId)
    {
        var project = await db.Projects
            .Include(p => p.Highlights).Include(p => p.Milestones).Include(p => p.HighlightDraft)
            .Include(p => p.ProjectTechnologies)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == projectId);
        if (project is null) return false;
        Project = project;
        if (project.HighlightDraft is { } draft)
            DraftContent = JsonSerializer.Deserialize<ReviewContent>(draft.ContentJson) ?? new ReviewContent();
        return true;
    }

    // The extra lists the page needs around the form
    private async Task<IActionResult> ShowAsync()
    {
        if (Project.Repository is { } repository)
        {
            Waiting = await storage.ListDraftsAsync(repository);
            if (DraftContent is { } open) Waiting?.RemoveAll(f => !f.IsPictureUpdate || open.PictureFiles.Contains(f.Name));
        }

        var skills = await db.Technologies.AsNoTracking().OrderBy(t => t.SortOrder).ToListAsync();
        var has = Project.ProjectTechnologies.Select(pt => pt.TechnologyId).ToHashSet();
        foreach (var name in Suggestions.Skills)
        {
            var match = skills.FirstOrDefault(t => t.Label.Equals(name, StringComparison.OrdinalIgnoreCase) || t.Key.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (match is null) UnknownSkills.Add(name);
            else if (!has.Contains(match.Id) && NewSkills.All(s => s.Id != match.Id)) NewSkills.Add((match.Id, match.Label));
        }

        var slides = await db.Slides.AsNoTracking().Where(s => s.Slideshow.ProjectId == Project.Id)
            .OrderBy(s => s.Slideshow.SortOrder).ThenBy(s => s.SortOrder)
            .Select(s => new { s.ImagePath, s.ImageAlt }).ToListAsync();
        Pictures = Highlights.SelectMany(h => new[] { (Url: h.ImagePath, Alt: h.ImageAlt), (Url: h.BeforeImagePath, Alt: h.BeforeImageAlt) })
            .Concat(Project.Highlights.SelectMany(h => new[] { (Url: h.ImagePath, Alt: h.ImageAlt), (Url: h.BeforeImagePath, Alt: h.BeforeImageAlt) }))
            .Append((Url: Project.CoverImagePath, Alt: Project.CoverAlt))
            .Concat(slides.Select(s => (Url: s.ImagePath, Alt: s.ImageAlt)))
            .Where(p => p.Url is not null && p.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && AdminValidation.ImagePathProblem(p.Url) is null)
            .DistinctBy(p => p.Url).Select(p => (p.Url!, p.Alt)).ToList();
        return Page();
    }

    private List<string?> ApprovedPictures() => ApprovedHighlights().SelectMany(h => h.PicturePaths).ToList();

    private List<HighlightRow> ApprovedHighlights() => Project.Highlights.OrderBy(h => h.SortOrder).Select(h => new HighlightRow
    {
        Keep = true, IsCurrent = true, Area = h.Area, Version = h.Version, Title = h.Title, Problem = h.Problem, Fix = h.Fix,
        Result = h.Result, Skills = h.Skills, LinkUrl = h.LinkUrl, Key = h.Key,
        ImagePath = h.ImagePath, ImageFullPath = h.ImageFullPath, ImageAlt = h.ImageAlt, SampleData = h.SampleData,
        BeforeVersion = h.BeforeVersion, BeforeImagePath = h.BeforeImagePath, BeforeImageFullPath = h.BeforeImageFullPath, BeforeImageAlt = h.BeforeImageAlt
    }).ToList();

    private List<MilestoneRow> ApprovedMilestones() => Project.Milestones.OrderBy(m => m.SortOrder).Select(m => new MilestoneRow
    {
        Keep = true, IsCurrent = true, Date = m.Date.ToString("yyyy-MM-dd"), Version = m.Version, Text = m.Text
    }).ToList();

    // Oldest first; two on the same day go by version. A row without a valid date goes last.
    private static List<MilestoneRow> InOrder(IEnumerable<MilestoneRow> rows) => rows
        .OrderBy(m => HighlightRules.TryDate(m.Date, out var date) ? date : DateOnly.MaxValue)
        .ThenBy(m => Version.TryParse(HighlightRules.CleanVersion(m.Version), out var version) ? version : new Version(0, 0))
        .ToList();

    // What the form sent, without the empty rows. The parts the form does not hold come from the saved draft.
    private ReviewContent Posted()
    {
        Suggestions.Skills = DraftContent?.Suggestions.Skills ?? [];
        foreach (var h in Highlights)
            if (h.Unused is { HasPicture: false } && !h.HasPicture) h.Unused = null;     // removed by hand, so there is nothing to switch
        return new ReviewContent
        {
            Mode = DraftContent?.Mode, FromVersion = DraftContent?.FromVersion, ToVersion = DraftContent?.ToVersion,
            PictureFiles = DraftContent?.PictureFiles ?? [],
            Highlights = Highlights.Where(h => !h.IsBlank).ToList(),
            Milestones = Milestones.Where(m => !m.IsBlank).ToList(),
            Suggestions = Suggestions
        };
    }

    private void SaveDraftRow(ReviewContent content, string? blobName)
    {
        HighlightRules.EnsureKeys(content.Highlights);
        if (Project.HighlightDraft is null) Project.HighlightDraft = new HighlightDraft { ProjectId = Project.Id };
        Project.HighlightDraft.BlobName = blobName;
        Project.HighlightDraft.SavedUtc = DateTime.UtcNow;
        Project.HighlightDraft.ContentJson = JsonSerializer.Serialize(content);
    }

    private async Task ApplyAsync(SuggestionSet set)
    {
        if (set.UseShortDescription) Project.ShortDescription = set.ShortDescription!.Trim();
        if (set.UseSummary) Project.Summary = set.Summary!.Trim();
        if (set.UseTools) Project.Tools = set.Tools!.Trim();
        if (set.UseTimeframe) Project.Timeframe = set.Timeframe!.Trim();

        var has = Project.ProjectTechnologies.Select(pt => pt.TechnologyId).ToHashSet();
        var add = await db.Technologies.Where(t => set.AddSkillIds.Contains(t.Id)).Select(t => t.Id).ToListAsync();
        foreach (var id in add.Where(id => !has.Contains(id)))
            Project.ProjectTechnologies.Add(new ProjectTechnology { TechnologyId = id });
    }

    // Identifies a text by its contents: change one letter and it is a different text
    private static string TextId(IEnumerable<string?> texts) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(texts))));

    private static IEnumerable<string?> TickedText(SuggestionSet set) =>
    [
        set.UseShortDescription ? set.ShortDescription : null, set.UseSummary ? set.Summary : null,
        set.UseTools ? set.Tools : null, set.UseTimeframe ? set.Timeframe : null
    ];

    // The draft row is already gone by now, so a leftover file only means it is offered for import again
    private async Task DeleteSourceAsync(HighlightDraft draft)
    {
        var deleted = true;
        foreach (var file in (DraftContent?.PictureFiles ?? []).Append(draft.BlobName))
            if (file is not null) deleted &= await storage.TryDeleteDraftAsync(file);
        if (!deleted) Fail("Done, but the draft's file could not be deleted from Azure, so it is listed here again. Delete it from the list.");
    }

    private IActionResult Back(string error)
    {
        Fail(error);
        return RedirectToPage(new { projectId = Project.Id });
    }

    private static string Name(string? text) => string.IsNullOrWhiteSpace(text) ? "" : $" (\"{text.Trim()}\")";
}
