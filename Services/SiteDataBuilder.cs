using GlurSolutions.Web.Api;
using GlurSolutions.Web.Data;
using GlurSolutions.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace GlurSolutions.Web.Services;

public class SiteDataBuilder(AppDbContext db)
{
    public Task<List<TechnologyDto>> GetTechnologiesAsync(CancellationToken ct = default) =>
        db.Technologies.AsNoTracking()
            .OrderBy(t => t.SortOrder)
            .Select(t => new TechnologyDto(t.Key, t.Label))
            .ToListAsync(ct);

    public Task<List<ProjectCardDto>> GetProjectsAsync(CancellationToken ct = default) =>
        db.Projects.AsNoTracking()
            .Where(p => p.IsPublished)
            .OrderBy(p => p.SortOrder)
            .Select(p => new ProjectCardDto(
                p.Slug, p.Title, p.ShortDescription, p.CoverImagePath, p.CoverAlt,
                p.ProjectTechnologies
                    .OrderBy(pt => pt.Technology.SortOrder)
                    .Select(pt => new TechnologyDto(pt.Technology.Key, pt.Technology.Label))
                    .ToList()))
            .ToListAsync(ct);

    public Task<ProjectDetailDto?> GetProjectAsync(string slug, CancellationToken ct = default) =>
        db.Projects.AsNoTracking()
            .Where(p => p.IsPublished && p.Slug == slug)
            .Select(p => new ProjectDetailDto(
                p.Slug, p.Title, p.ShortDescription, p.Summary,
                p.CoverImagePath, p.CoverAlt,
                p.Role, p.Tools, p.Timeframe, p.LiveSiteUrl, p.ChangelogUrl, p.UpdatedUtc,
                p.ProjectTechnologies
                    .OrderBy(pt => pt.Technology.SortOrder)
                    .Select(pt => new TechnologyDto(pt.Technology.Key, pt.Technology.Label))
                    .ToList(),
                p.Slideshows
                    // The "Show legacy slideshow" setting only counts while the project has published highlights
                    .Where(s => s.Kind != SlideshowKind.Process || p.ShowLegacySlideshow || !p.Highlights.Any())
                    .OrderBy(s => s.SortOrder)
                    .Select(s => new SlideshowDto(
                        s.Kind.ToString(), s.Heading,
                        s.Slides.OrderBy(sl => sl.SortOrder)
                            .Select(sl => new SlideDto(sl.StageLabel, sl.Title, sl.Caption, sl.ImagePath, sl.ImageAlt))
                            .ToList()))
                    .ToList(),
                p.Notes
                    .OrderBy(n => n.SortOrder)
                    .Select(n => new NoteDto(n.Kind.ToString(), n.Heading, n.Body))
                    .ToList(),
                p.Highlights
                    .OrderBy(h => h.SortOrder)
                    .Select(h => new HighlightDto(
                        h.Area, h.Version, h.Title, h.Problem, h.Fix, h.Result,
                        HighlightRules.Tags(h.Skills), h.LinkUrl,
                        h.ImagePath, h.ImageFullPath, h.ImageAlt,
                        h.BeforeVersion, h.BeforeImagePath, h.BeforeImageFullPath, h.BeforeImageAlt,
                        h.SampleData, h.Key))
                    .ToList(),
                p.Milestones
                    .OrderBy(m => m.SortOrder)
                    .Select(m => new MilestoneDto(m.Date, m.Version, m.Text))
                    .ToList()))
            .AsSplitQuery()
            .FirstOrDefaultAsync(ct);
}