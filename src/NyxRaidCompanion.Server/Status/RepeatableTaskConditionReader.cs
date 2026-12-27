using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Status;

internal static class RepeatableTaskConditionReader
{
    public static IEnumerable<(PmcDataRepeatableQuest Group, string Category, RepeatableQuest Task)> EnumerateActiveTasks(
        object? pmc)
    {
        var repeatableGroups = ProfileValueReader.GetObject(pmc, "RepeatableQuests");
        if (repeatableGroups is not IEnumerable enumerable)
        {
            yield break;
        }

        foreach (var entry in enumerable)
        {
            if (entry is not PmcDataRepeatableQuest group || group.ActiveQuests is null)
            {
                continue;
            }

            var category = NormalizeCategory(group.Name);
            foreach (var task in group.ActiveQuests)
            {
                if (task is not null)
                {
                    yield return (group, category, task);
                }
            }
        }
    }

    public static string NormalizeCategory(string? groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName))
        {
            return "other";
        }

        var trimmed = groupName.Trim();
        if (string.Equals(trimmed, "Daily", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Daily_icebreaker", StringComparison.OrdinalIgnoreCase))
        {
            return "daily";
        }

        if (string.Equals(trimmed, "Weekly", StringComparison.OrdinalIgnoreCase))
        {
            return "weekly";
        }

        if (string.Equals(trimmed, "Daily_Savage", StringComparison.OrdinalIgnoreCase))
        {
            return "scav";
        }

        return trimmed.ToLowerInvariant();
    }

    public static JsonElement SerializeToJsonElement(object value, JsonUtil? jsonUtil)
    {
        if (jsonUtil is not null)
        {
            var json = jsonUtil.Serialize(value) ?? "null";
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }

        return JsonSerializer.SerializeToElement(value);
    }

    public static (IReadOnlyList<JsonElement> Roots, IReadOnlyList<TaskIndexObjectiveDto> Objectives) FlattenAvailableForFinish(
        RepeatableQuest task,
        JsonUtil? jsonUtil)
    {
        var finishConditions = task.Conditions?.AvailableForFinish;
        if (finishConditions is null || finishConditions.Count == 0)
        {
            return (Array.Empty<JsonElement>(), Array.Empty<TaskIndexObjectiveDto>());
        }

        var roots = new List<JsonElement>(finishConditions.Count);
        foreach (var condition in finishConditions)
        {
            if (condition is null)
            {
                continue;
            }

            roots.Add(SerializeToJsonElement(condition, jsonUtil));
        }

        if (roots.Count == 0)
        {
            return (Array.Empty<JsonElement>(), Array.Empty<TaskIndexObjectiveDto>());
        }

        var unknown = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var objectives = ConditionFlattener.BuildObjectives(roots, unknown);
        return (roots, objectives);
    }

    public static int? TryGetCounterCreatorValue(IReadOnlyList<JsonElement> roots, string rootConditionId)
    {
        if (roots.Count == 0 || string.IsNullOrWhiteSpace(rootConditionId))
        {
            return null;
        }

        for (var i = 0; i < roots.Count; i++)
        {
            var root = roots[i];
            if (root.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = TryGetStringIgnoreCase(root, "id") ?? TryGetStringIgnoreCase(root, "_id");
            if (!string.Equals(id?.Trim(), rootConditionId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (root.TryGetProperty("value", out var valEl)
                && valEl.ValueKind == JsonValueKind.Number
                && valEl.TryGetInt32(out var iv)
                && iv > 0)
            {
                return iv;
            }
        }

        return null;
    }

    private static string? TryGetStringIgnoreCase(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        foreach (var candidate in obj.EnumerateObject())
        {
            if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)
                && candidate.Value.ValueKind == JsonValueKind.String)
            {
                return candidate.Value.GetString();
            }
        }

        return null;
    }
}
