using System.Text;
using Microsoft.AspNetCore.Http;
using NyxRaidCompanion.Server.Web.Endpoints;
using NyxRaidCompanion.Server.Web.Ui;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class EmbeddedWebAssetsTests
{
    [Fact]
    public void RenderHtmlShellReturnsCompactHtml5DocumentWithVersionedBundleUrls()
    {
        var html = EmbeddedWebAssets.RenderHtmlShell();
        var byteCount = Encoding.UTF8.GetByteCount(html);

        Assert.True(byteCount < 2048, $"Expected HTML shell under 2 KB, got {byteCount} bytes.");
        Assert.Contains("<title>Nyx Raid Companion — Raid Board</title>", html, StringComparison.Ordinal);
        Assert.Contains("<noscript>Enable JavaScript to use Nyx Raid Companion.</noscript>", html, StringComparison.Ordinal);
        Assert.Contains("/raidboard/assets/app.css?v=", html, StringComparison.Ordinal);
        Assert.Contains("/raidboard/assets/app.js?v=", html, StringComparison.Ordinal);
        Assert.DoesNotContain("/raidboard/css/site.css", html, StringComparison.Ordinal);
        Assert.DoesNotContain("/raidboard/js/", html, StringComparison.Ordinal);
        Assert.Contains("<div id=\"app\">", html, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(EmbeddedWebAssets.BundleVersion));
    }

    [Fact]
    public void TryGetCssAndJsReturnNonEmptyBytesAndValidETags()
    {
        var css = EmbeddedWebAssets.TryGetCss();
        var js = EmbeddedWebAssets.TryGetJs();

        Assert.False(css.Bytes.IsEmpty);
        Assert.Equal("text/css; charset=utf-8", css.ContentType);
        AssertValidETag(css.ETag);

        Assert.False(js.Bytes.IsEmpty);
        Assert.Equal("application/javascript; charset=utf-8", js.ContentType);
        AssertValidETag(js.ETag);
    }

    [Fact]
    public async Task RenderRaidBoardPageAsyncReturns200HtmlShellWithNoStore()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await RaidBoardUiEndpoints.RenderRaidBoardPageAsync(context);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal("text/html; charset=utf-8", context.Response.ContentType);
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());

        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        Assert.Equal(EmbeddedWebAssets.RenderHtmlShell(), body);
    }

    [Fact]
    public async Task HandleAppCssAsyncReturns200WithImmutableCacheAnd304OnMatchingETag()
    {
        var expected = EmbeddedWebAssets.TryGetCss();

        var okContext = new DefaultHttpContext();
        okContext.Response.Body = new MemoryStream();
        await RaidBoardUiEndpoints.HandleAppCssAsync(okContext);

        Assert.Equal(StatusCodes.Status200OK, okContext.Response.StatusCode);
        Assert.Equal("text/css; charset=utf-8", okContext.Response.ContentType);
        Assert.Equal("public, max-age=31536000, immutable", okContext.Response.Headers.CacheControl.ToString());
        Assert.Equal(expected.ETag, okContext.Response.Headers.ETag.ToString());
        Assert.Equal(expected.Bytes.ToArray(), ((MemoryStream)okContext.Response.Body).ToArray());

        var notModifiedContext = new DefaultHttpContext();
        notModifiedContext.Request.Headers.IfNoneMatch = expected.ETag;
        notModifiedContext.Response.Body = new MemoryStream();
        await RaidBoardUiEndpoints.HandleAppCssAsync(notModifiedContext);

        Assert.Equal(StatusCodes.Status304NotModified, notModifiedContext.Response.StatusCode);
        Assert.Equal(0, notModifiedContext.Response.Body.Length);
    }

    [Fact]
    public async Task HandleAppJsAsyncReturns200WithImmutableCacheAnd304OnMatchingETag()
    {
        var expected = EmbeddedWebAssets.TryGetJs();

        var okContext = new DefaultHttpContext();
        okContext.Response.Body = new MemoryStream();
        await RaidBoardUiEndpoints.HandleAppJsAsync(okContext);

        Assert.Equal(StatusCodes.Status200OK, okContext.Response.StatusCode);
        Assert.Equal("application/javascript; charset=utf-8", okContext.Response.ContentType);
        Assert.Equal("public, max-age=31536000, immutable", okContext.Response.Headers.CacheControl.ToString());
        Assert.Equal(expected.ETag, okContext.Response.Headers.ETag.ToString());
        Assert.Equal(expected.Bytes.ToArray(), ((MemoryStream)okContext.Response.Body).ToArray());

        var notModifiedContext = new DefaultHttpContext();
        notModifiedContext.Request.Headers.IfNoneMatch = expected.ETag;
        notModifiedContext.Response.Body = new MemoryStream();
        await RaidBoardUiEndpoints.HandleAppJsAsync(notModifiedContext);

        Assert.Equal(StatusCodes.Status304NotModified, notModifiedContext.Response.StatusCode);
        Assert.Equal(0, notModifiedContext.Response.Body.Length);
    }

    [Fact]
    public void ServerBinDirectoryContainsNoJsOrTsFilesOnDisk()
    {
        var repoRoot = FindRepoRoot();
        var serverBin = Path.Combine(repoRoot, "src", "NyxRaidCompanion.Server", "bin");
        Assert.True(Directory.Exists(serverBin), $"Expected server bin directory to exist at '{serverBin}'.");

        var disallowedFiles = Directory
            .EnumerateFiles(serverBin, "*", SearchOption.AllDirectories)
            .Where(path =>
            {
                var ext = Path.GetExtension(path);
                return string.Equals(ext, ".js", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".ts", StringComparison.OrdinalIgnoreCase);
            })
            .ToList();

        Assert.Empty(disallowedFiles);
    }

    private static void AssertValidETag(string etag)
    {
        Assert.False(string.IsNullOrWhiteSpace(etag));
        Assert.StartsWith("\"", etag, StringComparison.Ordinal);
        Assert.EndsWith("\"", etag, StringComparison.Ordinal);
        Assert.True(etag.Length > 2);
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "NyxRaidCompanion.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Unable to locate NyxRaidCompanion.sln from test base directory.");
    }
}
