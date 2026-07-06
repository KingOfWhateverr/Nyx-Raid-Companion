using System;
using System.Net;

namespace NyxsQuestTracker.Server.Web.Rendering;

internal static class HtmlEscaper
{
    internal static string Encode(string? value)
        => WebUtility.HtmlEncode(value ?? string.Empty);

}
