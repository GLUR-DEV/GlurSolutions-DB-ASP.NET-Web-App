namespace GlurSolutions.Web.Api;

// The shape of the JSON that SiteDataBuilder produces and SnapshotService uploads to Blob storage.
// The website reads those files; there is no live API any more.

public record TechnologyDto(string Key, string Label);

public record ProjectCardDto(
    string Slug, string Title, string ShortDescription,
    string? CoverImagePath, string? CoverAlt,
    IReadOnlyList<TechnologyDto> Technologies);

public record SlideDto(string StageLabel, string Title, string Caption, string? ImagePath, string? ImageAlt);

public record SlideshowDto(string Kind, string Heading, IReadOnlyList<SlideDto> Slides);

public record NoteDto(string Kind, string Heading, string Body);

public record HighlightDto(
    string Area, string Version, string Title, string Problem, string Fix, string? Result,
    IReadOnlyList<string> Skills, string? LinkUrl,
    string? ImagePath, string? ImageFullPath, string? ImageAlt,                                    // "After", or the only picture
    string? BeforeVersion, string? BeforeImagePath, string? BeforeImageFullPath, string? BeforeImageAlt,
    bool SampleData,
    string? Key);      // not shown; DevAssist uses it to say which highlight new pictures are for

public record MilestoneDto(DateOnly Date, string Version, string Text);

public record ProjectDetailDto(
    string Slug, string Title, string ShortDescription, string? Summary,
    string? CoverImagePath, string? CoverAlt,
    string? Role, string? Tools, string? Timeframe, string? LiveSiteUrl, string? ChangelogUrl, DateTime UpdatedUtc,
    IReadOnlyList<TechnologyDto> Technologies,
    IReadOnlyList<SlideshowDto> Slideshows,
    IReadOnlyList<NoteDto> Notes,
    IReadOnlyList<HighlightDto> Highlights,      // the first one is the lead; empty until the first set is approved
    IReadOnlyList<MilestoneDto> Milestones);     // oldest first
