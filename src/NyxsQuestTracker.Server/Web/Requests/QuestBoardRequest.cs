using System;
using System.Linq;
using Microsoft.AspNetCore.Http;

namespace NyxsQuestTracker.Server.Web.Requests;

internal readonly record struct QuestBoardRequest(
    string? Trader,
    string? Map,
    string? View,
    string? Progress,
    bool HideCompleted,
    bool HideLocked,
    bool DenseMode,
    bool ShowObjectiveDetails,
    bool ShowItemObjectives,
    bool GraphCompactMode)
{
    internal static QuestBoardRequest FromQuery(IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);

        return new QuestBoardRequest(
            Trader: ReadString(query, "trader"),
            Map: ReadString(query, "map"),
            View: ReadString(query, "view"),
            Progress: ReadString(query, "progress"),
            HideCompleted: ReadBool(query, true, "hideCompleted"),
            HideLocked: ReadBool(query, true, "hideLocked"),
            DenseMode: ReadBool(query, false, "dense"),
            ShowObjectiveDetails: ReadBool(query, false, "showObjectiveDetails", "objectives"),
            ShowItemObjectives: ReadBool(query, false, "showItemObjectives", "itemObjectives"),
            GraphCompactMode: ReadBool(query, false, "graphCompact"));
    }

    private static string? ReadString(IQueryCollection query, string key)
    {
        var value = query[key].FirstOrDefault()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static bool ReadBool(IQueryCollection query, bool defaultValue, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (!query.TryGetValue(key, out var values))
            {
                continue;
            }

            var value = values.FirstOrDefault();
            return string.IsNullOrWhiteSpace(value)
                ? true
                : ParseBool(value, defaultValue);
        }

        return defaultValue;
    }

    private static bool ParseBool(string? value, bool defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "yes" or "on" => true,
            "0" or "false" or "no" or "off" => false,
            _ => defaultValue,
        };
    }
}
