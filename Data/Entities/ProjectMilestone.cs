namespace GlurSolutions.Web.Data.Entities;

/// <summary>One approved step on a project's timeline. Always shown oldest first.</summary>
public class ProjectMilestone
{
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;

    public DateOnly Date { get; set; }

    /// <summary>E.g. "1.8.0" (no "v").</summary>
    public string Version { get; set; } = "";

    /// <summary>One sentence.</summary>
    public string Text { get; set; } = "";

    /// <summary>Set from the date and version on every save.</summary>
    public int SortOrder { get; set; }
}
