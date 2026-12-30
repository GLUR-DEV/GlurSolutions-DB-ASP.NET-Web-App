using System.Net;
using System.Text.RegularExpressions;
using GlurSolutions.Web.Data;
using GlurSolutions.Web.Data.Entities;
using GlurSolutions.Web.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GlurSolutions.Web.Tests;

/// <summary>
/// The real app with a database of its own in LocalDB (dropped afterwards) and a fake blob store. It runs in an environment
/// called "Testing": user secrets are only read in "Development", so the real storage and account can never be reached.
/// </summary>
public sealed class AdminApp : IAsyncLifetime
{
    private const string Username = "tester";
    private const string Password = "a long test password";
    private const string OriginSecret = "test-origin-secret";
    public const string SnapshotKey = "test-snapshot-key";
    private static readonly string PasswordHash = AdminPasswordHasher.Hash(Password);

    private readonly string _connectionString =
        $@"Server=(localdb)\MSSQLLocalDB;Database=GlurTests_{Guid.NewGuid():N};Trusted_Connection=True;TrustServerCertificate=True";
    private WebApplicationFactory<Program> _factory = null!;

    public FakeBlobStore Storage { get; private set; } = null!;
    public IServiceProvider Services => _factory.Services;

    public async Task InitializeAsync()
    {
        Storage = await FakeBlobStore.StartAsync();
        _factory = With();
        await UseDbAsync(db => db.Database.MigrateAsync());
    }

    public async Task DisposeAsync()
    {
        await UseDbAsync(db => db.Database.EnsureDeletedAsync());
        await _factory.DisposeAsync();
        await Storage.DisposeAsync();
    }

    /// <summary>The same app, database and storage with other settings.</summary>
    public WebApplicationFactory<Program> With(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
            host.UseSetting("Storage:ConnectionString", Storage.ConnectionString);
            host.UseSetting("Storage:PicturesContainerSas", "");
            host.UseSetting("Snapshot:Key", SnapshotKey);
            host.UseSetting("Admin:Username", Username);
            host.UseSetting("Admin:PasswordHash", PasswordHash);
            host.UseSetting("Admin:OriginSecret", OriginSecret);
            foreach (var (key, value) in settings) host.UseSetting(key, value);
        });

    /// <summary>Back to two published projects, each with one note, and a website that matches.</summary>
    public async Task ResetAsync()
    {
        Storage.Reset();
        await UseDbAsync(async db =>
        {
            await db.Projects.ExecuteDeleteAsync();
            await db.Technologies.ExecuteDeleteAsync();
            db.Projects.AddRange(Project("one", 1), Project("two", 2));
            await db.SaveChangesAsync();
            await db.SiteStates.ExecuteUpdateAsync(set => set.SetProperty(s => s.PendingSinceUtc, (DateTime?)null));
        });
    }

    public static Project Project(string slug, int order, bool published = true) => new()
    {
        Slug = slug, Title = $"Project {slug}", ShortDescription = "Short", SortOrder = order, IsPublished = published,
        Notes = [new ProjectNote { Kind = NoteKind.Feedback, Heading = "Heading", Body = "Body", SortOrder = 1 }]
    };

    public async Task<T> UseDbAsync<T>(Func<AppDbContext, Task<T>> use)
    {
        using var scope = Services.CreateScope();
        return await use(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
    public Task UseDbAsync(Func<AppDbContext, Task> use) => UseDbAsync(async db => { await use(db); return true; });

    public Task<int> ProjectIdAsync(string slug) => UseDbAsync(db => db.Projects.Where(p => p.Slug == slug).Select(p => p.Id).SingleAsync());
    public Task<DateTime?> PendingAsync() => UseDbAsync(db => db.SiteStates.Select(s => s.PendingSinceUtc).SingleAsync());

    public static (string, string)[] Login(string password = Password) => [("Input.Username", Username), ("Input.Password", password)];

    /// <summary>A browser that is not signed in, at an address of its own if one is given.</summary>
    public AdminBrowser Open(WebApplicationFactory<Program>? factory = null, string? address = null)
    {
        var client = (factory ?? _factory).CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add(AdminSecurity.OriginHeader, OriginSecret);
        if (address is not null) client.DefaultRequestHeaders.Add("X-Client-Ip", address);
        return new AdminBrowser(client);
    }

    /// <summary>A browser that is signed in.</summary>
    public async Task<AdminBrowser> SignInAsync(WebApplicationFactory<Program>? factory = null)
    {
        var browser = Open(factory);
        var page = await browser.SubmitAsync("/Admin/Login", "/Admin/Login", Login());
        Assert.Contains("Sign out", page);
        return browser;
    }
}

public sealed class AdminBrowser(HttpClient client)
{
    public Task<string> GetAsync(string url) => ReadAsync(client.GetAsync(url));

    /// <summary>Opens a page, submits a form from it, and returns the text of the page that follows.</summary>
    public async Task<string> SubmitAsync(string page, string action, params (string Name, string Value)[] fields)
    {
        return await PostAsync(await GetAsync(page), action, fields);
    }

    /// <summary>Submits a form from a page that was opened earlier, like a tab that stayed open.</summary>
    public Task<string> PostAsync(string openPage, string action, params (string Name, string Value)[] fields) =>
        ReadAsync(SendAsync(openPage, action, fields));

    /// <summary>The same, for when the answer may be an error.</summary>
    public Task<HttpResponseMessage> SendAsync(string openPage, string action, params (string Name, string Value)[] fields)
    {
        var form = fields.Append(("__RequestVerificationToken", Hidden(openPage, "__RequestVerificationToken")))
            .Append(("Stamp", Hidden(openPage, "Stamp"))).Select(f => KeyValuePair.Create(f.Item1, f.Item2));
        return client.PostAsync(action, new FormUrlEncodedContent(form));
    }

    /// <summary>The value of a field on a page.</summary>
    public static string Hidden(string page, string name) =>
        Regex.Match(page, $"name=\"{name}\"[^>]*value=\"([^\"]*)\"").Groups[1].Value;

    private static async Task<string> ReadAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        var text = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.True(response.IsSuccessStatusCode, $"HTTP {(int)response.StatusCode}: {text}");
        return text;
    }
}

[CollectionDefinition("app")]
public class AppCollection : ICollectionFixture<AdminApp>;
