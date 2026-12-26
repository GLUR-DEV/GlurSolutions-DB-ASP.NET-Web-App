namespace GlurSolutions.Web.Data.Entities;

/// <summary>One approved highlight on a project page: a problem, how it was fixed and what came of it.
/// Only approved highlights are stored here; anything still being reviewed lives in <see cref="HighlightDraft"/>.</summary>
public class ProjectHighlight
{
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;

    /// <summary>A short id that stays with the highlight while its text is edited, so DevAssist can send new pictures for it.
    /// Empty only on highlights published before v1.11.0; they get one the next time they are published.</summary>
    public string? Key { get; set; }

    /// <summary>The coloured label on the card, e.g. "Security".</summary>
    public string Area { get; set; } = "";

    /// <summary>The release it shipped in, e.g. "1.8.0" (no "v").</summary>
    public string Version { get; set; } = "";

    public string Title { get; set; } = "";
    public string Problem { get; set; } = "";
    public string Fix { get; set; } = "";

    /// <summary>Only filled in when the project's history supports it.</summary>
    public string? Result { get; set; }

    /// <summary>Skill tags, separated by commas.</summary>
    public string? Skills { get; set; }

    /// <summary>The GitHub release, or the commit when that version has no release.</summary>
    public string? LinkUrl { get; set; }

    /// <summary>The "After" picture, or the only one when there was nothing to compare with. This is the close-up shown on
    /// the card. Empty shows a text card with the area label.</summary>
    public string? ImagePath { get; set; }

    /// <summary>The whole screen, shown when a visitor enlarges the picture. Empty enlarges the card's own picture.</summary>
    public string? ImageFullPath { get; set; }
    public string? ImageAlt { get; set; }

    /// <summary>The "Before" picture. Only used together with an "After" picture.</summary>
    public string? BeforeImagePath { get; set; }
    public string? BeforeImageFullPath { get; set; }
    public string? BeforeImageAlt { get; set; }

    /// <summary>The version the "Before" picture shows, e.g. "1.7.2" (no "v").</summary>
    public string? BeforeVersion { get; set; }

    /// <summary>The pictures contain made-up data, so the website shows a "Sample data" note.</summary>
    public bool SampleData { get; set; }

    /// <summary>The lowest number is the lead highlight.</summary>
    public int SortOrder { get; set; }
}
