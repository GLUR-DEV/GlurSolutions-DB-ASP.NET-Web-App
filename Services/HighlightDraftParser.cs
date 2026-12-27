using System.Text.Json;
using System.Text.RegularExpressions;

namespace GlurSolutions.Web.Services;

/// <summary>
/// Reads a draft file written by DevAssist. The format is described in README.md ("Highlight drafts").
/// A draft is rejected when it is malformed, belongs to another repository or names a version that is not in the
/// project's changelogs. Text that is merely too long is let through, because it is quicker to trim on the
/// review page than to run DevAssist again; it cannot be published until it fits.
/// </summary>
public static partial class HighlightDraftParser
{
    public const int SchemaVersion = 1;
    private const int MaxText = 4000;

    private record DraftFile(int Schema, string? Repository, string? Mode, string? FromVersion, string? ToVersion,
        List<DraftHighlight?>? Highlights, List<DraftMilestone?>? Milestones, DraftSuggestions? Suggestions);
    private record DraftHighlight(string? Area, string? Version, string? Title, string? Problem, string? Fix, string? Result,
        List<string?>? Skills, bool HasRelease, string? Commit, string? Why, string? Key, DraftPictures? Pictures);
    private record DraftPictures(DraftPicture? Before, DraftPicture? After, bool SampleData, string? Note, UnusedPictures? Unused);
    private record UnusedPictures(DraftPicture? Before, DraftPicture? After, bool SampleData, string? Reason);
    private record DraftPicture(string? Version, string? Card, string? Full, string? Alt);
    private record DraftMilestone(string? Date, string? Version, string? Text);
    private record DraftSuggestions(string? ShortDescription, string? Summary, string? Tools, string? Timeframe, List<string?>? Skills);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [GeneratedRegex("^[0-9a-f]{7,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex CommitPattern();

    /// <summary>A file of retaken screenshots: only the key and pictures of each highlight are used.</summary>
    public static (List<HighlightRow> Rows, List<string> Problems) ParsePictures(string blobName, string text, string repository, IReadOnlySet<string> versions)
    {
        var (file, problems) = Open(text, repository);
        if (file is null) return ([], problems);
        if (file.Mode != "pictures") problems.Add("The file does not contain retaken pictures.");
        if (file.Highlights is not { Count: > 0 and <= 12 }) problems.Add("The file must have pictures for 1 to 12 highlights.");
        if (problems.Count > 0) return ([], problems);

        var rows = new List<HighlightRow>();
        for (var i = 0; i < file.Highlights!.Count; i++)
        {
            var name = $"Highlight {i + 1}";
            if (file.Highlights[i] is not { Key: not null, Pictures: not null } h) { problems.Add($"{name} has no key or no pictures."); continue; }
            var row = new HighlightRow { Key = h.Key };
            ReadPictures(blobName, name, h.Pictures, row, versions, problems);
            rows.Add(row);
        }
        return problems.Count > 0 ? ([], problems) : (rows, problems);
    }

    private static (DraftFile? File, List<string> Problems) Open(string text, string repository)
    {
        DraftFile? file;
        try { file = JsonSerializer.Deserialize<DraftFile>(text, Json); }
        catch (JsonException) { return (null, ["The file is not valid draft JSON."]); }
        if (file is null) return (null, ["The file is empty."]);
        if (file.Schema != SchemaVersion)
            return (null, [$"The file uses draft format {file.Schema}; this admin reads format {SchemaVersion}."]);
        return (file, string.Equals(file.Repository, repository, StringComparison.OrdinalIgnoreCase)
            ? [] : ["The draft was written for a different repository."]);
    }

    private static void ReadPictures(string blobName, string name, DraftPictures? pictures, HighlightRow row, IReadOnlySet<string> versions, List<string> problems)
    {
        if (pictures is null) return;
        Fill(row, pictures.Before, pictures.After, pictures.SampleData, pictures.Note);
        if (pictures.Unused is { } unused)
        {
            row.Unused = new PictureSet();
            Fill(row.Unused, unused.Before, unused.After, unused.SampleData, unused.Reason);
            if (unused.Before is null && unused.After is null) row.Unused = null;
        }

        void Fill(PictureSet set, DraftPicture? before, DraftPicture? after, bool sampleData, string? note)
        {
            set.PictureNote = Trim(note);
            if (set.PictureNote is { Length: > MaxText }) problems.Add($"{name} has a picture note that is far too long.");
            if (after is not null)
            {
                set.ImagePath = Address(after.Card);
                set.ImageFullPath = after.Full is null ? null : Address(after.Full);
                set.ImageAlt = Alt(after.Alt);
                set.SampleData = sampleData;
            }
            if (before is not null)
            {
                if (after is null) problems.Add($"{name} has a Before picture but no After picture.");
                set.BeforeImagePath = Address(before.Card);
                set.BeforeImageFullPath = before.Full is null ? null : Address(before.Full);
                set.BeforeImageAlt = Alt(before.Alt);
                set.BeforeVersion = HighlightRules.CleanVersion(before.Version);
                if (set.BeforeVersion is { } version && (!HighlightRules.VersionOk(version) || !versions.Contains(version)))
                    problems.Add($"{name} has a Before picture of a version that is not in this project's changelogs.");
            }
        }

        string? Address(string? picture)
        {
            var address = HighlightStorage.DraftPicture(blobName, picture);
            if (address is null) problems.Add($"{name} has a picture without a valid file name.");
            return address;
        }
        string? Alt(string? text)
        {
            if (text is { Length: > MaxText }) problems.Add($"{name} has a picture description that is far too long.");
            return Trim(text);
        }
    }

    public static (ReviewContent? Content, List<string> Problems) Parse(string blobName, string text, string repository, IReadOnlySet<string> versions)
    {
        var (file, problems) = Open(text, repository);
        if (file is null) return (null, problems);
        if (file.Mode is not ("fresh" or "changes"))
            problems.Add("The draft does not say whether it is a fresh draft or changes only.");
        CheckVersion("The draft's first version", file.FromVersion, optional: true);
        CheckVersion("The draft's last version", file.ToVersion, optional: true);

        var highlights = file.Highlights ?? [];
        var milestones = file.Milestones ?? [];
        if (highlights.Count > 12 || milestones.Count > 20) problems.Add("The draft has too many highlights or milestones.");
        if (highlights.Count == 0 && (file.Mode != "changes" || milestones.Count == 0))
            problems.Add("The draft has no highlights.");
        if (problems.Count > 0) return (null, problems);

        var content = new ReviewContent
        {
            Mode = file.Mode,
            FromVersion = HighlightRules.CleanVersion(file.FromVersion),
            ToVersion = HighlightRules.CleanVersion(file.ToVersion)
        };

        for (var i = 0; i < highlights.Count; i++)
        {
            var name = $"Highlight {i + 1}";
            var h = highlights[i];
            if (h is null) { problems.Add($"{name} is empty."); continue; }
            Require(name, "area", h.Area);
            Require(name, "title", h.Title);
            Require(name, "problem", h.Problem);
            Require(name, "fix", h.Fix);
            TooLong(name, h.Area, h.Title, h.Problem, h.Fix, h.Result, h.Why, string.Join(", ", h.Skills ?? []));
            CheckVersion(name, h.Version);
            var commit = Trim(h.Commit)?.ToLowerInvariant();
            if (commit is not null && !CommitPattern().IsMatch(commit)) problems.Add($"{name} has a commit that is not a commit id.");

            var version = HighlightRules.CleanVersion(h.Version);
            var row = new HighlightRow
            {
                Key = h.Key,
                Area = Trim(h.Area), Version = version, Title = Trim(h.Title), Problem = Trim(h.Problem), Fix = Trim(h.Fix),
                Result = Trim(h.Result), Why = Trim(h.Why), Skills = Join(h.Skills),
                // Built here from checked parts, so a draft can never point a link somewhere else
                LinkUrl = h.HasRelease ? $"https://github.com/{repository}/releases/tag/v{version}"
                    : commit is not null ? $"https://github.com/{repository}/commit/{commit}" : null
            };
            ReadPictures(blobName, name, h.Pictures, row, versions, problems);
            content.Highlights.Add(row);
        }
        HighlightRules.EnsureKeys(content.Highlights);

        for (var i = 0; i < milestones.Count; i++)
        {
            var name = $"Milestone {i + 1}";
            var m = milestones[i];
            if (m is null) { problems.Add($"{name} is empty."); continue; }
            Require(name, "sentence", m.Text);
            TooLong(name, m.Text);
            CheckVersion(name, m.Version);
            // A day's grace: DevAssist's computer can be in a time zone ahead of the server
            if (!HighlightRules.TryDate(m.Date, out var date)) problems.Add($"{name} has no valid date (it must look like 2026-12-26).");
            else if (date > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1)) problems.Add($"{name} is dated in the future.");
            content.Milestones.Add(new MilestoneRow
            {
                Keep = i < HighlightRules.MaxMilestones,
                Date = Trim(m.Date), Version = HighlightRules.CleanVersion(m.Version), Text = Trim(m.Text)
            });
        }

        if (file.Suggestions is { } s)
        {
            TooLong("The suggested details", s.ShortDescription, s.Summary, s.Tools, s.Timeframe, string.Join(", ", s.Skills ?? []));
            content.Suggestions = new SuggestionSet
            {
                ShortDescription = Trim(s.ShortDescription), Summary = Trim(s.Summary), Tools = Trim(s.Tools), Timeframe = Trim(s.Timeframe),
                Skills = HighlightRules.Tags(Join(s.Skills))
            };
        }

        return problems.Count > 0 ? (null, problems) : (content, problems);

        void CheckVersion(string name, string? value, bool optional = false)
        {
            var version = HighlightRules.CleanVersion(value);
            if (version is null) { if (!optional) problems.Add($"{name} has no version."); }
            else if (!HighlightRules.VersionOk(version)) problems.Add($"{name} has a version that is not three numbers.");
            else if (!versions.Contains(version)) problems.Add($"{name} names v{version}, which is not in this project's changelogs.");
        }
        void Require(string name, string part, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) problems.Add($"{name} has no {part}.");
        }
        void TooLong(string name, params string?[] values)
        {
            if (values.Any(v => v is { Length: > MaxText })) problems.Add($"{name} is far too long.");
        }
    }

    private static string? Trim(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // A comma inside a name would split it in two
    private static string? Join(List<string?>? names) =>
        Trim(string.Join(", ", (names ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim().Replace(',', ' '))));
}
