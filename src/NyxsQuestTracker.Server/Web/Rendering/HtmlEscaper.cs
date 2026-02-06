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

}
