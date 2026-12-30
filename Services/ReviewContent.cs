using System.Globalization;
using System.Text.RegularExpressions;
using GlurSolutions.Web.Pages.Admin;

namespace GlurSolutions.Web.Services;

/// <summary>Everything on the Highlights page while it is being reviewed. Saved as JSON in HighlightDraft.</summary>
public class ReviewContent
{
    /// <summary>"fresh" (replaces the approved highlights), "changes" (adds to them), or null when started by hand.</summary>
    public string? Mode { get; set; }
    public string? FromVersion { get; set; }
    public string? ToVersion { get; set; }

    /// <summary>Picture files imported into this draft (retaken screenshots), deleted together with the draft.</summary>
    public List<string> PictureFiles { get; set; } = [];

    public List<HighlightRow> Highlights { get; set; } = [];
    public List<MilestoneRow> Milestones { get; set; } = [];
    public SuggestionSet Suggestions { get; set; } = new();

    /// <summary>The addresses of every picture in it, also the ones that are not ticked or not used.</summary>
    public IEnumerable<string?> AllPictures() => Highlights.SelectMany(h => h.PicturePaths.Concat(h.Unused?.PicturePaths ?? []));
}

/// <summary>One or two pictures and everything that describes them: "After" (or the only one), then "Before". Each has a
/// close-up for the card and the whole screen. An address is public (https://...), or "draft:..." for a picture that is still
/// in the private drafts container.</summary>
public class PictureSet
{
    public string? ImagePath { get; set; }
    public string? ImageFullPath { get; set; }
    public string? ImageAlt { get; set; }
    public string? BeforeVersion { get; set; }
    public string? BeforeImagePath { get; set; }
    public string? BeforeImageFullPath { get; set; }
    public string? BeforeImageAlt { get; set; }
    public bool SampleData { get; set; }
    public string? PictureNote { get; set; } // what DevAssist says about them, or why there are none; never published

    public IEnumerable<string?> PicturePaths => [ImagePath, ImageFullPath, BeforeImagePath, BeforeImageFullPath];
    public bool HasPicture => !string.IsNullOrWhiteSpace(ImagePath) || !string.IsNullOrWhiteSpace(BeforeImagePath);

    /// <summary>Swaps picture addresses, for example private ones for the public copies.</summary>
    public void ReplacePictures(Func<string?, string?> change)
    {
        ImagePath = change(ImagePath);
        ImageFullPath = change(ImageFullPath);
        BeforeImagePath = change(BeforeImagePath);
        BeforeImageFullPath = change(BeforeImageFullPath);
    }

    /// <summary>Takes over the pictures of another set and everything that describes them.</summary>
    public void TakePictures(PictureSet from)
    {
        (ImagePath, ImageFullPath, ImageAlt) = (from.ImagePath, from.ImageFullPath, from.ImageAlt);
        (BeforeImagePath, BeforeImageFullPath, BeforeImageAlt) = (from.BeforeImagePath, from.BeforeImageFullPath, from.BeforeImageAlt);
        (BeforeVersion, SampleData, PictureNote) = (from.BeforeVersion, from.SampleData, from.PictureNote);
    }

    /// <summary>Drops what is left over from a picture that was removed.</summary>
    public void TidyPictures()
    {
        if (string.IsNullOrWhiteSpace(ImagePath)) (ImagePath, ImageFullPath, ImageAlt) = (null, null, null);
        if (string.IsNullOrWhiteSpace(BeforeImagePath))
            (BeforeImagePath, BeforeImageFullPath, BeforeImageAlt, BeforeVersion) = (null, null, null, null);
        if (!HasPicture) SampleData = false;
    }
}

public class HighlightRow : PictureSet
{
    public bool Keep { get; set; }
    public bool IsCurrent { get; set; }      // already approved, as opposed to a new suggestion
    public string? Key { get; set; }         // see ProjectHighlight.Key
    public string? Area { get; set; }
    public string? Version { get; set; }
    public string? Title { get; set; }
    public string? Problem { get; set; }
    public string? Fix { get; set; }
    public string? Result { get; set; }
    public string? Skills { get; set; }      // comma separated
    public string? LinkUrl { get; set; }

    public string? Why { get; set; }         // why DevAssist picked it; never published

    /// <summary>Pictures that DevAssist did not find good enough. Never published from here: "Use these pictures" swaps them
    /// with the ones above. Empty (not null) once that is done and there was nothing to swap with, so it can be undone.</summary>
    public PictureSet? Unused { get; set; }

    public bool IsBlank => new[] { Area, Version, Title, Problem, Fix, Result, Skills, LinkUrl, ImagePath, ImageAlt, BeforeImagePath, BeforeImageAlt }
        .All(string.IsNullOrWhiteSpace);

    /// <summary>The text visitors would read, for the sensitive-information check.</summary>
    public IEnumerable<string?> PublicText => [Area, Title, Problem, Fix, Result, Skills, LinkUrl, ImageAlt, BeforeImageAlt];
}

public class MilestoneRow
{
    public bool Keep { get; set; }
    public bool IsCurrent { get; set; }
    public string? Date { get; set; }        // yyyy-MM-dd, as a date box posts it
    public string? Version { get; set; }
    public string? Text { get; set; }

    public bool IsBlank => new[] { Date, Version, Text }.All(string.IsNullOrWhiteSpace);
}

/// <summary>Suggested project details. Each is only applied when its Use box is ticked.</summary>
public class SuggestionSet
{
    public bool UseShortDescription { get; set; }
    public string? ShortDescription { get; set; }
    public bool UseSummary { get; set; }
    public string? Summary { get; set; }
    public bool UseTools { get; set; }
    public string? Tools { get; set; }
    public bool UseTimeframe { get; set; }
    public string? Timeframe { get; set; }

    /// <summary>Skill names suggested by DevAssist, and the ones ticked to be added to the project.</summary>
    public List<string> Skills { get; set; } = [];
    public List<int> AddSkillIds { get; set; } = [];
}

/// <summary>The limits a highlight, milestone or suggestion must meet before it can be published.</summary>
public static partial class HighlightRules
{
    public const int MaxHighlights = 5;
    public const int MaxMilestones = 8;
    public const int MaxTags = 6;

    [GeneratedRegex(@"^\d{1,4}\.\d{1,4}\.\d{1,4}$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    public static bool VersionOk(string? version) => version is not null && VersionPattern().IsMatch(version);

    [GeneratedRegex(@"^[a-z0-9]{6,20}\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    /// <summary>Gives every row a key of its own: new rows, and rows whose key is malformed or already used.</summary>
    public static void EnsureKeys(IEnumerable<HighlightRow> rows)
    {
        var used = new HashSet<string>();
        foreach (var row in rows)
            while (row.Key is null || !KeyPattern().IsMatch(row.Key) || !used.Add(row.Key))
                row.Key = Guid.NewGuid().ToString("N")[..12];
    }

    /// <summary>"v1.8.0" and " 1.8.0 " both become "1.8.0".</summary>
    public static string? CleanVersion(string? version)
    {
        var text = AdminValidation.Clean(version);
        return text is not null && (text[0] is 'v' or 'V') ? text[1..] : text;
    }

    public static bool TryDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static List<string> Tags(string? skills) =>
        (skills ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Every reason this highlight cannot be published yet (empty when it can).</summary>
    public static List<string> Check(HighlightRow row)
    {
        var problems = new List<string>();
        Text(problems, "area", row.Area, 40);
        if (!VersionOk(CleanVersion(row.Version))) problems.Add("Enter the version as three numbers, e.g. 1.8.0.");
        Text(problems, "title", row.Title, 120);
        Text(problems, "problem", row.Problem, 400);
        Text(problems, "fix", row.Fix, 400);
        Text(problems, "result", row.Result, 300, required: false);
        if (Tags(row.Skills) is var tags && (tags.Count > MaxTags || string.Join(", ", tags).Length > 200))
            problems.Add($"Use up to {MaxTags} skill tags, 200 characters in all.");
        if (!AdminValidation.LinkOk(row.LinkUrl) || row.LinkUrl is { Length: > 500 })
            problems.Add("The release link must be a full https:// address, or empty.");

        var hasAfter = !string.IsNullOrWhiteSpace(row.ImagePath);
        var hasBefore = !string.IsNullOrWhiteSpace(row.BeforeImagePath);
        if (hasAfter) Picture(problems, "After", row.ImagePath, row.ImageFullPath, row.ImageAlt);
        if (hasBefore)
        {
            Picture(problems, "Before", row.BeforeImagePath, row.BeforeImageFullPath, row.BeforeImageAlt);
            if (CleanVersion(row.BeforeVersion) is { } before && !VersionOk(before))
                problems.Add("Enter the Before version as three numbers, e.g. 1.7.2, or leave it empty.");
            if (!hasAfter) problems.Add("Add an After picture, or remove the Before one.");
        }
        return problems;
    }

    private static void Picture(List<string> problems, string name, string? path, string? fullPath, string? alt)
    {
        foreach (var address in new[] { path, fullPath })
        {
            if (address is { Length: > 260 }) problems.Add($"The {name} picture's address is too long (max 260 characters).");
            else if (!HighlightStorage.IsDraftPicture(address) && AdminValidation.ImagePathProblem(address) is { } problem)
                problems.Add($"{name} picture: {problem}");
        }
        Text(problems, $"{name} picture's description", alt, 200);
    }

    public static List<string> Check(MilestoneRow row)
    {
        var problems = new List<string>();
        if (!TryDate(row.Date, out _)) problems.Add("Enter a date.");
        if (!VersionOk(CleanVersion(row.Version))) problems.Add("Enter the version as three numbers, e.g. 1.8.0.");
        Text(problems, "sentence", row.Text, 200);
        return problems;
    }

    /// <summary>Only the ticked suggestions are checked.</summary>
    public static List<string> Check(SuggestionSet set)
    {
        var problems = new List<string>();
        if (set.UseShortDescription) Text(problems, "short description", set.ShortDescription, 300);
        if (set.UseSummary) Text(problems, "summary", set.Summary, 1000);
        if (set.UseTools) Text(problems, "tools", set.Tools, 200);
        if (set.UseTimeframe) Text(problems, "timeframe", set.Timeframe, 80);
        return problems;
    }

    private static void Text(List<string> problems, string name, string? value, int max, bool required = true)
    {
        var length = value?.Trim().Length ?? 0;
        if (length == 0 && required) problems.Add($"Enter the {name}.");
        else if (length > max) problems.Add($"The {name} is {length} characters; the limit is {max}.");
    }
}
