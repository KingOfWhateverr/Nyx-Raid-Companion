using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Core.Indexing;

public static partial class ConditionFlattener
{
    public static TaskLiveConditionDto? ReadLiveCondition(JsonElement node, string conditionType)
    {
        var type = conditionType.ToUpperInvariant();
        if (type is not (
            "QUEST" or "LEVEL" or "SKILL" or "TRADERLOYALTY" or "TRADERSTANDING" or "HIDEOUTAREA"
            or "PRESTIGELEVEL" or "GLOBALVARIABLEVALUE" or "COMPLETABLEITEM" or "HASITEM"))
        {
            return null;
        }

        var target = type switch
        {
            "SKILL" => TryGetStringList(node, "target") ?? TryGetString(node, "skillName"),
            "HIDEOUTAREA" => TryGetString(node, "areaType") ?? TryGetStringList(node, "target"),
            "TRADERLOYALTY" or "TRADERSTANDING" => TryGetStringList(node, "target") ?? TryGetString(node, "traderId"),
            "COMPLETABLEITEM" => TryGetString(node, "completableItemId") ?? TryGetStringList(node, "target"),
            _ => TryGetStringList(node, "target"),
        };
        var value = TryGetDouble(node, "value") ?? TryGetDouble(node, "loyaltyLevel")
            ?? TryGetDouble(node, "level") ?? TryGetDouble(node, "skillLevel");
        if (!value.HasValue && type is "COMPLETABLEITEM" or "HASITEM")
        {
            value = 1;
        }
        return new TaskLiveConditionDto(
            target,
            value is double threshold && double.IsFinite(threshold) ? threshold : null,
            TryGetString(node, "compareMethod"),
            type == "QUEST" ? ReadTaskStatuses(node) : null);
    }

    public static IReadOnlyList<int>? ReadTaskStatuses(JsonElement node)
    {
        if (!TryGet(node, "status", out var status))
        {
            return null;
        }

        var values = ExtractScalarStringList(status);
        var parsed = new List<int>(values.Count);
        foreach (var value in values)
        {
            if (Enum.TryParse<TaskStatus>(value, ignoreCase: true, out var taskStatus))
            {
                parsed.Add((int)taskStatus);
            }
            else
            {
                return null;
            }
        }

        return parsed.Count == 0 ? null : parsed.Distinct().Order().ToArray();
    }
}
