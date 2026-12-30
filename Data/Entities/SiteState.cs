namespace GlurSolutions.Web.Data.Entities;

/// <summary>One row (Id 1, added by its migration) that remembers whether the website still has to catch up with the database.</summary>
public class SiteState
{
    public const int OnlyId = 1;

    public int Id { get; set; }

    /// <summary>When content last changed without reaching the website yet. Set by AppDbContext in the same transaction as the
    /// change itself, and emptied by SnapshotService once the website has it. Empty means the website is up to date.</summary>
    public DateTime? PendingSinceUtc { get; set; }
}
