using System;
using System.IO;
using System.Reflection;
using System.Text;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Ui;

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
            <style>html,body{margin:0;background:#0b0e13;color:#e6edf3;}</style>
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
