using System;
using System.IO;
using System.Reflection;
using System.Text;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Ui;

// SPT's ModValidator rejects loose .js and .ts files in mod folders.
// Serve the SPA bundles from EmbeddedResource entries in the server DLL.
internal static class EmbeddedWebAssets
{
    private const string CssResourceName = "NyxRaidCompanion.Web.app.css";
    private const string JsResourceName = "NyxRaidCompanion.Web.app.js";
    private const string CssContentType = "text/css; charset=utf-8";
    private const string JsContentType = "application/javascript; charset=utf-8";
    private const int HashPrefixLength = 16;

    private static readonly Assembly ResourceAssembly = typeof(EmbeddedWebAssets).Assembly;

    private static readonly Lazy<AssetPayload> CssAsset = new(
        () => LoadAsset(CssResourceName, CssContentType));

    private static readonly Lazy<AssetPayload> JsAsset = new(
        () => LoadAsset(JsResourceName, JsContentType));

    private static readonly Lazy<string> CombinedBundleVersion = new(ComputeBundleVersion);

    private static readonly Lazy<string> HtmlShell = new(BuildHtmlShell);

    internal static string BundleVersion => CombinedBundleVersion.Value;

    internal static string RenderHtmlShell() => HtmlShell.Value;

    internal static (ReadOnlyMemory<byte> Bytes, string ETag, string ContentType) TryGetCss()
    {
        var asset = CssAsset.Value;
        return (asset.Bytes, asset.ETag, asset.ContentType);
    }

    internal static (ReadOnlyMemory<byte> Bytes, string ETag, string ContentType) TryGetJs()
    {
        var asset = JsAsset.Value;
        return (asset.Bytes, asset.ETag, asset.ContentType);
    }

    private static AssetPayload LoadAsset(string resourceName, string contentType)
    {
        using var stream = ResourceAssembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return new AssetPayload(ReadOnlyMemory<byte>.Empty, string.Empty, string.Empty, contentType);
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var bytes = buffer.ToArray();
        var hashPrefix = ComputeHashPrefix(bytes);
        var etag = $"\"{hashPrefix}\"";

        return new AssetPayload(bytes, hashPrefix, etag, contentType);
    }

    private static string ComputeBundleVersion()
    {
        var combined = $"{CssAsset.Value.HashPrefix}:{JsAsset.Value.HashPrefix}";
        return ComputeHashPrefix(Encoding.UTF8.GetBytes(combined));
    }

    private const string InlineFaviconHref =
        "data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'%3E%3Crect width='32' height='32' rx='5' fill='%23171a17' stroke='%23c5b38a' stroke-width='2'/%3E%3Ctext x='16' y='21' text-anchor='middle' font-family='monospace' font-weight='800' font-size='12' fill='%23c5b38a'%3ENRC%3C/text%3E%3C/svg%3E";

    private static string BuildHtmlShell()
    {
        var cssVersion = CssAsset.Value.HashPrefix;
        var jsVersion = JsAsset.Value.HashPrefix;

        return $$"""
            <!doctype html>
            <html lang="en">
            <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1" />
            <title>Nyx Raid Companion — Raid Board</title>
            <link rel="icon" type="image/svg+xml" href="{{InlineFaviconHref}}" />
            <style>html,body{margin:0;background:#0c0d0c;color:#e8e4d8;}</style>
            <link rel="stylesheet" href="{{RaidBoardRoutes.UiRoot}}/assets/app.css?v={{cssVersion}}" />
            </head>
            <body>
            <div id="app"></div>
            <noscript>Enable JavaScript to use Nyx Raid Companion.</noscript>
            <script defer src="{{RaidBoardRoutes.UiRoot}}/assets/app.js?v={{jsVersion}}"></script>
            </body>
            </html>
            """;
    }

    private static string ComputeHashPrefix(byte[] bytes)
        => Sha256Hex.ComputePrefix(bytes, HashPrefixLength);

    private sealed record AssetPayload(
        ReadOnlyMemory<byte> Bytes,
        string HashPrefix,
        string ETag,
        string ContentType);
}
