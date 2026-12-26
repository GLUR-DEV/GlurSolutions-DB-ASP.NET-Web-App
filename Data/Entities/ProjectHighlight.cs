namespace GlurSolutions.Web.Data.Entities;

/// <summary>One approved highlight on a project page: a problem, how it was fixed and what came of it.
/// Only approved highlights are stored here; anything still being reviewed lives in <see cref="HighlightDraft"/>.</summary>
public class ProjectHighlight
{
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;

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

    /// <summary>Empty shows a text card with the area label.</summary>
    public string? ImagePath { get; set; }
    public string? ImageAlt { get; set; }

    /// <summary>The lowest number is the lead highlight.</summary>
    public int SortOrder { get; set; }
}
