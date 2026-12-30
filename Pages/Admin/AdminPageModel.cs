using GlurSolutions.Web.Data;
using GlurSolutions.Web.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GlurSolutions.Web.Pages.Admin;

/// <summary>Base class for the admin pages: one-time messages shown at the top of the next page.</summary>
public abstract class AdminPageModel : PageModel
{
    /// <summary>Problems found when a whole page was saved. When this is not empty nothing was saved,
    /// and the page shows the list above the form with everything the admin typed still in place.</summary>
    public List<string> Errors { get; } = [];

    /// <summary>A green "saved" message, shown once after a redirect. Several are shown below each other.</summary>
    protected void Flash(string message) => AddMessage("Message", message);

    /// <summary>A red error message, shown once after a redirect. Several are shown below each other.</summary>
    protected void Fail(string message) => AddMessage("Error", message);

    private void AddMessage(string key, string message) =>
        TempData[key] = (TempData.Peek(key) as string[] ?? []).Append(message).ToArray();

    /// <summary>"2 updated, 1 added, 1 deleted" for the message after a one-button save.</summary>
    protected static string Summarise(string what, int updated, int added, int deleted)
    {
        var parts = new List<string>();
        if (updated > 0) parts.Add($"{updated} updated");
        if (added > 0) parts.Add($"{added} added");
        if (deleted > 0) parts.Add($"{deleted} deleted");
        return $"Saved {what}: {string.Join(", ", parts)}.";
    }

    private SnapshotService Snapshots => HttpContext.RequestServices.GetRequiredService<SnapshotService>();

    /// <summary>Rewrites the saved copy of the public site (Azure Storage) so it matches the database.
    /// Call right after SaveChangesAsync. A failure never loses the edit; it shows a warning, and the layout keeps offering
    /// to update the website until that has worked. True when the website was updated.</summary>
    protected async Task<bool> RefreshSnapshotAsync(string failed = "Saved, but the website could not be updated.")
    {
        var outcome = await Snapshots.TryRefreshAsync();
        if (outcome == SnapshotOutcome.Failed) Fail(failed);
        if (outcome == SnapshotOutcome.UpdatedWithLeftovers)
            Fail("No projects are published, so the website's files of projects that are not in this database were left in place, in case this is the wrong database. If they should go, delete them from the snapshots container in Azure.");
        return outcome is SnapshotOutcome.Updated or SnapshotOutcome.UpdatedWithLeftovers;
    }

    /// <summary>Lists the pictures that nothing uses any more. They stay public, because the app's key can only create files.
    /// Call after SaveChangesAsync with the addresses that were there before.</summary>
    protected async Task MentionUnusedPicturesAsync(AppDbContext db, IEnumerable<string?> before)
    {
        const int mostListed = 20;      // the message travels in a cookie
        var unused = before.OfType<string>().Where(p => p.StartsWith("https://", StringComparison.OrdinalIgnoreCase)).ToHashSet();
        if (unused.Count == 0) return;

        foreach (var h in await db.ProjectHighlights.AsNoTracking()
                     .Select(h => new { h.ImagePath, h.ImageFullPath, h.BeforeImagePath, h.BeforeImageFullPath }).ToListAsync())
            unused.ExceptWith(new[] { h.ImagePath, h.ImageFullPath, h.BeforeImagePath, h.BeforeImageFullPath }.OfType<string>());
        unused.ExceptWith((await db.Slides.Select(s => s.ImagePath).ToListAsync()).OfType<string>());
        unused.ExceptWith((await db.Projects.Select(p => p.CoverImagePath).ToListAsync()).OfType<string>());
        foreach (var json in await db.HighlightDrafts.Select(d => d.ContentJson).ToListAsync())
            unused.ExceptWith((JsonSerializer.Deserialize<ReviewContent>(json) ?? new()).AllPictures().OfType<string>());
        if (unused.Count == 0) return;

        var more = unused.Count > mostListed ? $"\n(and {unused.Count - mostListed} more)" : "";
        Flash("Nothing here uses these pictures any more, but they are still public: anyone with the address can open them. To take them offline, delete the files in Azure.\n"
            + string.Join("\n", unused.Order().Take(mostListed)) + more);
    }

    /// <summary>For a save without changes. Still updates the website if an earlier attempt failed.</summary>
    protected async Task NothingToSaveAsync(string message = "No changes to save.")
    {
        if (await Snapshots.IsOutOfDateAsync() && await RefreshSnapshotAsync("The website could not be updated."))
            message += " The website was out of date and has been updated.";
        Flash(message);
    }
}

/// <summary>Checks shared by several admin pages.</summary>
public static class AdminValidation
{
    // Same rules as the picture check in the website's content.js: a full https:// address, or a plain path on the site.
    private static readonly Regex HttpsUrl = new(@"^https://[^\s""'()<>]+$", RegexOptions.IgnoreCase);
    // Not "//other-site/x.png", which browsers read as an address on another site.
    private static readonly Regex RelativePath = new(@"^(?!//)[\w\-./]+$");
    // The signature in an Azure address with an access key ("?sv=...&sig=...")
    private static readonly Regex AccessKey = new(@"\bsig=", RegexOptions.IgnoreCase);
    // Same rules as changelogContainer() in the website's worker.js: a blob container address with nothing after the container.
    private static readonly Regex BlobContainerUrl =
        new(@"^(?i:https://[a-z0-9]{3,24}\.blob\.core\.windows\.net)/[a-z0-9][a-z0-9-]{1,61}[a-z0-9]/?$");

    /// <summary>Why a picture address cannot be used, or null when it can. Empty is fine (the website shows a placeholder).</summary>
    public static string? ImagePathProblem(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (AccessKey.IsMatch(path))
            return "This address contains an Azure access key (\"sig=...\"), which would become public. Use the address without the \"?\" and everything after it.";
        if (HttpsUrl.IsMatch(path) || (RelativePath.IsMatch(path) && !path.Contains(".."))) return null;
        return "Use a full https:// address (for example from Azure Blob Storage), or leave it empty for the placeholder.";
    }

    /// <summary>Empty is fine (the button is hidden). Otherwise a full https:// address.</summary>
    public static bool LinkOk(string? url) =>
        string.IsNullOrWhiteSpace(url) || HttpsUrl.IsMatch(url.Trim());

    public const string LinkMessage = "Use a full https:// address, or leave it empty to hide the button.";

    /// <summary>Empty is fine (the button is hidden). Otherwise the address of a blob container, with no folder, file or
    /// "?..." key after it (the address is copied into the public snapshot files).</summary>
    public static bool ChangelogContainerOk(string? url) =>
        string.IsNullOrWhiteSpace(url) || BlobContainerUrl.IsMatch(url.Trim());

    public const string ChangelogContainerMessage =
        "Use a container address like https://account.blob.core.windows.net/container, or leave it empty to hide the button.";

    // GitHub's own rules: owners use letters, numbers and hyphens; repository names also allow dots and underscores.
    private static readonly Regex RepositoryName = new(@"^[A-Za-z0-9][A-Za-z0-9-]{0,38}/(?!\.{1,2}$)[A-Za-z0-9._-]{1,100}$");

    /// <summary>Turns a pasted GitHub address into "owner/name". Returns the text unchanged when it is something else.</summary>
    public static string? CleanRepository(string? text)
    {
        var value = Clean(text);
        if (value is null) return null;
        value = Regex.Replace(value, @"^https://(www\.)?github\.com/", "", RegexOptions.IgnoreCase).TrimEnd('/');
        return value.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? value[..^4] : value;
    }

    /// <summary>Empty is fine. Otherwise "owner/name".</summary>
    public static bool RepositoryOk(string? repository) => repository is null || RepositoryName.IsMatch(repository);

    public const string RepositoryMessage = "Use the owner and name, like GLUR-DEV/Portfolio-Website, or leave it empty.";

    /// <summary>Lower-case words joined by single hyphens, e.g. "my-project-2".</summary>
    public static readonly Regex Slug = new(@"^[a-z0-9]+(-[a-z0-9]+)*$");

    /// <summary>Trims text; returns null when it is empty.</summary>
    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
