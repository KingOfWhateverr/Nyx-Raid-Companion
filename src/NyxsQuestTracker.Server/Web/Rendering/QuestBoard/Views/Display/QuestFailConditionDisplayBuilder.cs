using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Display;

internal static class QuestFailConditionDisplayBuilder
{
    internal static IReadOnlyList<QuestBoardFailRuleGroupModel> BuildFailRuleGroups(
        IEnumerable<QuestBranchDto> displayedQuests,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
    {
        var shownQuests = displayedQuests
            .Where(q => !string.IsNullOrWhiteSpace(q.QuestId))
            .GroupBy(q => q.QuestId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        if (shownQuests.Count == 0)
        {
            return Array.Empty<QuestBoardFailRuleGroupModel>();
        }

        var shownQuestIds = shownQuests
            .Select(q => q.QuestId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var consequenceRules = new List<QuestBoardFailRuleModel>();
        var failureRules = new List<QuestBoardFailRuleModel>();
        var seenConsequenceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFailureKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var collapsedPairKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var quest in shownQuests)
        {
            var failTextByRoot = BuildFailTextByRoot(quest.FailConditions, globalLocaleValue);
            foreach (var rule in quest.FailRules ?? Array.Empty<QuestFailRuleDto>())
            {
                var matchingText = failTextByRoot.TryGetValue(rule.RootConditionId, out var resolvedText)
                    ? resolvedText
                    : null;

                if (string.Equals(rule.Category, "QuestConsequence", StringComparison.OrdinalIgnoreCase))
                {
                    if (ShouldCollapseMutualQuestConsequence(quest.QuestId, rule, questById))
                    {
                        var pairKey = BuildQuestPairKey(quest.QuestId, rule.TargetQuestId!);
                        if (collapsedPairKeys.Add(pairKey))
                        {
                            var collapsedModel = BuildMutualQuestConsequenceRuleModel(rule, questById, globalLocaleValue);
                            if (seenConsequenceKeys.Add(RenderFailRuleKey(collapsedModel)))
                            {
                                consequenceRules.Add(collapsedModel);
                            }
                        }

                        continue;
                    }

                    var model = BuildQuestConsequenceRuleModel(rule, questById, globalLocaleValue, matchingText);
                    if (seenConsequenceKeys.Add(RenderFailRuleKey(model)))
                    {
                        consequenceRules.Add(model);
                    }
                }
                else
                {
                    var model = BuildFailureRuleModel(rule, quest, globalLocaleValue, matchingText);
                    if (seenFailureKeys.Add(RenderFailRuleKey(model)))
                    {
                        failureRules.Add(model);
                    }
                }
            }
        }

        foreach (var otherQuest in questById.Values)
        {
            if (shownQuestIds.Contains(otherQuest.QuestId))
            {
                continue;
            }

            foreach (var rule in otherQuest.FailRules ?? Array.Empty<QuestFailRuleDto>())
            {
                if (!string.Equals(rule.Category, "QuestConsequence", StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(rule.TargetQuestId)
                    || !shownQuestIds.Contains(rule.TargetQuestId))
                {
                    continue;
                }

                if (collapsedPairKeys.Contains(BuildQuestPairKey(otherQuest.QuestId, rule.TargetQuestId)))
                {
                    continue;
                }

                var model = BuildOutgoingQuestConsequenceRuleModel(otherQuest, rule, globalLocaleValue);
                if (seenConsequenceKeys.Add(RenderFailRuleKey(model)))
                {
                    consequenceRules.Add(model);
                }
            }
        }

        var groups = new List<QuestBoardFailRuleGroupModel>(2);
        if (consequenceRules.Count > 0)
        {
            groups.Add(new QuestBoardFailRuleGroupModel(consequenceRules));
        }

        if (failureRules.Count > 0)
        {
            groups.Add(new QuestBoardFailRuleGroupModel(failureRules));
        }

        return groups;
    }

    private static QuestBoardFailRuleModel BuildQuestConsequenceRuleModel(
        QuestFailRuleDto rule,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue,
        string? fallbackText)
    {
        var targetQuestName = QuestDisplayNameFormatter.ResolveRelatedQuestName(rule.TargetQuestId, questById, globalLocaleValue);
        var statusText = FormatQuestStatusRequirement(rule.TargetStatuses);
        var primaryText = string.IsNullOrWhiteSpace(targetQuestName)
            ? (fallbackText ?? "This quest has a linked quest failure rule.")
            : $"This quest fails if {targetQuestName} is {statusText}.";

        return new QuestBoardFailRuleModel(
            TriggerBadge: "CHOICE",
            EffectBadge: "FAILS QUEST",
            PrimaryText: primaryText,
            MetaText: null,
            RelatedQuestId: rule.TargetQuestId,
            RelatedQuestLabel: targetQuestName);
    }

    private static QuestBoardFailRuleModel BuildOutgoingQuestConsequenceRuleModel(
        QuestBranchDto affectedQuest,
        QuestFailRuleDto rule,
        Func<string, string?> globalLocaleValue)
    {
        var affectedQuestName = QuestDisplayNameFormatter.ResolveQuestDisplayName(affectedQuest.QuestId, affectedQuest.Title ?? affectedQuest.QuestName, globalLocaleValue);
        var statusText = FormatQuestStatusRequirement(rule.TargetStatuses);
        var primaryText = IsCompletionOnlyRequirement(rule.TargetStatuses)
            ? $"Completing this quest fails {affectedQuestName}."
            : $"If this quest is {statusText}, {affectedQuestName} fails.";

        return new QuestBoardFailRuleModel(
            TriggerBadge: "CHOICE",
            EffectBadge: "FAILS OTHER QUEST",
            PrimaryText: primaryText,
            MetaText: null,
            RelatedQuestId: affectedQuest.QuestId,
            RelatedQuestLabel: affectedQuestName);
    }

    private static QuestBoardFailRuleModel BuildMutualQuestConsequenceRuleModel(
        QuestFailRuleDto rule,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
    {
        var targetQuestName = QuestDisplayNameFormatter.ResolveRelatedQuestName(rule.TargetQuestId, questById, globalLocaleValue);
        var primaryText = string.IsNullOrWhiteSpace(targetQuestName)
            ? "Mutually exclusive with a linked quest."
            : $"Mutually exclusive with {targetQuestName}.";

        return new QuestBoardFailRuleModel(
            TriggerBadge: "CHOICE",
            EffectBadge: "MUTUALLY EXCLUSIVE",
            PrimaryText: primaryText,
            MetaText: null,
            RelatedQuestId: rule.TargetQuestId,
            RelatedQuestLabel: targetQuestName);
    }

    private static bool ShouldCollapseMutualQuestConsequence(
        string currentQuestId,
        QuestFailRuleDto rule,
        IReadOnlyDictionary<string, QuestBranchDto> questById)
    {
        if (string.IsNullOrWhiteSpace(currentQuestId)
            || string.IsNullOrWhiteSpace(rule.TargetQuestId)
            || !IsCompletionOnlyRequirement(rule.TargetStatuses)
            || !questById.TryGetValue(rule.TargetQuestId!, out var targetQuest))
        {
            return false;
        }

        return (targetQuest.FailRules ?? Array.Empty<QuestFailRuleDto>())
            .Any(otherRule => string.Equals(otherRule.Category, "QuestConsequence", StringComparison.OrdinalIgnoreCase)
                && IsCompletionOnlyRequirement(otherRule.TargetStatuses)
                && string.Equals(otherRule.TargetQuestId, currentQuestId, StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildQuestPairKey(string leftQuestId, string rightQuestId)
    {
        if (string.Compare(leftQuestId, rightQuestId, StringComparison.OrdinalIgnoreCase) <= 0)
        {
            return string.Concat(leftQuestId, "|", rightQuestId);
        }

        return string.Concat(rightQuestId, "|", leftQuestId);
    }

    private static QuestBoardFailRuleModel BuildFailureRuleModel(
        QuestFailRuleDto rule,
        QuestBranchDto quest,
        Func<string, string?> globalLocaleValue,
        string? fallbackText)
    {
        var generatedPrimaryText = BuildFailureRulePrimaryText(rule, quest, globalLocaleValue);
        var primaryText = SelectFailureRulePrimaryText(rule, fallbackText, generatedPrimaryText);

        return new QuestBoardFailRuleModel(
            TriggerBadge: QuestBadgeBuilder.FormatTriggerBadge(rule.TriggerKind),
            EffectBadge: QuestBadgeBuilder.FormatEffectBadge(rule.EffectKind),
            PrimaryText: primaryText,
            MetaText: BuildFailureRuleMetaText(rule));
    }

    private static Dictionary<string, string> BuildFailTextByRoot(
        IReadOnlyList<QuestConditionNodeDto>? roots,
        Func<string, string?> globalLocaleValue)
        => QuestBoardViewModelShared.FlattenObjectives(roots)
            .Where(node => !string.IsNullOrWhiteSpace(node.RootConditionId))
            .GroupBy(node => node.RootConditionId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => string.Join("; ", g
                    .Select(node => QuestDisplayNameFormatter.ResolveFailConditionText(node.ConditionText, globalLocaleValue))
                    .Where(text => !string.IsNullOrWhiteSpace(text))
                    .Distinct(StringComparer.OrdinalIgnoreCase)),
                StringComparer.OrdinalIgnoreCase);

    private static string SelectFailureRulePrimaryText(
        QuestFailRuleDto rule,
        string? fallbackText,
        string? generatedPrimaryText)
    {
        var hasFallbackText = !string.IsNullOrWhiteSpace(fallbackText);
        if (hasFallbackText && ShouldPreferFallbackFailureText(rule, fallbackText!))
        {
            return fallbackText!;
        }

        if (!string.IsNullOrWhiteSpace(generatedPrimaryText))
        {
            return generatedPrimaryText!;
        }

        return hasFallbackText ? fallbackText! : "Failure rule";
    }

    private static bool ShouldPreferFallbackFailureText(QuestFailRuleDto rule, string fallbackText)
    {
        if (string.IsNullOrWhiteSpace(fallbackText))
        {
            return false;
        }

        var trimmed = fallbackText.Trim();
        if (trimmed.StartsWith("Counter:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Kills Counter:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!(trimmed.StartsWith("Do not ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("You must not ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Fail if ", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return rule.TriggerKind switch
        {
            "UseItem" => true,
            "Shots" => true,
            "ArenaPlacement" => true,
            _ => false,
        };
    }

    private static string BuildFailureRulePrimaryText(
        QuestFailRuleDto rule,
        QuestBranchDto quest,
        Func<string, string?> globalLocaleValue)
    {
        switch (rule.TriggerKind)
        {
            case "Kill":
                {
                    var targetText = ResolveKillTargetText(rule);
                    return $"Fail if you kill {targetText}{QuestLocationLabelFormatter.BuildFailRuleMapQualifier(quest, rule)}.";
                }
            case "Extract":
                return BuildExtractFailureText(rule.ExitStatuses, QuestLocationLabelFormatter.BuildFailRuleMapQualifier(quest, rule));
            case "Standing":
                return BuildStandingFailureText(rule, globalLocaleValue);
            case "Plant":
                return BuildPlantFailureText(rule, quest, globalLocaleValue);
            case "UseItem":
                return $"Fail if you use a prohibited item{QuestLocationLabelFormatter.BuildFailRuleMapQualifier(quest, rule)}.";
            case "Shots":
                return $"Fail if you fire any prohibited shots{QuestLocationLabelFormatter.BuildFailRuleMapQualifier(quest, rule)}.";
            case "ArenaPlacement":
                return BuildArenaPlacementFailureText(rule);
            case "Visit":
                return $"Fail if the prohibited visit condition is triggered{QuestLocationLabelFormatter.BuildFailRuleMapQualifier(quest, rule)}.";
            case "Counter":
                return $"Fail if the counter-based rule is triggered{QuestLocationLabelFormatter.BuildFailRuleMapQualifier(quest, rule)}.";
            default:
                return string.Empty;
        }
    }

    private static string BuildExtractFailureText(IReadOnlyList<string>? exitStatuses, string mapQualifier)
    {
        if (exitStatuses is null || exitStatuses.Count == 0)
        {
            return $"Fail if you do not survive the raid{mapQualifier}.";
        }

        var statuses = exitStatuses
            .Where(status => !string.IsNullOrWhiteSpace(status))
            .Select(FormatExitStatusLabel)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (statuses.Count == 0)
        {
            return $"Fail if you do not survive the raid{mapQualifier}.";
        }

        if (statuses.All(static status => status is "Killed" or "Left the raid" or "MIA"))
        {
            return $"Fail if you are {QuestIndexBuilder.FormatHumanList(statuses)}{mapQualifier}.";
        }

        return $"Fail if you leave the raid with status {QuestIndexBuilder.FormatHumanList(statuses)}{mapQualifier}.";
    }

    private static string BuildStandingFailureText(QuestFailRuleDto rule, Func<string, string?> globalLocaleValue)
    {
        var traderName = !string.IsNullOrWhiteSpace(rule.TraderId)
            ? QuestDisplayNameFormatter.ResolveTraderDisplayName(rule.TraderId!, globalLocaleValue)
            : "the trader";
        var valueText = rule.Value.HasValue ? FormatRequirementNumber(rule.Value.Value) : "?";
        var compareMethod = NormalizeCompareMethod(rule.CompareMethod);
        var thresholdText = compareMethod switch
        {
            "<" => $"drops below {valueText}",
            "<=" => $"drops to or below {valueText}",
            ">" => $"rises above {valueText}",
            ">=" => $"reaches {valueText} or higher",
            "=" or "==" => $"becomes {valueText}",
            _ => $"meets {compareMethod} {valueText}",
        };

        return $"Fail if {traderName} reputation {thresholdText}.";
    }

    private static string BuildPlantFailureText(
        QuestFailRuleDto rule,
        QuestBranchDto quest,
        Func<string, string?> globalLocaleValue)
    {
        var itemName = TryResolveItemDisplayName(rule.TargetIds is { Count: > 0 } ? rule.TargetIds[0] : null, globalLocaleValue);
        var zoneText = QuestLocationLabelFormatter.ResolveZoneDisplayText(rule.ZoneIds is { Count: > 0 } ? rule.ZoneIds[0] : null);
        var mapQualifier = QuestLocationLabelFormatter.BuildFailRuleMapQualifier(quest, rule);

        if (!string.IsNullOrWhiteSpace(zoneText) && !string.IsNullOrWhiteSpace(itemName))
        {
            if (itemName.Contains("marker", StringComparison.OrdinalIgnoreCase))
            {
                return $"Fail if you mark {zoneText} with {itemName}{mapQualifier}.";
            }

            return $"Fail if you place {itemName} at {zoneText}{mapQualifier}.";
        }

        if (!string.IsNullOrWhiteSpace(zoneText))
        {
            return $"Fail if you complete the prohibited plant action at {zoneText}{mapQualifier}.";
        }

        return $"Fail if the prohibited plant action is completed{mapQualifier}.";
    }

    private static string BuildArenaPlacementFailureText(QuestFailRuleDto rule)
    {
        var placeText = rule.Value.HasValue ? FormatOrdinalPlace(rule.Value.Value) : "the required placement";
        var compareMethod = NormalizeCompareMethod(rule.CompareMethod);
        var modeText = rule.TargetIds is { Count: > 0 }
            ? $" in {QuestIndexBuilder.FormatHumanList(rule.TargetIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase))}"
            : string.Empty;

        return compareMethod switch
        {
            ">" => $"Fail if you finish below {placeText}{modeText}.",
            ">=" => $"Fail if you finish {placeText} or worse{modeText}.",
            "<" => $"Fail if you finish above {placeText}{modeText}.",
            "<=" => $"Fail if you finish {placeText} or better{modeText}.",
            _ => $"Fail if the arena placement rule is triggered{modeText}.",
        };
    }

    private static string FormatExitStatusLabel(string status)
        => status.Trim() switch
        {
            "Killed" => "Killed",
            "Left" => "Left the raid",
            "MissingInAction" => "MIA",
            "Runner" => "Run Through",
            "Survived" => "Survived",
            "Transit" => "Transit",
            _ => QuestIndexBuilder.SplitCamelCaseToken(status.Trim()),
        };

    private static string FormatOrdinalPlace(double value)
    {
        var rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        if (rounded <= 0)
        {
            return "the required placement";
        }

        var suffix = (rounded % 100) switch
        {
            11 or 12 or 13 => "th",
            _ => (rounded % 10) switch
            {
                1 => "st",
                2 => "nd",
                3 => "rd",
                _ => "th",
            },
        };

        return string.Concat(rounded.ToString(CultureInfo.InvariantCulture), suffix, " place");
    }

    private static string BuildFailureRuleMetaText(QuestFailRuleDto rule)
    {
        var tags = new List<string>();
        if (rule.OneSessionOnly == true)
        {
            tags.Add("Single raid");
        }

        if (rule.IsResetOnConditionFailed == true)
        {
            tags.Add("Progress resets on fail");
        }

        if (rule.DoNotResetIfCounterCompleted == true)
        {
            tags.Add("Completed progress persists");
        }

        return tags.Count == 0 ? string.Empty : string.Join(" · ", tags);
    }

    private static string FormatQuestStatusRequirement(IReadOnlyList<int>? statuses)
    {
        if (statuses is null || statuses.Count == 0)
        {
            return "in a linked quest state";
        }

        var parts = statuses
            .Distinct()
            .Select(status => status switch
            {
                (int)QuestStatus.Success => "completed",
                (int)QuestStatus.Fail => "failed",
                (int)QuestStatus.FailRestartable => "failed (restartable)",
                (int)QuestStatus.MarkedAsFailed => "marked failed",
                (int)QuestStatus.AvailableForFinish => "ready to turn in",
                (int)QuestStatus.Started => "started",
                _ => $"status {status}"
            })
            .ToList();

        return parts.Count == 1
            ? parts[0]
            : string.Join(" or ", parts);
    }

    private static bool IsCompletionOnlyRequirement(IReadOnlyList<int>? statuses)
        => statuses is { Count: > 0 }
           && statuses.All(status => status == (int)QuestStatus.Success);

    private static string ResolveKillTargetText(QuestFailRuleDto rule)
    {
        var botRoles = (rule.KillBotRoles ?? Array.Empty<string>())
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Select(role => role.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var genericTargetLabel = (rule.KillTargets ?? Array.Empty<string>())
            .Select(QuestIndexBuilder.TryFormatGenericKillTargetLabel)
            .FirstOrDefault(label => !string.IsNullOrWhiteSpace(label));

        if (botRoles.Count == 0)
        {
            return genericTargetLabel ?? "the prohibited target";
        }

        if (botRoles.Count == 1)
        {
            return QuestIndexBuilder.FormatBotRoleLabel(botRoles[0]);
        }

        if (botRoles.All(QuestIndexBuilder.IsBossLikeBotRole))
        {
            return botRoles.Count <= 3
                ? QuestIndexBuilder.FormatHumanList(botRoles.Select(QuestIndexBuilder.FormatBotRoleLabel))
                : "any listed boss target";
        }

        if (botRoles.Count <= 3)
        {
            return QuestIndexBuilder.FormatHumanList(botRoles.Select(QuestIndexBuilder.FormatBotRoleLabel));
        }

        return genericTargetLabel ?? "any prohibited target";
    }

    private static string? TryResolveItemDisplayName(string? itemId, Func<string, string?> globalLocaleValue)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return null;
        }

        var resolved = globalLocaleValue($"{itemId} Name") ?? globalLocaleValue($"{itemId} ShortName");
        return !string.IsNullOrWhiteSpace(resolved) ? resolved : itemId;
    }

    private static string RenderFailRuleKey(QuestBoardFailRuleModel model)
        => string.Concat(
            model.TriggerBadge,
            "|",
            model.EffectBadge,
            "|",
            model.PrimaryText,
            "|",
            model.MetaText);

    private static string NormalizeCompareMethod(string? compareMethod)
        => string.IsNullOrWhiteSpace(compareMethod) ? ">=" : compareMethod.Trim();

    private static string FormatRequirementNumber(double value)
    {
        var rounded = Math.Round(value);
        if (Math.Abs(value - rounded) < 0.000001d)
        {
            return rounded.ToString(CultureInfo.InvariantCulture);
        }

        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
