namespace GlurSolutions.Web.Data.Entities;

/// <summary>The highlights being reviewed for a project (at most one per project). Never published:
/// publishing copies the ticked parts into the project and deletes this row.</summary>
public class HighlightDraft
{
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;

    /// <summary>The DevAssist file this came from, deleted once the draft is published or discarded.
    /// Empty when the draft was started by hand.</summary>
    public string? BlobName { get; set; }

    public DateTime SavedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>The review page's contents (Services/ReviewContent) as JSON.</summary>
    public string ContentJson { get; set; } = "";
}
