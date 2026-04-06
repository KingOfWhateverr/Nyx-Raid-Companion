using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Localization;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Traders;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardViewModelShared
{
    internal static Dictionary<string, QuestBranchDto> BuildQuestById(IEnumerable<Row> rows)
        => rows
            .Where(r => r.Quest?.QuestId is not null)
            .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key))
            .Select(g => g.First().Quest)
            .ToDictionary(q => q.QuestId, q => q, StringComparer.OrdinalIgnoreCase);

    internal static Dictionary<string, QuestBranchDto> BuildQuestById(IEnumerable<QuestBranchDto> quests)
        => quests
            .Where(q => !string.IsNullOrWhiteSpace(q.QuestId))
            .GroupBy(q => q.QuestId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToDictionary(q => q.QuestId, q => q, StringComparer.OrdinalIgnoreCase);

    internal static Dictionary<string, List<string>> BuildDependentsByQuestId(
        IReadOnlyDictionary<string, QuestBranchDto> questById)
    {
        var dependentsByQuestId = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in questById.Keys)
        {
            dependentsByQuestId[id] = new List<string>();
        }

        foreach (var quest in questById.Values)
        {
            foreach (var prerequisiteId in quest.PrerequisiteQuestIds ?? Array.Empty<string>())
            {
                if (!questById.ContainsKey(prerequisiteId))
                {
                    continue;
                }

                dependentsByQuestId[prerequisiteId].Add(quest.QuestId);
            }
        }

        return dependentsByQuestId;
    }

    internal static IEnumerable<QuestConditionNodeDto> FlattenObjectives(IReadOnlyList<QuestConditionNodeDto>? roots)
    {
        if (roots is null || roots.Count == 0)
        {
            yield break;
        }

        var stack = new Stack<QuestConditionNodeDto>();
        for (var i = roots.Count - 1; i >= 0; i--)
        {
            stack.Push(roots[i]);
        }

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;

            if (node.Children is null || node.Children.Count == 0)
            {
                continue;
            }

            for (var i = node.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(node.Children[i]);
            }
        }
    }


    internal static IReadOnlyList<string> ResolveQuestLabels(
        IReadOnlyList<string>? questIds,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
        => (questIds ?? Array.Empty<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
            .OrderBy(id => ResolveQuestDisplayName(id, questById[id].Title ?? questById[id].QuestName, globalLocaleValue), StringComparer.OrdinalIgnoreCase)
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .Select(id => ResolveQuestDisplayName(id, questById[id].Title ?? questById[id].QuestName, globalLocaleValue))
            .ToList();

    internal static IReadOnlyList<string> ResolvePrerequisiteLabels(
        QuestBranchDto quest,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
    {
        if (quest.StartRequirements is null || quest.StartRequirements.Count == 0)
        {
            return ResolveQuestLabels(quest.PrerequisiteQuestIds, questById, globalLocaleValue);
        }

        var labels = new List<string>();
        foreach (var requirement in quest.StartRequirements)
        {
            if (requirement is null || string.IsNullOrWhiteSpace(requirement.Kind))
            {
                continue;
            }

            if (requirement.Kind.Equals("Level", StringComparison.OrdinalIgnoreCase)
                && requirement.Value.HasValue)
            {
                var compareMethod = NormalizeCompareMethod(requirement.CompareMethod);
                labels.Add(compareMethod == ">="
                    ? $"Level {FormatRequirementNumber(requirement.Value.Value)}"
                    : $"Level {compareMethod} {FormatRequirementNumber(requirement.Value.Value)}");
                continue;
            }

            if (requirement.Kind.Equals("Quest", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(requirement.QuestId) || !questById.TryGetValue(requirement.QuestId, out var prerequisiteQuest))
                {
                    continue;
                }

                labels.Add(ResolveQuestDisplayName(
                    requirement.QuestId,
                    prerequisiteQuest.Title ?? prerequisiteQuest.QuestName,
                    globalLocaleValue));
                continue;
            }

            if (requirement.Kind.Equals("TraderLoyalty", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(requirement.TraderId)
                && requirement.Value.HasValue)
            {
                var traderName = ResolveTraderDisplayName(requirement.TraderId, globalLocaleValue);
                labels.Add($"{traderName} LL{FormatRequirementNumber(requirement.Value.Value)}");
                continue;
            }

            if (requirement.Kind.Equals("TraderStanding", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(requirement.TraderId)
                && requirement.Value.HasValue)
            {
                var traderName = ResolveTraderDisplayName(requirement.TraderId, globalLocaleValue);
                var compareMethod = NormalizeCompareMethod(requirement.CompareMethod);
                labels.Add($"{traderName} rep {compareMethod} {requirement.Value.Value.ToString("0.00", CultureInfo.InvariantCulture)}");
            }
        }

        return labels
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static IReadOnlyList<QuestRewardDisplayModel> BuildDependentUnlockRewards(
        string questId,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        Func<string, string?> globalLocaleValue)
    {
        if (!dependentsByQuestId.TryGetValue(questId, out var dependentList))
        {
            return Array.Empty<QuestRewardDisplayModel>();
        }

        var sourceQuest = questById.TryGetValue(questId, out var resolvedSourceQuest)
            ? resolvedSourceQuest
            : null;
        var collapseBtrVariantFamilies = sourceQuest is not null
            && CanCollapseBtrVariantFamily(sourceQuest);

        var dependentQuests = dependentList
            .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
            .Select(id => questById[id]);

        var labels = collapseBtrVariantFamilies
            ? dependentQuests
                .GroupBy(GetDependentDisplayDedupKey, StringComparer.Ordinal)
                .OrderBy(g => ResolveQuestDisplayName(g.First().QuestId, g.First().Title ?? g.First().QuestName, globalLocaleValue), StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => ResolveQuestDisplayName(g.First().QuestId, g.First().Title ?? g.First().QuestName, globalLocaleValue))
                .ToList()
            : dependentQuests
                .OrderBy(q => ResolveQuestDisplayName(q.QuestId, q.Title ?? q.QuestName, globalLocaleValue), StringComparer.OrdinalIgnoreCase)
                .ThenBy(q => q.QuestId, StringComparer.OrdinalIgnoreCase)
                .Select(q => ResolveQuestDisplayName(q.QuestId, q.Title ?? q.QuestName, globalLocaleValue))
                .ToList();

        return labels
            .Select(label => new QuestRewardDisplayModel(
                QuestRewardPresentationKind.QuestUnlock,
                RewardBadgeText(QuestRewardPresentationKind.QuestUnlock),
                string.Empty,
                label))
            .ToList();
    }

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

    internal static QuestBoardQuestDetailModel BuildQuestDetail(
        string paneKey,
        string questId,
        string title,
        string traderName,
        int? minLevel,
        bool isEventQuest,
        string? startDelay,
        IReadOnlyList<string> prerequisiteLabels,
        IReadOnlyList<QuestBoardFailRuleGroupModel> failRuleGroups,
        IReadOnlyList<QuestRewardDisplayModel> startingItems,
        IReadOnlyList<QuestBoardQuestObjectiveLineModel> objectives,
        string objectiveProgressSummary,
        IReadOnlyList<QuestRewardDisplayGroupModel> rewardGroups,
        IReadOnlyList<string> statusQuestIds,
        string? btrVariantFamilyKey = null,
        bool isBtrVariantFamilySummary = false,
        bool isBtrVariantFamilyMember = false)
        => new(
            PaneKey: paneKey,
            QuestId: questId,
            Title: title,
            TraderName: traderName,
            MinLevel: minLevel,
            IsEventQuest: isEventQuest,
            StartDelay: startDelay,
            PrerequisiteLabels: prerequisiteLabels,
            FailRuleGroups: failRuleGroups,
            StartingItems: startingItems,
            Objectives: objectives,
            ObjectiveProgressSummary: objectiveProgressSummary,
            RewardGroups: rewardGroups,
            StatusQuestIds: statusQuestIds,
            BtrVariantFamilyKey: btrVariantFamilyKey,
            IsBtrVariantFamilySummary: isBtrVariantFamilySummary,
            IsBtrVariantFamilyMember: isBtrVariantFamilyMember);

    private static string GetDependentDisplayDedupKey(QuestBranchDto dependentQuest)
        => CanCollapseBtrVariantFamily(dependentQuest)
           ? string.Concat("btr-family::", dependentQuest.QuestName)
           : dependentQuest.QuestId;

    private static QuestBoardFailRuleModel BuildQuestConsequenceRuleModel(
        QuestFailRuleDto rule,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue,
        string? fallbackText)
    {
        var targetQuestName = ResolveRelatedQuestName(rule.TargetQuestId, questById, globalLocaleValue);
        var statusText = FormatQuestStatusRequirement(rule.TargetStatuses);
        var primaryText = string.IsNullOrWhiteSpace(targetQuestName)
            ? (fallbackText ?? "This quest has a linked quest failure rule.")
            : $"This quest fails if {targetQuestName} is {statusText}.";

        return new QuestBoardFailRuleModel(
            TriggerBadge: "CHOICE",
            EffectBadge: "FAILS QUEST",
            PrimaryText: primaryText,
            MetaText: null);
    }

    private static QuestBoardFailRuleModel BuildOutgoingQuestConsequenceRuleModel(
        QuestBranchDto affectedQuest,
        QuestFailRuleDto rule,
        Func<string, string?> globalLocaleValue)
    {
        var affectedQuestName = ResolveQuestDisplayName(affectedQuest.QuestId, affectedQuest.Title ?? affectedQuest.QuestName, globalLocaleValue);
        var statusText = FormatQuestStatusRequirement(rule.TargetStatuses);
        var primaryText = IsCompletionOnlyRequirement(rule.TargetStatuses)
            ? $"Completing this quest fails {affectedQuestName}."
            : $"If this quest is {statusText}, {affectedQuestName} fails.";

        return new QuestBoardFailRuleModel(
            TriggerBadge: "CHOICE",
            EffectBadge: "FAILS OTHER QUEST",
            PrimaryText: primaryText,
            MetaText: null);
    }

    private static QuestBoardFailRuleModel BuildMutualQuestConsequenceRuleModel(
        QuestFailRuleDto rule,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
    {
        var targetQuestName = ResolveRelatedQuestName(rule.TargetQuestId, questById, globalLocaleValue);
        var primaryText = string.IsNullOrWhiteSpace(targetQuestName)
            ? "Mutually exclusive with a linked quest."
            : $"Mutually exclusive with {targetQuestName}.";

        return new QuestBoardFailRuleModel(
            TriggerBadge: "CHOICE",
            EffectBadge: "MUTUALLY EXCLUSIVE",
            PrimaryText: primaryText,
            MetaText: null);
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
            TriggerBadge: FormatTriggerBadge(rule.TriggerKind),
            EffectBadge: FormatEffectBadge(rule.EffectKind),
            PrimaryText: primaryText,
            MetaText: BuildFailureRuleMetaText(rule));
    }

    private static Dictionary<string, string> BuildFailTextByRoot(
        IReadOnlyList<QuestConditionNodeDto>? roots,
        Func<string, string?> globalLocaleValue)
        => FlattenObjectives(roots)
            .Where(node => !string.IsNullOrWhiteSpace(node.RootConditionId))
            .GroupBy(node => node.RootConditionId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => string.Join("; ", g
                    .Select(node => ResolveFailConditionText(node.ConditionText, globalLocaleValue))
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
                    return $"Fail if you kill {targetText}{BuildFailRuleMapQualifier(quest, rule)}.";
                }
            case "Extract":
                return BuildExtractFailureText(rule.ExitStatuses, BuildFailRuleMapQualifier(quest, rule));
            case "Standing":
                return BuildStandingFailureText(rule, globalLocaleValue);
            case "Plant":
                return BuildPlantFailureText(rule, quest, globalLocaleValue);
            case "UseItem":
                return $"Fail if you use a prohibited item{BuildFailRuleMapQualifier(quest, rule)}.";
            case "Shots":
                return $"Fail if you fire any prohibited shots{BuildFailRuleMapQualifier(quest, rule)}.";
            case "ArenaPlacement":
                return BuildArenaPlacementFailureText(rule);
            case "Visit":
                return $"Fail if the prohibited visit condition is triggered{BuildFailRuleMapQualifier(quest, rule)}.";
            case "Counter":
                return $"Fail if the counter-based rule is triggered{BuildFailRuleMapQualifier(quest, rule)}.";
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
            ? ResolveTraderDisplayName(rule.TraderId!, globalLocaleValue)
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
        var zoneText = ResolveZoneDisplayText(rule.ZoneIds is { Count: > 0 } ? rule.ZoneIds[0] : null);
        var mapQualifier = BuildFailRuleMapQualifier(quest, rule);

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

    private static string BuildFailRuleMapQualifier(QuestBranchDto quest, QuestFailRuleDto rule)
    {
        var labels = new List<string>();

        if (rule.LocationIds is { Count: > 0 })
        {
            labels.AddRange(rule.LocationIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => MapDisplayNameResolver.TryGetDisplayName(id) ?? id));
        }
        else if (rule.ZoneIds is { Count: > 0 } || string.Equals(rule.TriggerKind, "Plant", StringComparison.OrdinalIgnoreCase))
        {
            labels.AddRange(FlattenObjectives(quest.FailConditions)
                .Where(node => string.Equals(node.RootConditionId, rule.RootConditionId, StringComparison.OrdinalIgnoreCase))
                .SelectMany(node => EnumerateFailRuleMapLabels(node.Map)));
        }

        labels = labels
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(label => !string.IsNullOrWhiteSpace(label)
                && !string.Equals(label, "Any", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(label, "Any Location", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(label, "No Location", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(label, "Unresolved", StringComparison.OrdinalIgnoreCase))
            .ToList();

        return labels.Count switch
        {
            0 => string.Empty,
            1 => $" on {labels[0]}",
            2 => $" on {labels[0]} or {labels[1]}",
            _ => " on a required map",
        };
    }

    private static IEnumerable<string> EnumerateFailRuleMapLabels(MapRefDto? map)
    {
        if (map is null)
        {
            yield break;
        }

        if (map.Names is { Count: > 0 })
        {
            foreach (var name in map.Names)
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    yield return name;
                }
            }

            yield break;
        }

        if (map.Ids is { Count: > 0 })
        {
            foreach (var id in map.Ids)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    yield return MapDisplayNameResolver.TryGetDisplayName(id) ?? id;
                }
            }

            yield break;
        }

        if (!string.IsNullOrWhiteSpace(map.Name))
        {
            yield return map.Name!;
            yield break;
        }

        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            yield return MapDisplayNameResolver.TryGetDisplayName(map.Id) ?? map.Id!;
        }
    }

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

    private static string ResolveRelatedQuestName(
        string? questId,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return string.Empty;
        }

        if (questById.TryGetValue(questId, out var quest))
        {
            return ResolveQuestDisplayName(quest.QuestId, quest.Title ?? quest.QuestName, globalLocaleValue);
        }

        var localized = TryResolveQuestNameFromLocale(questId, globalLocaleValue);
        return !string.IsNullOrWhiteSpace(localized) ? localized! : questId;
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

    private static string? ResolveZoneDisplayText(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return null;
        }

        return zoneId.Trim() switch
        {
            "Wrong_wheels" => "the wrong wheels",
            _ => HumanizeZoneToken(zoneId),
        };
    }

    private static string HumanizeZoneToken(string rawZoneId)
    {
        var token = rawZoneId.Trim().Replace('_', ' ').Replace('-', ' ');
        token = QuestIndexBuilder.SplitCamelCaseToken(token);
        while (token.Contains("  ", StringComparison.Ordinal))
        {
            token = token.Replace("  ", " ", StringComparison.Ordinal);
        }

        return token.Trim();
    }

    private static string FormatTriggerBadge(string triggerKind)
        => triggerKind switch
        {
            "QuestStatus" => "CHOICE",
            "Kill" => "KILL",
            "Extract" => "EXTRACT",
            "Standing" => "STANDING",
            "Plant" => "PLANT",
            "UseItem" => "USE",
            "Shots" => "SHOTS",
            "ArenaPlacement" => "ARENA",
            "Visit" => "VISIT",
            _ => "FAIL"
        };

    private static string FormatEffectBadge(string effectKind)
        => effectKind switch
        {
            "FailThisQuest" => "FAILS QUEST",
            "FailOtherQuest" => "FAILS OTHER QUEST",
            "ResetProgress" => "RESETS PROGRESS",
            "InvalidateRaidAttempt" => "INVALIDATES RAID",
            _ => "UNKNOWN"
        };

    private static string RenderFailRuleKey(QuestBoardFailRuleModel model)
        => string.Concat(
            model.TriggerBadge,
            "|",
            model.EffectBadge,
            "|",
            model.PrimaryText,
            "|",
            model.MetaText);

    private static string ResolveTraderDisplayName(string traderId, Func<string, string?> globalLocaleValue)
    {
        var normalizedTraderId = TraderIdentityRegistry.TryResolveTraderId(traderId) ?? traderId;
        var nickname = globalLocaleValue($"{normalizedTraderId} Nickname");
        if (!string.IsNullOrWhiteSpace(nickname))
        {
            if (nickname.Equals("caretaker", StringComparison.OrdinalIgnoreCase))
            {
                return "Lightkeeper";
            }

            if (nickname.Equals("arena", StringComparison.OrdinalIgnoreCase))
            {
                return "Ref";
            }

            if (nickname.Equals("БТР", StringComparison.OrdinalIgnoreCase) || nickname.Equals("BTR", StringComparison.OrdinalIgnoreCase))
            {
                return "BTR Driver";
            }

            return nickname;
        }

        return EnglishFallbacks.TryGetTraderNickname(normalizedTraderId, out var english)
            ? english
            : normalizedTraderId;
    }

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

    internal static QuestPaneSectionLabelsModel BuildSectionLabels(Func<string, string?> globalLocaleValue)
    {
        string Resolve(string? localeKey, string fallback)
        {
            if (!string.IsNullOrWhiteSpace(localeKey))
            {
                var resolved = globalLocaleValue(localeKey!);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    return resolved!;
                }
            }

            return fallback;
        }

        return new QuestPaneSectionLabelsModel(
            Prerequisites: "Prerequisites",
            FailConditions: "Fail Conditions",
            InitialEquipment: Resolve("QuestInitialsEquipment", "Initial equipment"),
            Rewards: "Rewards",
            ProgressSummaryTemplate: "{0} / {1} complete");
    }

    internal static string BuildObjectiveProgressSummary(int completedCount, int totalCount, string template)
        => string.Format(CultureInfo.InvariantCulture, template, completedCount, totalCount);

    internal static bool ShouldShowObjectiveDividerAfter(int index, int totalCount, int interval = 5)
        => interval > 0 && index < totalCount - 1 && ((index + 1) % interval) == 0;

    internal static IReadOnlyList<QuestRewardDisplayModel> BuildRewardDisplayModels(
        IReadOnlyList<QuestRewardDto>? rewards,
        Func<string, bool> isSpecialItemTpl)
    {
        if (rewards is null || rewards.Count == 0)
        {
            return Array.Empty<QuestRewardDisplayModel>();
        }

        return rewards.Select(reward =>
        {
            var label = reward.Label ?? string.Empty;
            var kind = ClassifyRewardKind(reward, isSpecialItemTpl);
            var amount = FormatRewardAmount(reward, kind);
            if (kind is QuestRewardPresentationKind.TraderStandingPositive or QuestRewardPresentationKind.TraderStandingNegative)
            {
                amount = TryExtractTraderRepAmount(label) ?? string.Empty;
                label = RemoveTraderRepAmount(label);
            }

            return new QuestRewardDisplayModel(kind, RewardBadgeText(kind), amount, label);
        }).ToList();
    }

    internal static IReadOnlyList<QuestRewardDisplayGroupModel> BuildRewardDisplayGroups(
        IReadOnlyList<IReadOnlyList<QuestRewardDto>>? rewardSets,
        Func<string, bool> isSpecialItemTpl,
        IReadOnlyList<QuestRewardDisplayModel>? supplementalRewards = null,
        string? supplementalHeading = null)
    {
        var distinct = new List<IReadOnlyList<QuestRewardDisplayModel>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rewardSet in rewardSets ?? Array.Empty<IReadOnlyList<QuestRewardDto>>())
        {
            var rendered = BuildRewardDisplayModels(rewardSet, isSpecialItemTpl);
            var key = string.Join("", rendered.Select(RenderRewardKey));
            if (seen.Add(key))
            {
                distinct.Add(rendered);
            }
        }

        var supplemental = supplementalRewards is null
            ? Array.Empty<QuestRewardDisplayModel>()
            : DeduplicateRewardDisplays(supplementalRewards);

        if (distinct.Count <= 1)
        {
            var primaryRewards = distinct.Count == 1 ? distinct[0] : Array.Empty<QuestRewardDisplayModel>();
            return new[]
            {
                new QuestRewardDisplayGroupModel(
                    null,
                    AppendRewardDisplays(primaryRewards, supplemental))
            };
        }

        var groups = new List<QuestRewardDisplayGroupModel>(distinct.Count + (supplemental.Count > 0 ? 1 : 0));
        if (supplemental.Count > 0)
        {
            groups.Add(new QuestRewardDisplayGroupModel(supplementalHeading, supplemental));
        }

        for (var i = 0; i < distinct.Count; i++)
        {
            groups.Add(new QuestRewardDisplayGroupModel($"Route {i + 1}", distinct[i]));
        }

        return groups;
    }


    private static IReadOnlyList<QuestRewardDisplayModel> AppendRewardDisplays(
        IReadOnlyList<QuestRewardDisplayModel> primaryRewards,
        IReadOnlyList<QuestRewardDisplayModel> supplementalRewards)
    {
        if (supplementalRewards.Count == 0)
        {
            return primaryRewards;
        }

        var combined = new List<QuestRewardDisplayModel>(primaryRewards.Count + supplementalRewards.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reward in primaryRewards)
        {
            if (seen.Add(RenderRewardKey(reward)))
            {
                combined.Add(reward);
            }
        }

        foreach (var reward in supplementalRewards)
        {
            if (seen.Add(RenderRewardKey(reward)))
            {
                combined.Add(reward);
            }
        }

        return combined;
    }

    private static IReadOnlyList<QuestRewardDisplayModel> DeduplicateRewardDisplays(
        IReadOnlyList<QuestRewardDisplayModel> rewards)
    {
        if (rewards.Count <= 1)
        {
            return rewards;
        }

        var distinct = new List<QuestRewardDisplayModel>(rewards.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reward in rewards)
        {
            if (seen.Add(RenderRewardKey(reward)))
            {
                distinct.Add(reward);
            }
        }

        return distinct;
    }

    internal static string NormalizeQuestTextKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var normalized = value!.Trim();
        return normalized.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .ToUpperInvariant();
    }

    internal static string ResolveQuestDisplayName(
        string? questId,
        string? questTitleOrLocaleKey,
        Func<string, string?> globalLocaleValue,
        string fallback = "(Unknown quest)")
    {
        var localizedById = TryResolveQuestNameFromLocale(questId, globalLocaleValue);
        if (!string.IsNullOrWhiteSpace(localizedById))
        {
            return localizedById!;
        }

        if (!string.IsNullOrWhiteSpace(questTitleOrLocaleKey))
        {
            var candidate = questTitleOrLocaleKey.Trim();
            var localizedCandidate = globalLocaleValue(candidate);
            if (!string.IsNullOrWhiteSpace(localizedCandidate))
            {
                return localizedCandidate!;
            }

            if (!LooksLikeQuestLocaleKey(candidate))
            {
                return candidate;
            }
        }

        return !string.IsNullOrWhiteSpace(questId) ? questId! : fallback;
    }

    internal static bool CanCollapseBtrVariantFamily(QuestBranchDto quest)
        => string.Equals(quest.TraderId, TraderIdentityRegistry.BtrDriver, StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(quest.QuestName);

    private static string ResolveFailConditionText(string? conditionText, Func<string, string?> globalLocaleValue)
    {
        if (string.IsNullOrWhiteSpace(conditionText))
        {
            return "(No description)";
        }

        var trimmed = conditionText.Trim();
        const string questFailPrefix = "Do not complete the quest ";
        if (trimmed.StartsWith(questFailPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var targetQuestId = trimmed[questFailPrefix.Length..].Trim();
            var resolvedQuestName = ResolveQuestDisplayName(targetQuestId, targetQuestId, globalLocaleValue, targetQuestId);
            return string.Concat(questFailPrefix, resolvedQuestName);
        }

        if (LooksLikeQuestId(trimmed))
        {
            var resolvedQuestName = ResolveQuestDisplayName(trimmed, trimmed, globalLocaleValue, trimmed);
            return string.Concat(questFailPrefix, resolvedQuestName);
        }

        return trimmed;
    }

    private static string? TryResolveQuestNameFromLocale(string? questId, Func<string, string?> globalLocaleValue)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return null;
        }

        foreach (var key in new[] { $"{questId} name", $"{questId} title" })
        {
            var localized = globalLocaleValue(key);
            if (!string.IsNullOrWhiteSpace(localized))
            {
                return localized;
            }
        }

        return null;
    }

    private static bool LooksLikeQuestId(string value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length >= 20
           && value.All(Uri.IsHexDigit);

    private static bool LooksLikeQuestLocaleKey(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var parts = value.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !LooksLikeQuestId(parts[0]))
        {
            return false;
        }

        return parts[1].Equals("name", StringComparison.OrdinalIgnoreCase)
               || parts[1].Equals("title", StringComparison.OrdinalIgnoreCase);
    }

    private static string RenderRewardKey(QuestRewardDisplayModel reward)
        => string.Concat(
            reward.Kind.ToString(),
            "|", reward.BadgeText,
            "|", reward.Amount,
            "|", reward.Label);

    private static QuestRewardPresentationKind ClassifyRewardKind(QuestRewardDto reward, Func<string, bool> isSpecialItemTpl)
    {
        var type = reward.Type ?? string.Empty;
        if (LooksLikeCurrencyRoubles(reward))
        {
            return QuestRewardPresentationKind.CurrencyRoubles;
        }

        if (LooksLikeCurrencyDollars(reward))
        {
            return QuestRewardPresentationKind.CurrencyDollars;
        }

        if (LooksLikeCurrencyEuros(reward))
        {
            return QuestRewardPresentationKind.CurrencyEuros;
        }

        if (string.Equals(type, "Item", StringComparison.OrdinalIgnoreCase))
        {
            return !string.IsNullOrWhiteSpace(reward.SourceItemTpl) && isSpecialItemTpl(reward.SourceItemTpl!)
                ? QuestRewardPresentationKind.SpecialItem
                : QuestRewardPresentationKind.Item;
        }

        if (string.Equals(type, "Achievement", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.Achievement;
        }

        if (string.Equals(type, "Experience", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.Experience;
        }

        if (string.Equals(type, "Skill", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.SkillExperience;
        }

        if (string.Equals(type, "TraderStanding", StringComparison.OrdinalIgnoreCase))
        {
            var label = reward.Label ?? string.Empty;
            var amountText = TryExtractTraderRepAmount(label) ?? string.Empty;
            return amountText.StartsWith('-') ? QuestRewardPresentationKind.TraderStandingNegative : QuestRewardPresentationKind.TraderStandingPositive;
        }

        if (string.Equals(type, "TraderUnlock", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.TraderUnlock;
        }

        if (string.Equals(type, "TraderServiceUnlock", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.Service;
        }

        if (string.Equals(type, "AssortmentUnlock", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "ProductionScheme", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "CustomizationDirect", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "CustomizationUnlock", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.Unlock;
        }

        return QuestRewardPresentationKind.Other;
    }

    private static bool LooksLikeCurrencyRoubles(QuestRewardDto reward)
        => string.Equals(reward.Type, "Item", StringComparison.OrdinalIgnoreCase)
           && (string.Equals(reward.SourceItemTpl, "5449016a4bdc2d6f028b456f", StringComparison.OrdinalIgnoreCase)
               || (reward.Label?.IndexOf("Roubles", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0);

    private static bool LooksLikeCurrencyDollars(QuestRewardDto reward)
        => string.Equals(reward.Type, "Item", StringComparison.OrdinalIgnoreCase)
           && (string.Equals(reward.SourceItemTpl, "5696686a4bdc2da3298b456a", StringComparison.OrdinalIgnoreCase)
               || (reward.Label?.IndexOf("Dollars", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0);

    private static bool LooksLikeCurrencyEuros(QuestRewardDto reward)
        => string.Equals(reward.Type, "Item", StringComparison.OrdinalIgnoreCase)
           && (string.Equals(reward.SourceItemTpl, "569668774bdc2da2298b4568", StringComparison.OrdinalIgnoreCase)
               || (reward.Label?.IndexOf("Euros", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0);

    internal static string RewardBadgeText(QuestRewardPresentationKind kind)
        => kind switch
        {
            QuestRewardPresentationKind.Item => "ITEM",
            QuestRewardPresentationKind.SpecialItem => "SPECIAL",
            QuestRewardPresentationKind.Achievement => "ACH",
            QuestRewardPresentationKind.CurrencyRoubles => "RUB",
            QuestRewardPresentationKind.CurrencyDollars => "USD",
            QuestRewardPresentationKind.CurrencyEuros => "EUR",
            QuestRewardPresentationKind.Experience => "XP",
            QuestRewardPresentationKind.SkillExperience => "SKILL",
            QuestRewardPresentationKind.TraderStandingPositive => "REP+",
            QuestRewardPresentationKind.TraderStandingNegative => "REP-",
            QuestRewardPresentationKind.Unlock => "UNLOCK",
            QuestRewardPresentationKind.QuestUnlock => "QUESTS",
            QuestRewardPresentationKind.TraderUnlock => "TRADER",
            QuestRewardPresentationKind.Service => "SERVICE",
            _ => "INFO"
        };

    internal static string ResolveObjectiveMapName(MapRefDto? map)
    {
        if (map is null)
        {
            return "No Location";
        }

        if (map.Ids is not null && map.Ids.Count > 0)
        {
            var names = map.Names is not null && map.Names.Count == map.Ids.Count
                ? map.Names
                : map.Ids;
            return string.Join("\n", names.Where(n => !string.IsNullOrWhiteSpace(n)));
        }

        if (!string.IsNullOrWhiteSpace(map.Name))
        {
            return map.Name!;
        }

        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            return map.Id!;
        }

        return "No Location";
    }

    internal static string? TryExtractTraderRepAmount(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return null;
        }

        var markerIndex = label.IndexOf(" Rep ", StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0)
        {
            return null;
        }

        var suffix = label[(markerIndex + 5)..].Trim();
        return suffix.Length == 0 ? null : suffix;
    }

    internal static string RemoveTraderRepAmount(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return string.Empty;
        }

        var markerIndex = label.IndexOf(" Rep ", StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0)
        {
            return label;
        }

        return label[..(markerIndex + 4)].TrimEnd();
    }

    internal static string TraderCssSlug(string? traderName)
    {
        if (string.IsNullOrWhiteSpace(traderName))
        {
            return "unknown";
        }

        var name = traderName.Trim();
        var builder = new StringBuilder(name.Length);
        var lastDash = false;

        foreach (var ch in name)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                builder.Append(ch);
                lastDash = false;
                continue;
            }

            if (ch >= 'A' && ch <= 'Z')
            {
                builder.Append((char)(ch + 32));
                lastDash = false;
                continue;
            }

            if (ch == ' ' || ch == '_' || ch == '-')
            {
                if (!lastDash && builder.Length > 0)
                {
                    builder.Append('-');
                    lastDash = true;
                }
            }
        }

        var slug = builder.ToString().Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? "unknown" : slug;
    }

    internal static string Trunc(string value, int max)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= max)
        {
            return value;
        }

        return value[..(max - 3)] + "...";
    }

    internal static string JsString(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length + 8);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': builder.Append("\\\\"); break;
                case '\'': builder.Append("\\'"); break;
                case '\r': builder.Append("\\r"); break;
                case '\n': builder.Append("\\n"); break;
                case '\t': builder.Append("\\t"); break;
                case '<': builder.Append("\\x3C"); break;
                case '>': builder.Append("\\x3E"); break;
                default:
                    if (ch < 32)
                    {
                        builder.Append(' ');
                    }
                    else
                    {
                        builder.Append(ch);
                    }

                    break;
            }
        }

        return builder.ToString();
    }

    internal static string FormatRewardAmount(QuestRewardDto reward, QuestRewardPresentationKind kind)
    {
        if (reward.Amount is null)
        {
            return string.Empty;
        }

        var formattedNumber = reward.Amount.Value.ToString("N0", CultureInfo.InvariantCulture);
        return kind switch
        {
            QuestRewardPresentationKind.CurrencyRoubles => $"₽{formattedNumber}",
            QuestRewardPresentationKind.CurrencyDollars => $"${formattedNumber}",
            QuestRewardPresentationKind.CurrencyEuros => $"€{formattedNumber}",
            _ => formattedNumber
        };
    }
}
