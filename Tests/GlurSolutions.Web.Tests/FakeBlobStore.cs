using System.Collections.Concurrent;
using System.Net;
using System.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace GlurSolutions.Web.Tests;

/// <summary>A stand-in for Azure Blob Storage on this computer: upload, list and delete, kept in memory.</summary>
public sealed class FakeBlobStore : IAsyncDisposable
{
    private readonly WebApplication _app;

    /// <summary>Contents by "container/name".</summary>
    public ConcurrentDictionary<string, string> Blobs { get; } = new();
    /// <summary>Every request in the order it arrived, e.g. "PUT snapshots/projects.json".</summary>
    public ConcurrentQueue<string> Requests { get; } = new();
    /// <summary>Refuses everything, like an expired key.</summary>
    public bool Failing { get; set; }
    /// <summary>Runs before each upload is stored.</summary>
    public Func<string, Task>? OnUpload { get; set; }

    public string ConnectionString =>
        $"DefaultEndpointsProtocol=http;AccountName=test;AccountKey=dGVzdA==;BlobEndpoint={_app.Urls.First()}/test;";

    private FakeBlobStore()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        _app = builder.Build();
        _app.Run(HandleAsync);
    }

    public static async Task<FakeBlobStore> StartAsync()
    {
        var store = new FakeBlobStore();
        await store._app.StartAsync();
        return store;
    }

    public void Reset()
    {
        Blobs.Clear();
        Requests.Clear();
        Failing = false;
        OnUpload = null;
    }

    private async Task HandleAsync(HttpContext ctx)
    {
        var name = ctx.Request.Path.Value!["/test/".Length..];
        Requests.Enqueue($"{ctx.Request.Method} {name}");
        ctx.Response.Headers["x-ms-request-id"] = "1";
        ctx.Response.Headers.ETag = "\"1\"";
        ctx.Response.Headers.LastModified = DateTimeOffset.UtcNow.ToString("R");

        if (Failing)
        {
            ctx.Response.Headers["x-ms-error-code"] = "AuthorizationFailure";   // 403 is not retried, so tests stay quick
            ctx.Response.StatusCode = 403;
        }
        else if (ctx.Request.Method == "PUT")
        {
            var body = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
            if (OnUpload is { } hook) await hook(name);
            Blobs[name] = body;
            ctx.Response.StatusCode = 201;
        }
        else if (ctx.Request.Method == "DELETE")
        {
            ctx.Response.StatusCode = Blobs.TryRemove(name, out _) ? 202 : 404;
        }
        else if (ctx.Request.Query["comp"] == "list")
        {
            var start = $"{name}/{ctx.Request.Query["prefix"]}";
            var items = Blobs.Keys.Where(k => k.StartsWith(start, StringComparison.Ordinal)).Order()
                .Select(k => $"<Blob><Name>{SecurityElement.Escape(k[(name.Length + 1)..])}</Name><Properties><BlobType>BlockBlob</BlobType></Properties></Blob>");
            ctx.Response.ContentType = "application/xml";
            await ctx.Response.WriteAsync($"<?xml version=\"1.0\" encoding=\"utf-8\"?><EnumerationResults ContainerName=\"{name}\"><Blobs>{string.Concat(items)}</Blobs><NextMarker /></EnumerationResults>");
        }
        else ctx.Response.StatusCode = 404;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
