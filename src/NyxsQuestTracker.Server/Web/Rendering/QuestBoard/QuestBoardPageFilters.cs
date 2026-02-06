using System;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static class QuestBoardPageFilters
{
    internal static (string? trader, string? map, string? progress, string? view, bool hideCompleted, bool hideLocked) Parse(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return (null, null, null, null, true, true);
        }

        try
        {
            // url is usually a relative path like "/questboard?trader=...&map=..."
            var u = new Uri("https://local.invalid" + url);
            var qs = u.Query;
            if (string.IsNullOrEmpty(qs))
            {
                return (null, null, null, null, true, true);
            }

            // Very small parser to avoid extra deps.
            string? trader = null;
            string? map = null;
            string? progress = null;
            string? view = null;
            var hideCompleted = true;
            var hideLocked = true;
            var parts = qs.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                var kv = part.Split('=', 2);
                var k = Uri.UnescapeDataString(kv[0]);
                var v = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
                if (k.Equals("trader", StringComparison.OrdinalIgnoreCase)) trader = v;
                if (k.Equals("map", StringComparison.OrdinalIgnoreCase)) map = v;
                if (k.Equals("view", StringComparison.OrdinalIgnoreCase)) view = v;
                if (k.Equals("progress", StringComparison.OrdinalIgnoreCase)) progress = v;
                if (k.Equals("hideCompleted", StringComparison.OrdinalIgnoreCase)) hideCompleted = ParseBool(v, defaultValue: true);
                if (k.Equals("hideLocked", StringComparison.OrdinalIgnoreCase)) hideLocked = ParseBool(v, defaultValue: true);
            }
            trader = string.IsNullOrWhiteSpace(trader) ? null : trader;
            map = string.IsNullOrWhiteSpace(map) ? null : map;
            view = string.IsNullOrWhiteSpace(view) ? null : view;
            progress = string.IsNullOrWhiteSpace(progress) ? null : progress;

            if (string.Equals(view, "progress", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(progress))
            {
                progress = "items";
            }

            return (trader, map, progress, view, hideCompleted, hideLocked);
        }
        catch
        {
            return (null, null, null, null, true, true);
        }
    }

    private static bool ParseBool(string? value, bool defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        var s = value.Trim();

        if (string.Equals(s, "1", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(s, "on", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(s, "yes", StringComparison.OrdinalIgnoreCase)) return true;

        if (string.Equals(s, "0", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(s, "off", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(s, "no", StringComparison.OrdinalIgnoreCase)) return false;

        return defaultValue;
    }
}
