using GlurSolutions.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace GlurSolutions.Web.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Technology> Technologies => Set<Technology>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectTechnology> ProjectTechnologies => Set<ProjectTechnology>();
    public DbSet<Slideshow> Slideshows => Set<Slideshow>();
    public DbSet<Slide> Slides => Set<Slide>();
    public DbSet<ProjectNote> ProjectNotes => Set<ProjectNote>();
    public DbSet<ProjectHighlight> ProjectHighlights => Set<ProjectHighlight>();
    public DbSet<ProjectMilestone> ProjectMilestones => Set<ProjectMilestone>();
    public DbSet<HighlightDraft> HighlightDrafts => Set<HighlightDraft>();
    public DbSet<SiteState> SiteStates => Set<SiteState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Technology>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(40).IsRequired();
            e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.Label).HasMaxLength(60).IsRequired();
        });

        modelBuilder.Entity<Project>(e =>
        {
            e.Property(x => x.Slug).HasMaxLength(80).IsRequired();
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.Title).HasMaxLength(120).IsRequired();
            e.Property(x => x.ShortDescription).HasMaxLength(300).IsRequired();
            e.Property(x => x.Summary).HasMaxLength(1000);
            e.Property(x => x.CoverImagePath).HasMaxLength(260);
            e.Property(x => x.CoverAlt).HasMaxLength(200);
            e.Property(x => x.Role).HasMaxLength(120);
            e.Property(x => x.Tools).HasMaxLength(200);
            e.Property(x => x.Timeframe).HasMaxLength(80);
            e.Property(x => x.Repository).HasMaxLength(140);
            e.Property(x => x.ShowLegacySlideshow).HasDefaultValue(true);   // projects that already exist keep their slideshow
            e.HasIndex(x => new { x.IsPublished, x.SortOrder });   // the landing page query
        });

        // Many-to-many: deleting a project removes its links, but a technology that is still used can't be deleted
        modelBuilder.Entity<ProjectTechnology>(e =>
        {
            e.HasKey(x => new { x.ProjectId, x.TechnologyId });
            e.HasOne(x => x.Project).WithMany(p => p.ProjectTechnologies)
                .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Technology).WithMany(t => t.ProjectTechnologies)
                .HasForeignKey(x => x.TechnologyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Slideshow>(e =>
        {
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);   // stored as text: "Process", "Improvement"
            e.Property(x => x.Heading).HasMaxLength(120).IsRequired();
            e.HasOne(x => x.Project).WithMany(p => p.Slideshows)
                .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Slide>(e =>
        {
            e.Property(x => x.StageLabel).HasMaxLength(60).IsRequired();
            e.Property(x => x.Title).HasMaxLength(120).IsRequired();
            e.Property(x => x.Caption).HasMaxLength(600).IsRequired();
            e.Property(x => x.ImagePath).HasMaxLength(260);
            e.Property(x => x.ImageAlt).HasMaxLength(200);
            e.HasOne(x => x.Slideshow).WithMany(s => s.Slides)
                .HasForeignKey(x => x.SlideshowId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProjectNote>(e =>
        {
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);   // "Feedback", "Improved"
            e.Property(x => x.Heading).HasMaxLength(80).IsRequired();
            e.Property(x => x.Body).HasMaxLength(400).IsRequired();
            e.HasOne(x => x.Project).WithMany(p => p.Notes)
                .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProjectHighlight>(e =>
        {
            e.Property(x => x.Area).HasMaxLength(40).IsRequired();
            e.Property(x => x.Version).HasMaxLength(20).IsRequired();
            e.Property(x => x.Title).HasMaxLength(120).IsRequired();
            e.Property(x => x.Problem).HasMaxLength(400).IsRequired();
            e.Property(x => x.Fix).HasMaxLength(400).IsRequired();
            e.Property(x => x.Result).HasMaxLength(300);
            e.Property(x => x.Skills).HasMaxLength(200);
            e.Property(x => x.LinkUrl).HasMaxLength(500);
            e.Property(x => x.Key).HasMaxLength(20);
            e.Property(x => x.ImagePath).HasMaxLength(260);
            e.Property(x => x.ImageFullPath).HasMaxLength(260);
            e.Property(x => x.ImageAlt).HasMaxLength(200);
            e.Property(x => x.BeforeImagePath).HasMaxLength(260);
            e.Property(x => x.BeforeImageFullPath).HasMaxLength(260);
            e.Property(x => x.BeforeImageAlt).HasMaxLength(200);
            e.Property(x => x.BeforeVersion).HasMaxLength(20);
            e.HasOne(x => x.Project).WithMany(p => p.Highlights)
                .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProjectMilestone>(e =>
        {
            e.Property(x => x.Version).HasMaxLength(20).IsRequired();
            e.Property(x => x.Text).HasMaxLength(200).IsRequired();
            e.HasOne(x => x.Project).WithMany(p => p.Milestones)
                .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HighlightDraft>(e =>
        {
            e.HasKey(x => x.ProjectId);   // at most one per project
            e.Property(x => x.ProjectId).ValueGeneratedNever();
            e.Property(x => x.BlobName).HasMaxLength(400);
            e.Property(x => x.ContentJson).IsRequired();
            e.HasOne(x => x.Project).WithOne(p => p.HighlightDraft)
                .HasForeignKey<HighlightDraft>(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SiteState>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasData(new SiteState { Id = SiteState.OnlyId });
        });
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await UpdateProjectDatesAsync(cancellationToken);
        MarkWebsiteOutOfDate();
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // Keeps Project.UpdatedUtc current whenever a project, or anything on its page, is added, changed or removed.
    // Highlight drafts do not count, because they are not on the page yet.
    private async Task UpdateProjectDatesAsync(CancellationToken ct)
    {
        var changed = ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();
        var projectIds = changed.Select(e => e.Entity switch
        {
            ProjectNote x => x.ProjectId,
            Slideshow x => x.ProjectId,
            ProjectHighlight x => x.ProjectId,
            ProjectMilestone x => x.ProjectId,
            ProjectTechnology x => x.ProjectId,
            _ => 0
        }).Where(id => id > 0).Distinct().ToList();
        var slideshowIds = changed.Select(e => e.Entity).OfType<Slide>().Select(s => s.SlideshowId).Where(id => id > 0).Distinct().ToList();

        var projects = changed.Select(e => e.Entity).OfType<Project>().ToList();
        if (projectIds.Count + slideshowIds.Count > 0)
            projects.AddRange(await Projects
                .Where(p => projectIds.Contains(p.Id) || p.Slideshows.Any(s => slideshowIds.Contains(s.Id))).ToListAsync(ct));

        foreach (var project in projects)
            if (Entry(project).State != EntityState.Deleted) project.UpdatedUtc = DateTime.UtcNow;
    }

    // Saved together with the change itself, so it is remembered even if the app stops before the website is updated.
    // Highlight drafts never reach the website, so they do not count.
    private void MarkWebsiteOutOfDate()
    {
        if (!ChangeTracker.Entries().Any(e => e.Entity is not (HighlightDraft or SiteState)
                && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)) return;

        // The row always exists (its migration adds it), so there is no need to read it first
        var state = ChangeTracker.Entries<SiteState>().FirstOrDefault() ?? Attach(new SiteState { Id = SiteState.OnlyId });
        state.Entity.PendingSinceUtc = DateTime.UtcNow;
        state.Property(s => s.PendingSinceUtc).IsModified = true;
    }
}
