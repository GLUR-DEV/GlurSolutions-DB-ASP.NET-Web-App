using System.Text;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace GlurSolutions.Web.Services;

public record DraftFileInfo(string Name, DateTimeOffset? UploadedUtc);

/// <summary>
/// The Azure Storage side of the Highlights page: DevAssist's draft files (private container), the list of versions in a
/// project's changelogs, and uploaded pictures (public container).
/// </summary>
public class HighlightStorage(IConfiguration cfg, ILogger<HighlightStorage> log)
{
    public const string DraftContainer = "highlight-drafts";
    private const int MaxDraftBytes = 256 * 1024;
    public const int MaxPictureBytes = 3 * 1024 * 1024;

    // Someone is waiting for the page, so give up sooner than the library's defaults (which can take over half a minute)
    private static BlobClientOptions Quick() => new()
    {
        Retry = { MaxRetries = 1, Delay = TimeSpan.FromMilliseconds(400), NetworkTimeout = TimeSpan.FromSeconds(15) }
    };

    private BlobContainerClient Drafts() => new(
        cfg["Storage:ConnectionString"] ?? throw new InvalidOperationException("Storage:ConnectionString is not set."),
        DraftContainer, Quick());

    /// <summary>Draft files are kept in a folder per repository, in lower case: "glur-dev/portfolio-website/".</summary>
    private static string Folder(string repository) => repository.ToLowerInvariant() + "/";

    /// <summary>A draft file's name comes from the browser, so it must sit directly inside the project's own folder.</summary>
    public static bool BelongsTo(string? blobName, string repository) =>
        blobName is not null && blobName.StartsWith(Folder(repository), StringComparison.Ordinal)
        && blobName.EndsWith(".json", StringComparison.Ordinal) && blobName.IndexOf('/', Folder(repository).Length) < 0;

    /// <summary>The drafts waiting for a repository, newest first. Null when storage could not be read.</summary>
    public async Task<List<DraftFileInfo>?> ListDraftsAsync(string repository)
    {
        try
        {
            var files = new List<DraftFileInfo>();
            await foreach (var blob in Drafts().GetBlobsAsync(BlobTraits.None, BlobStates.None, Folder(repository), default))
                if (BelongsTo(blob.Name, repository)) files.Add(new DraftFileInfo(blob.Name, blob.Properties.LastModified));
            return files.OrderByDescending(f => f.UploadedUtc).ToList();
        }
        catch (RequestFailedException ex) when (ex.ErrorCode == BlobErrorCode.ContainerNotFound) { return []; }   // no draft was ever uploaded
        catch (Exception ex) { log.LogWarning(ex, "Highlight drafts could not be listed"); return null; }
    }

    /// <summary>The text of a draft file, or a message saying why it could not be read.</summary>
    public async Task<(string? Text, string? Problem)> ReadDraftAsync(string blobName)
    {
        try
        {
            var blob = Drafts().GetBlobClient(blobName);
            var properties = await blob.GetPropertiesAsync();
            if (properties.Value.ContentLength > MaxDraftBytes) return (null, "The draft file is too large.");
            var download = await blob.DownloadContentAsync();
            return (Encoding.UTF8.GetString(download.Value.Content.ToArray()).TrimStart('\uFEFF'), null);
        }
        catch (RequestFailedException ex) when (ex.Status == 404) { return (null, "That draft is no longer there."); }
        catch (Exception ex) { log.LogWarning(ex, "A highlight draft could not be read"); return (null, "The draft could not be read from Azure. Try again."); }
    }

    /// <summary>False when the file is still there; it then simply shows up in the list again.</summary>
    public async Task<bool> TryDeleteDraftAsync(string blobName)
    {
        try { await Drafts().DeleteBlobIfExistsAsync(blobName); return true; }
        catch (Exception ex) { log.LogWarning(ex, "A highlight draft could not be deleted"); return false; }
    }

    /// <summary>The versions with a CHANGELOG-vX-Y-Z.md file, read the way visitors read them (no key).
    /// Null when the container could not be read.</summary>
    public async Task<HashSet<string>?> ListVersionsAsync(string changelogUrl)
    {
        const string prefix = "CHANGELOG-v";
        try
        {
            var versions = new HashSet<string>();
            var container = new BlobContainerClient(new Uri(changelogUrl.TrimEnd('/')), Quick());
            await foreach (var blob in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, default))
            {
                if (!blob.Name.EndsWith(".md", StringComparison.Ordinal)) continue;
                var version = blob.Name[prefix.Length..^3].Replace('-', '.');
                if (HighlightRules.VersionOk(version)) versions.Add(version);
            }
            return versions;
        }
        catch (Exception ex) { log.LogWarning(ex, "The changelog list could not be read"); return null; }
    }

    // The pictures have their own setting, as they may live in another storage account than the snapshots: the address of
    // the public container followed by a SAS that is only allowed to create files.
    private string? PicturesUrl => cfg["Storage:PicturesContainerSas"];
    public bool CanUploadPictures => !string.IsNullOrWhiteSpace(PicturesUrl);

    /// <summary>Stores a WebP picture under a new random name and returns its public address.</summary>
    public async Task<string?> TryUploadPictureAsync(string slug, byte[] webp)
    {
        try
        {
            var blob = new BlobContainerClient(new Uri(PicturesUrl!), Quick()).GetBlobClient($"highlights/{slug}/{Guid.NewGuid():N}.webp");
            await blob.UploadAsync(BinaryData.FromBytes(webp), new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders { ContentType = "image/webp", CacheControl = "public, max-age=31536000, immutable" },
                Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }   // never overwrite
            });
            return new UriBuilder(blob.Uri) { Query = "" }.Uri.AbsoluteUri;          // without the SAS
        }
        catch (Exception ex)
        {
            // Not the exception itself: its text can include the address, and with it the SAS
            log.LogWarning("A picture could not be uploaded: {Kind} {Code}", ex.GetType().Name, (ex as RequestFailedException)?.ErrorCode);
            return null;
        }
    }

    /// <summary>Checks the file's own first bytes, whatever its name or declared type says.</summary>
    public static bool IsWebp(ReadOnlySpan<byte> file) =>
        file.Length > 16 && file[..4].SequenceEqual("RIFF"u8) && file.Slice(8, 4).SequenceEqual("WEBP"u8);
}
