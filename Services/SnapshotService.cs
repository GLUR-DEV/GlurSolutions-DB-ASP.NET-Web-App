using System.Text.Json;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using GlurSolutions.Web.Data;
using GlurSolutions.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace GlurSolutions.Web.Services;

public enum SnapshotOutcome
{
    /// <summary>The website now matches the database.</summary>
    Updated,
    /// <summary>As Updated, but nothing is published and files of unknown projects were left in place (see RefreshAsync).</summary>
    UpdatedWithLeftovers,
    /// <summary>Website updates are switched off for this copy of the app.</summary>
    Off,
    /// <summary>The website could not be updated. The database remembers that it still has to be.</summary>
    Failed
}

/// <summary>Copies the published content to the JSON files in Azure Storage that the website reads.</summary>
public class SnapshotService(AppDbContext db, SiteDataBuilder builder, IConfiguration cfg, IHostEnvironment environment, ILogger<SnapshotService> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // One update at a time: of two saves close together, the one that read the database first could otherwise finish last and
    // put older content back. In memory, so it only works while the app runs as a single instance.
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>Snapshot:Enabled. Off in Development unless it is set, so that trying something out locally can never change
    /// the live website, even when the storage connection string is the live one.</summary>
    public bool IsEnabled => cfg.GetValue<bool?>("Snapshot:Enabled") ?? !environment.IsDevelopment();

    // Created on first use, so a missing setting can never break the admin pages themselves
    private BlobContainerClient? _container;
    private BlobContainerClient Container => _container ??= new BlobContainerClient(
        cfg["Storage:ConnectionString"]
            ?? throw new InvalidOperationException("Storage:ConnectionString is not set."),
        cfg["Snapshot:Container"] is { Length: > 0 } name ? name : "snapshots",
        // Someone is waiting for the page, and other updates wait for this one, so give up sooner than the library's defaults
        new BlobClientOptions { Retry = { MaxRetries = 2, NetworkTimeout = TimeSpan.FromSeconds(20) } });

    /// <summary>Whether the website misses changes that are saved in the database.</summary>
    public async Task<bool> IsOutOfDateAsync(CancellationToken ct = default) =>
        IsEnabled && await db.SiteStates.AnyAsync(s => s.PendingSinceUtc != null, ct);

    public async Task<SnapshotOutcome> RefreshAsync(CancellationToken ct = default)
    {
        if (!IsEnabled) return SnapshotOutcome.Off;

        await OneAtATime.WaitAsync(ct);
        try
        {
            // Read before the content: a change saved while this update runs must stay marked as pending
            var pending = await db.SiteStates.AsNoTracking().Select(s => s.PendingSinceUtc).FirstOrDefaultAsync(ct);

            var outcome = await UploadAllAsync(ct);

            if (pending is not null)
                await db.SiteStates.Where(s => s.PendingSinceUtc == pending)
                    .ExecuteUpdateAsync(set => set.SetProperty(s => s.PendingSinceUtc, (DateTime?)null), ct);
            return outcome;
        }
        finally { OneAtATime.Release(); }
    }

    // For admin saves: a storage problem must never make an edit look like it failed
    public async Task<SnapshotOutcome> TryRefreshAsync()
    {
        try { return await RefreshAsync(); }
        catch (Exception ex) { log.LogWarning(ex, "Snapshot refresh failed"); return SnapshotOutcome.Failed; }
    }

    private async Task<SnapshotOutcome> UploadAllAsync(CancellationToken ct)
    {
        var technologies = await builder.GetTechnologiesAsync(ct);
        var projects = await builder.GetProjectsAsync(ct);

        await UploadAsync("technologies.json", technologies, ct);

        var keep = new HashSet<string>();
        foreach (var card in projects)
        {
            var detail = await builder.GetProjectAsync(card.Slug, ct);
            if (detail is null) continue;

            var name = FileName(card.Slug);
            keep.Add(name);
            await UploadAsync(name, detail, ct);
        }

        // After the project files, so the list never links to a project whose file is not there yet
        await UploadAsync("projects.json", projects, ct);

        // Remove snapshots for projects that were unpublished, renamed or deleted. With nothing published this would empty the
        // website, which is also what an empty or wrong database looks like: then only projects this database knows are removed.
        var known = keep.Count > 0 ? null
            : (await db.Projects.Select(p => p.Slug).ToListAsync(ct)).Select(FileName).ToHashSet();
        var leftovers = 0;
        await foreach (var blob in Container.GetBlobsAsync(BlobTraits.None, BlobStates.None, "project-", ct))
        {
            if (keep.Contains(blob.Name)) continue;
            if (known is null || known.Contains(blob.Name))
                await Container.DeleteBlobIfExistsAsync(blob.Name, cancellationToken: ct);
            else leftovers++;
        }
        if (leftovers == 0) return SnapshotOutcome.Updated;
        log.LogWarning("No projects are published, so {Count} files of unknown projects were left in the snapshots container.", leftovers);
        return SnapshotOutcome.UpdatedWithLeftovers;
    }

    private static string FileName(string slug) => $"project-{slug}.json";

    private Task UploadAsync<T>(string name, T data, CancellationToken ct) =>
        Container.GetBlobClient(name).UploadAsync(
            BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(data, Json)),
            new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders
                {
                    ContentType = "application/json",
                    CacheControl = "no-cache"
                }
            }, ct);
}
