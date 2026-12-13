using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed class QuestFailRuleExtractor
{
    public IReadOnlyList<QuestFailRuleDto> Extract(IReadOnlyList<JsonElement> failRoots)
    {
        if (failRoots.Count == 0)
        {
            return Array.Empty<QuestFailRuleDto>();
        }

        var rules = new List<QuestFailRuleDto>(failRoots.Count);
        foreach (var root in failRoots)
        {
            rules.Add(BuildRule(root));
        }

        return rules;
    }

    private static QuestFailRuleDto BuildRule(JsonElement root)
    {
        var rootConditionType = QuestIndexJsonElementReader.TryGetStringIgnoreCase(root, "conditionType");
        var rootConditionId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(root, "id")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(root, "_id")
            ?? string.Concat("fail::", rootConditionType ?? "unknown");

        if (string.Equals(rootConditionType, "Quest", StringComparison.OrdinalIgnoreCase))
        {
            return new QuestFailRuleDto(
                RootConditionId: rootConditionId,
                RootConditionType: rootConditionType,
                Category: "QuestConsequence",
                TriggerKind: "QuestStatus",
                EffectKind: "FailThisQuest",
                EffectScope: "Quest",
                TargetQuestId: QuestIndexJsonElementReader.TryGetStringIgnoreCase(root, "target"),
                TargetStatuses: ReadIntArray(root, "status"));
        }

        if (string.Equals(rootConditionType, "CounterCreator", StringComparison.OrdinalIgnoreCase))
        {
            return BuildCounterRule(rootConditionId, rootConditionType, root);
        }

        if (string.Equals(rootConditionType, "TraderStanding", StringComparison.OrdinalIgnoreCase))
        {
            return new QuestFailRuleDto(
                RootConditionId: rootConditionId,
                RootConditionType: rootConditionType,
                Category: "FailRule",
                TriggerKind: "Standing",
                EffectKind: "FailThisQuest",
                EffectScope: "Quest",
                TraderId: QuestIndexJsonElementReader.TryGetStringIgnoreCase(root, "target"),
                CompareMethod: QuestIndexJsonElementReader.TryGetStringIgnoreCase(root, "compareMethod"),
                Value: QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(root, "value"));
        }

        if (string.Equals(rootConditionType, "LeaveItemAtLocation", StringComparison.OrdinalIgnoreCase))
        {
            return new QuestFailRuleDto(
                RootConditionId: rootConditionId,
                RootConditionType: rootConditionType,
                Category: "FailRule",
                TriggerKind: "Plant",
                EffectKind: "FailThisQuest",
                EffectScope: "Quest",
                TargetIds: ReadStringTargets(root, "target"),
                ZoneIds: ReadStringValues(root, "zoneId"));
        }

        return new QuestFailRuleDto(
            RootConditionId: rootConditionId,
            RootConditionType: rootConditionType,
            Category: "FailRule",
            TriggerKind: NormalizeTriggerKind(rootConditionType),
            EffectKind: "Unknown",
            EffectScope: "Unknown",
            TargetIds: ReadStringTargets(root, "target"),
            TargetStatuses: ReadIntArray(root, "status"),
            TraderId: QuestIndexJsonElementReader.TryGetStringIgnoreCase(root, "traderId")
                ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(root, "target"),
            CompareMethod: QuestIndexJsonElementReader.TryGetStringIgnoreCase(root, "compareMethod"),
            Value: QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(root, "value"));
    }

    private static QuestFailRuleDto BuildCounterRule(string rootConditionId, string? rootConditionType, JsonElement root)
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

        if (QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(root, "counter", out var counter)
            && QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(counter, "conditions", out var conditions)
            && conditions.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in conditions.EnumerateArray())
            {
                if (child.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var childType = QuestIndexJsonElementReader.TryGetStringIgnoreCase(child, "conditionType") ?? string.Empty;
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

                if (QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(child, "status", out var statusElement)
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
                    traderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(child, "target") ?? traderId;
                    compareMethod = QuestIndexJsonElementReader.TryGetStringIgnoreCase(child, "compareMethod") ?? compareMethod;
                    value ??= QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(child, "value");
                }

                value ??= QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(child, "value");
                compareMethod ??= QuestIndexJsonElementReader.TryGetStringIgnoreCase(child, "compareMethod");
            }
        }

        var oneSessionOnly = TryGetBool(root, "oneSessionOnly");
        var resetsOnConditionFailed = TryGetBool(root, "isResetOnConditionFailed");
        var completedProgressPersists = TryGetBool(root, "doNotResetIfCounterCompleted");

        var effectKind = "FailThisQuest";
        var effectScope = "Quest";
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

        return new QuestFailRuleDto(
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
            DoNotResetIfCounterCompleted: completedProgressPersists);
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
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(obj, propertyName, out var element))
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
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(obj, propertyName, out var element))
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
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(obj, propertyName, out var element))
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
