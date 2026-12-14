using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed class TaskFailRuleExtractor
{
    public IReadOnlyList<TaskFailRuleDto> Extract(IReadOnlyList<JsonElement> failRoots)
    {
        if (failRoots.Count == 0)
        {
            return Array.Empty<TaskFailRuleDto>();
        }

        var rules = new List<TaskFailRuleDto>(failRoots.Count);
        foreach (var root in failRoots)
        {
            rules.Add(BuildRule(root));
        }

        return rules;
    }

    private static TaskFailRuleDto BuildRule(JsonElement root)
    {
        var rootConditionType = TaskIndexJsonElementReader.TryGetStringIgnoreCase(root, "conditionType");
        var rootConditionId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(root, "id")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(root, "_id")
            ?? string.Concat("fail::", rootConditionType ?? "unknown");

        if (string.Equals(rootConditionType, "Quest", StringComparison.OrdinalIgnoreCase))
        {
            return new TaskFailRuleDto(
                RootConditionId: rootConditionId,
                RootConditionType: rootConditionType,
                Category: "TaskConsequence",
                TriggerKind: "TaskStatus",
                EffectKind: "FailThisTask",
                EffectScope: "Task",
                TargetTaskId: TaskIndexJsonElementReader.TryGetStringIgnoreCase(root, "target"),
                TargetStatuses: ReadIntArray(root, "status"));
        }

        if (string.Equals(rootConditionType, "CounterCreator", StringComparison.OrdinalIgnoreCase))
        {
            return BuildCounterRule(rootConditionId, rootConditionType, root);
        }

        if (string.Equals(rootConditionType, "TraderStanding", StringComparison.OrdinalIgnoreCase))
        {
            return new TaskFailRuleDto(
                RootConditionId: rootConditionId,
                RootConditionType: rootConditionType,
                Category: "FailRule",
                TriggerKind: "Standing",
                EffectKind: "FailThisTask",
                EffectScope: "Task",
                TraderId: TaskIndexJsonElementReader.TryGetStringIgnoreCase(root, "target"),
                CompareMethod: TaskIndexJsonElementReader.TryGetStringIgnoreCase(root, "compareMethod"),
                Value: TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(root, "value"));
        }

        if (string.Equals(rootConditionType, "LeaveItemAtLocation", StringComparison.OrdinalIgnoreCase))
        {
            return new TaskFailRuleDto(
                RootConditionId: rootConditionId,
                RootConditionType: rootConditionType,
                Category: "FailRule",
                TriggerKind: "Plant",
                EffectKind: "FailThisTask",
                EffectScope: "Task",
                TargetIds: ReadStringTargets(root, "target"),
                ZoneIds: ReadStringValues(root, "zoneId"));
        }

        return new TaskFailRuleDto(
            RootConditionId: rootConditionId,
            RootConditionType: rootConditionType,
            Category: "FailRule",
            TriggerKind: NormalizeTriggerKind(rootConditionType),
            EffectKind: "Unknown",
            EffectScope: "Unknown",
            TargetIds: ReadStringTargets(root, "target"),
            TargetStatuses: ReadIntArray(root, "status"),
            TraderId: TaskIndexJsonElementReader.TryGetStringIgnoreCase(root, "traderId")
                ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(root, "target"),
            CompareMethod: TaskIndexJsonElementReader.TryGetStringIgnoreCase(root, "compareMethod"),
            Value: TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(root, "value"));
    }

    private static TaskFailRuleDto BuildCounterRule(string rootConditionId, string? rootConditionType, JsonElement root)
    {
        var childTypes = new List<string>();
        var genericTargetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var killTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var killBotRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exitStatuses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var locationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var zoneIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? traderId = null;
        string? compareMethod = null;
        double? value = null;

        if (TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(root, "counter", out var counter)
            && TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(counter, "conditions", out var conditions)
            && conditions.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in conditions.EnumerateArray())
            {
                if (child.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var childType = TaskIndexJsonElementReader.TryGetStringIgnoreCase(child, "conditionType") ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(childType))
                {
                    childTypes.Add(childType);
                }

                var targets = ReadStringTargets(child, "target");
                switch (childType)
                {
                    case "Kills":
                        foreach (var target in targets)
                        {
                            killTargets.Add(target);
                        }

                        foreach (var botRole in ReadStringValues(child, "savageRole"))
                        {
                            killBotRoles.Add(botRole);
                        }
                        break;

                    case "Location":
                        foreach (var target in targets)
                        {
                            locationIds.Add(target);
                        }
                        break;

                    case "VisitPlace":
                        foreach (var visitTarget in targets)
                        {
                            zoneIds.Add(visitTarget);
                        }
                        break;

                    case "UseItem":
                    case "ArenaGameMode":
                    case "ArenaTeam":
                        foreach (var target in targets)
                        {
                            genericTargetIds.Add(target);
                        }
                        break;
                }

                foreach (var zoneId in ReadStringValues(child, "zoneId"))
                {
                    zoneIds.Add(zoneId);
                }

                if (TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(child, "status", out var statusElement)
                    && statusElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var status in statusElement.EnumerateArray())
                    {
                        if (status.ValueKind == JsonValueKind.String)
                        {
                            var valueText = status.GetString();
                            if (!string.IsNullOrWhiteSpace(valueText))
                            {
                                exitStatuses.Add(valueText!);
                            }
                        }
                    }
                }

                if (string.Equals(childType, "TraderStanding", StringComparison.OrdinalIgnoreCase))
                {
                    traderId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(child, "target") ?? traderId;
                    compareMethod = TaskIndexJsonElementReader.TryGetStringIgnoreCase(child, "compareMethod") ?? compareMethod;
                    value ??= TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(child, "value");
                }

                value ??= TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(child, "value");
                compareMethod ??= TaskIndexJsonElementReader.TryGetStringIgnoreCase(child, "compareMethod");
            }
        }

        var oneSessionOnly = TryGetBool(root, "oneSessionOnly");
        var resetsOnConditionFailed = TryGetBool(root, "isResetOnConditionFailed");
        var completedProgressPersists = TryGetBool(root, "doNotResetIfCounterCompleted");
        var rawThreshold = TaskIndexJsonElementReader.TryGetIntIgnoreCase(root, "value");
        if (rawThreshold is null
            && TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(root, "value") is { } rawDoubleThreshold
            && rawDoubleThreshold > 1
            && Math.Abs(rawDoubleThreshold - Math.Round(rawDoubleThreshold)) < 1e-9)
        {
            rawThreshold = (int)Math.Round(rawDoubleThreshold);
        }

        var counterThreshold = rawThreshold is > 1 ? rawThreshold : null;

        var effectKind = "FailThisTask";
        var effectScope = "Task";
        if (oneSessionOnly == true)
        {
            effectKind = "InvalidateRaidAttempt";
            effectScope = "RaidAttempt";
        }
        else if (resetsOnConditionFailed == true)
        {
            effectKind = "ResetProgress";
            effectScope = "Objective";
        }

        return new TaskFailRuleDto(
            RootConditionId: rootConditionId,
            RootConditionType: rootConditionType,
            Category: "FailRule",
            TriggerKind: DetermineCounterTriggerKind(childTypes),
            EffectKind: effectKind,
            EffectScope: effectScope,
            TriggerConditionTypes: childTypes.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            TargetIds: genericTargetIds.ToList(),
            KillTargets: killTargets.ToList(),
            KillBotRoles: killBotRoles.ToList(),
            ExitStatuses: exitStatuses.ToList(),
            LocationIds: locationIds.ToList(),
            ZoneIds: zoneIds.ToList(),
            TraderId: traderId,
            CompareMethod: compareMethod,
            Value: value,
            OneSessionOnly: oneSessionOnly,
            IsResetOnConditionFailed: resetsOnConditionFailed,
            DoNotResetIfCounterCompleted: completedProgressPersists,
            CounterThreshold: counterThreshold);
    }

    private static string DetermineCounterTriggerKind(IReadOnlyList<string> childTypes)
    {
        if (childTypes.Any(t => string.Equals(t, "Kills", StringComparison.OrdinalIgnoreCase)))
        {
            return "Kill";
        }

        if (childTypes.Any(t => string.Equals(t, "ExitStatus", StringComparison.OrdinalIgnoreCase)))
        {
            return "Extract";
        }

        if (childTypes.Any(t => string.Equals(t, "UseItem", StringComparison.OrdinalIgnoreCase)))
        {
            return "UseItem";
        }

        if (childTypes.Any(t => string.Equals(t, "Shots", StringComparison.OrdinalIgnoreCase)))
        {
            return "Shots";
        }

        if (childTypes.Any(t => string.Equals(t, "ArenaMatchPlace", StringComparison.OrdinalIgnoreCase)))
        {
            return "ArenaPlacement";
        }

        if (childTypes.Any(t => string.Equals(t, "TraderStanding", StringComparison.OrdinalIgnoreCase)))
        {
            return "Standing";
        }

        if (childTypes.Any(t => string.Equals(t, "VisitPlace", StringComparison.OrdinalIgnoreCase)))
        {
            return "Visit";
        }

        return "Counter";
    }

    private static string NormalizeTriggerKind(string? conditionType)
        => string.IsNullOrWhiteSpace(conditionType)
            ? "Unknown"
            : conditionType.Trim() switch
            {
                "TraderStanding" => "Standing",
                "LeaveItemAtLocation" => "Plant",
                _ => conditionType.Trim(),
            };

    private static IReadOnlyList<string> ReadStringTargets(JsonElement obj, string propertyName)
    {
        if (!TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(obj, propertyName, out var element))
        {
            return Array.Empty<string>();
        }

        return element.ValueKind switch
        {
            JsonValueKind.String => string.IsNullOrWhiteSpace(element.GetString()) ? Array.Empty<string>() : new[] { element.GetString()! },
            JsonValueKind.Array => element.EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToList(),
            _ => Array.Empty<string>(),
        };
    }

    private static IReadOnlyList<string> ReadStringValues(JsonElement obj, string propertyName)
        => ReadStringTargets(obj, propertyName);

    private static IReadOnlyList<int> ReadIntArray(JsonElement obj, string propertyName)
    {
        if (!TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(obj, propertyName, out var element))
        {
            return Array.Empty<int>();
        }

        var values = new List<int>();
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var n))
                {
                    values.Add(n);
                }
                else if (item.ValueKind == JsonValueKind.String && int.TryParse(item.GetString(), out var parsed))
                {
                    values.Add(parsed);
                }
            }
        }

        return values;
    }

    private static bool? TryGetBool(JsonElement obj, string propertyName)
    {
        if (!TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(obj, propertyName, out var element))
        {
            return null;
        }

        return element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => bool.TryParse(element.GetString(), out var parsed) ? parsed : null,
            _ => null,
        };
    }
}
