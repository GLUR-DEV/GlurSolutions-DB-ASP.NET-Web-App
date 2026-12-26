using System.Text;
using System.Text.RegularExpressions;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace GlurSolutions.Web.Services;

public record DraftFileInfo(string Name, DateTimeOffset? UploadedUtc)
{
    /// <summary>Retaken screenshots for highlights that are already here, rather than a draft of its own.</summary>
    public bool IsPictureUpdate => HighlightStorage.IsPictureUpdate(Name);
}

/// <summary>
/// The Azure Storage side of the Highlights page: DevAssist's draft files (private container), the list of versions in a
/// project's changelogs, and uploaded pictures (public container).
/// </summary>
public partial class HighlightStorage(IConfiguration cfg, ILogger<HighlightStorage> log)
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

    // ---------- A draft's pictures ----------
    // They sit next to the draft file, in a folder with its name: draft "x.json" has "x/1-after.webp". On the review page a
    // picture is "draft:x/1-after.webp". Only this strict form is accepted, so an address can never reach another folder.

    [GeneratedRegex(@"^[A-Za-z0-9-]{1,80}\z", RegexOptions.CultureInvariant)]
    private static partial Regex DraftNamePattern();
    [GeneratedRegex(@"^[a-z0-9-]{1,60}\.webp\z", RegexOptions.CultureInvariant)]
    private static partial Regex PictureNamePattern();
    [GeneratedRegex(@"^draft:([A-Za-z0-9-]{1,80}/[a-z0-9-]{1,60}\.webp)\z", RegexOptions.CultureInvariant)]
    private static partial Regex DraftPicturePattern();

    public static bool IsPictureUpdate(string? blobName) =>
        blobName?[(blobName.LastIndexOf('/') + 1)..].StartsWith("pictures-", StringComparison.Ordinal) == true;

    public static bool IsDraftPicture(string? address) => address is not null && DraftPicturePattern().IsMatch(address);

    /// <summary>The review page's address for a picture of this draft, or null when one of the names is not allowed.</summary>
    public static string? DraftPicture(string draftBlobName, string? pictureName)
    {
        var draft = Path.GetFileNameWithoutExtension(draftBlobName);
        return pictureName is not null && DraftNamePattern().IsMatch(draft) && PictureNamePattern().IsMatch(pictureName)
            ? $"draft:{draft}/{pictureName}" : null;
    }

    /// <summary>The addresses of the pictures that were uploaded with a draft. Null when storage could not be read.</summary>
    public async Task<HashSet<string>?> ListDraftPicturesAsync(string draftBlobName)
    {
        try
        {
            var found = new HashSet<string>();
            await foreach (var blob in Drafts().GetBlobsAsync(BlobTraits.None, BlobStates.None, PictureFolder(draftBlobName), default))
                if (DraftPicture(draftBlobName, blob.Name[(blob.Name.LastIndexOf('/') + 1)..]) is { } address) found.Add(address);
            return found;
        }
        catch (Exception ex) { log.LogWarning(ex, "A draft's pictures could not be listed"); return null; }
    }

    /// <summary>A picture that is still private. Null when it is missing, too large, not WebP or not readable.</summary>
    public async Task<byte[]?> ReadDraftPictureAsync(string repository, string? address)
    {
        if (address is null || DraftPicturePattern().Match(address) is not { Success: true } match) return null;
        try
        {
            using var download = (await Drafts().GetBlobClient(Folder(repository) + match.Groups[1].Value).DownloadStreamingAsync()).Value;
            if (download.Details.ContentLength > MaxPictureBytes) return null;
            using var buffer = new MemoryStream();
            await download.Content.CopyToAsync(buffer);
            var bytes = buffer.ToArray();
            return IsWebp(bytes) ? bytes : null;
        }
        catch (RequestFailedException ex) when (ex.Status == 404) { return null; }
        catch (Exception ex) { log.LogWarning(ex, "A draft picture could not be read"); return null; }
    }

    private static string PictureFolder(string draftBlobName) => draftBlobName[..^".json".Length] + "/";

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
        try { await Drafts().DeleteBlobIfExistsAsync(blobName); }
        catch (Exception ex) { log.LogWarning(ex, "A highlight draft could not be deleted"); return false; }

        // Its pictures go last: without the draft file nothing points to them, so one left behind is private and harmless
        try
        {
            await foreach (var blob in Drafts().GetBlobsAsync(BlobTraits.None, BlobStates.None, PictureFolder(blobName), default))
                await Drafts().DeleteBlobIfExistsAsync(blob.Name);
        }
        catch (Exception ex) { log.LogWarning(ex, "A draft's pictures could not all be deleted"); }
        return true;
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
