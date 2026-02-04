using System;
using Microsoft.AspNetCore.Http;

namespace NyxsQuestTracker.Server.Web.Requests;

/// <summary>
/// Parses QuestBoard query parameters from an HTTP request.
/// </summary>
internal static class QuestBoardRequestParser
{
    internal static QuestBoardRequest Parse(HttpContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));

        var q = ctx.Request.Query;
        var trader = Get(q, "trader");
        var map = Get(q, "map");
        var view = Get(q, "view");

        return new QuestBoardRequest(trader, map, view);
    }

    private static string? Get(IQueryCollection q, string key)
    {
        if (!q.TryGetValue(key, out var value))
        {
            return null;
        }

        var s = value.ToString();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }
}
