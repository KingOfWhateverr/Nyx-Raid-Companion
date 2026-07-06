using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Traders;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static partial class QuestBoardRenderHelpers
{
    internal static string Html(string? value) => HtmlEscaper.Encode(value);

    internal static string HtmlWithLineBreaks(string? value)
        => HtmlEscaper.Encode(value).Replace("\n", "<br/>");

    internal static string CssSlug(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "none";
        }

        Span<char> buf = stackalloc char[value.Length];
        var n = 0;

        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
            {
                buf[n++] = char.ToLowerInvariant(ch);
                continue;
            }

            if (ch is ' ' or '_' or '-')
            {
                if (n == 0 || buf[n - 1] == '-')
                {
                    continue;
                }

                buf[n++] = '-';
                continue;
            }
        }

        if (n == 0)
        {
            return "none";
        }

        if (buf[n - 1] == '-')
        {
            n--;
        }

        return new string(buf[..n]);
    }

    internal static int TraderUiOrderIndex(string? traderIdOrAlias)
        => TraderIdentityRegistry.GetUiOrderIndex(traderIdOrAlias);

    internal static int LeafCount(IEnumerable<Row> rows)
        => rows.Select(r => r.Objective.ObjectiveId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

    internal static string? FormatStartDelay(int? minSeconds, int? maxSeconds)
    {
        if (!minSeconds.HasValue || !maxSeconds.HasValue)
        {
            return null;
        }

        static int RoundToNearestMinute(int seconds)
        {
            if (seconds <= 0)
            {
                return 0;
            }

            return (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero);
        }

        static string? FmtMinutes(int minutes)
        {
            if (minutes <= 0)
            {
                return null;
            }

            var h = minutes / 60;
            var m = minutes % 60;

            if (h > 0 && m > 0)
            {
                return $"{h}h{m}m";
            }

            if (h > 0)
            {
                return $"{h}h";
            }

            return $"{m}m";
        }

        var minMins = RoundToNearestMinute(minSeconds.Value);
        var maxMins = RoundToNearestMinute(maxSeconds.Value);

        var minTxt = FmtMinutes(minMins);
        var maxTxt = FmtMinutes(maxMins);

        if (minTxt is null && maxTxt is null)
        {
            return null;
        }

        if (minTxt is null)
        {
            return maxTxt;
        }

        if (maxTxt is null)
        {
            return minTxt;
        }

        if (minMins == maxMins)
        {
            return minTxt;
        }

        return $"{minTxt}-{maxTxt}";
    }
}
