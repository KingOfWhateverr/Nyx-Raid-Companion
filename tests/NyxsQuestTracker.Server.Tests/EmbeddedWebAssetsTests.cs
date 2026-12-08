using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using NyxsQuestTracker.Server.Web.Endpoints;
using NyxsQuestTracker.Server.Web.Ui;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class EmbeddedWebAssetsTests
{
    [Fact]
    public void RenderHtmlShellReturnsCompactHtml5DocumentWithVersionedBundleUrls()
    {
        var html = EmbeddedWebAssets.RenderHtmlShell();
        var byteCount = Encoding.UTF8.GetByteCount(html);

        Assert.True(byteCount < 2048, $"Expected HTML shell under 2 KB, got {byteCount} bytes.");
        Assert.Contains("/questboard/css/site.css?v=", html, StringComparison.Ordinal);
        Assert.Contains("/questboard/js/app.js?v=", html, StringComparison.Ordinal);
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
    public async Task RenderQuestBoardPageAsyncReturns200HtmlShellWithNoStore()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await QuestBoardUiEndpoints.RenderQuestBoardPageAsync(context);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal("text/html; charset=utf-8", context.Response.ContentType);
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());

        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        Assert.Equal(EmbeddedWebAssets.RenderHtmlShell(), body);
    }

    [Fact]
    public async Task WriteSiteCssAsyncReturns200WithImmutableCacheAnd304OnMatchingETag()
    {
        var expected = EmbeddedWebAssets.TryGetCss();

        var okContext = new DefaultHttpContext();
        okContext.Response.Body = new MemoryStream();
        await QuestBoardUiEndpoints.WriteSiteCssAsync(okContext);

        Assert.Equal(StatusCodes.Status200OK, okContext.Response.StatusCode);
        Assert.Equal("text/css; charset=utf-8", okContext.Response.ContentType);
        Assert.Equal("public, max-age=31536000, immutable", okContext.Response.Headers.CacheControl.ToString());
        Assert.Equal(expected.ETag, okContext.Response.Headers.ETag.ToString());
        Assert.Equal(expected.Bytes.ToArray(), ((MemoryStream)okContext.Response.Body).ToArray());

        var notModifiedContext = new DefaultHttpContext();
        notModifiedContext.Request.Headers.IfNoneMatch = expected.ETag;
        notModifiedContext.Response.Body = new MemoryStream();
        await QuestBoardUiEndpoints.WriteSiteCssAsync(notModifiedContext);

        Assert.Equal(StatusCodes.Status304NotModified, notModifiedContext.Response.StatusCode);
        Assert.Equal(0, notModifiedContext.Response.Body.Length);
    }

    [Fact]
    public async Task WriteScriptAssetAsyncServesAppJsSupports304AndReturns404ForUnknownAsset()
    {
        var expected = EmbeddedWebAssets.TryGetJs();

        var okContext = new DefaultHttpContext();
        okContext.Request.RouteValues["asset"] = "app.js";
        okContext.Response.Body = new MemoryStream();
        await QuestBoardUiEndpoints.WriteScriptAssetAsync(okContext);

        Assert.Equal(StatusCodes.Status200OK, okContext.Response.StatusCode);
        Assert.Equal("application/javascript; charset=utf-8", okContext.Response.ContentType);
        Assert.Equal("public, max-age=31536000, immutable", okContext.Response.Headers.CacheControl.ToString());
        Assert.Equal(expected.ETag, okContext.Response.Headers.ETag.ToString());
        Assert.Equal(expected.Bytes.ToArray(), ((MemoryStream)okContext.Response.Body).ToArray());

        var aliasContext = new DefaultHttpContext();
        aliasContext.Request.Path = "/questboard/assets/app.js";
        aliasContext.Response.Body = new MemoryStream();
        await QuestBoardUiEndpoints.WriteScriptAssetAsync(aliasContext);

        Assert.Equal(StatusCodes.Status200OK, aliasContext.Response.StatusCode);
        Assert.Equal("application/javascript; charset=utf-8", aliasContext.Response.ContentType);

        var notModifiedContext = new DefaultHttpContext();
        notModifiedContext.Request.RouteValues["asset"] = "app.js";
        notModifiedContext.Request.Headers.IfNoneMatch = expected.ETag;
        notModifiedContext.Response.Body = new MemoryStream();
        await QuestBoardUiEndpoints.WriteScriptAssetAsync(notModifiedContext);

        Assert.Equal(StatusCodes.Status304NotModified, notModifiedContext.Response.StatusCode);
        Assert.Equal(0, notModifiedContext.Response.Body.Length);

        var missingContext = new DefaultHttpContext();
        missingContext.Request.RouteValues["asset"] = "unknown.js";
        missingContext.Response.Body = new MemoryStream();
        await QuestBoardUiEndpoints.WriteScriptAssetAsync(missingContext);

        Assert.Equal(StatusCodes.Status404NotFound, missingContext.Response.StatusCode);
        missingContext.Response.Body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(missingContext.Response.Body);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("asset_not_found", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public void ServerBinDirectoryContainsNoJsOrTsFilesOnDisk()
    {
        var repoRoot = FindRepoRoot();
        var serverBin = Path.Combine(repoRoot, "src", "NyxsQuestTracker.Server", "bin");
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
            if (File.Exists(Path.Combine(current.FullName, "NyxsQuestTracker.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Unable to locate NyxsQuestTracker.sln from test base directory.");
    }
}
