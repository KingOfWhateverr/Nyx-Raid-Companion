using System;
using System.Net;

namespace NyxsQuestTracker.Server.Web.Rendering;

/// <summary>
/// Centralized HTML escaping helpers for server-rendered pages.
/// </summary>
internal static class HtmlEscaper
{
    /// <summary>
    /// Encodes a value for safe insertion into HTML text/attribute contexts.
    /// Uses the same encoding behavior as <see cref="WebUtility.HtmlEncode(string)"/>.
    /// </summary>
    internal static string Encode(string? value)
        => WebUtility.HtmlEncode(value ?? string.Empty);

    /// <summary>
    /// Encodes a value using the legacy settings-page escaping behavior.
    /// This intentionally does NOT encode apostrophes to preserve historical output.
    /// </summary>
    internal static string EncodeSettingsLegacy(string? value)
    {
        var s = value ?? string.Empty;
        return s
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
    }
}
