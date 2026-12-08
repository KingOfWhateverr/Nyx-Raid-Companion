using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardMapRaidPrepBuilder
{
    private static readonly HashSet<string> NonRaidBucketIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "any",
        "__unresolved__",
        MapConstants.AnyLocationId,
        MapConstants.SkillId,
        MapConstants.QuestId,
        MapConstants.LoyaltyId,
        MapConstants.GunsmithId,
        MapConstants.SellId,
        MapConstants.EquipmentId,
        MapConstants.NoMapId,
        MapConstants.HideoutId,
        MapConstants.ArenaId,
        MapConstants.HandInId,
    };

    private static readonly HashSet<string> BringOrPlantTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "PlaceBeacon",
        "LeaveItemAtLocation",
        "PlaceItem",
        "LaunchFlare",
    };

    private static readonly HashSet<string> FindOrHandoverTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "FindItem",
        "HandoverItem",
        "CollectItem",
        "ItemHandover",
        "ItemDelivery",
    };

    internal static QuestBoardMapRaidPrepModel? Build(
        string? selectedMapFilter,
        IReadOnlyList<QuestBoardByMapSectionModel> sections,
        IReadOnlyDictionary<string, List<Row>> questRowsByQuestId,
        Func<string, string> mapDisplayName,
        Func<string, string?> globalLocaleValue,
        Func<string, bool> isSpecialItemTpl)
    {
        var normalizedMap = QuestBoardRenderHelpers.NormalizeMapBucketId(selectedMapFilter);
        if (string.IsNullOrWhiteSpace(normalizedMap) || NonRaidBucketIds.Contains(normalizedMap))
        {
            return null;
        }

        var section = sections.FirstOrDefault(
            s => string.Equals(s.SectionKey, normalizedMap, StringComparison.OrdinalIgnoreCase));
        if (section is null || section.Quests.Count == 0)
        {
            return null;
        }

        var bringOrPlant = new Dictionary<string, ItemAccumulator>(StringComparer.OrdinalIgnoreCase);
        var findOrHandover = new Dictionary<string, ItemAccumulator>(StringComparer.OrdinalIgnoreCase);
        var specialConstraints = new Dictionary<string, ConstraintAccumulator>(StringComparer.OrdinalIgnoreCase);
        var distinctQuestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var questItem in section.Quests)
        {
            if (questItem.IsBtrVariantFamilyMember)
            {
                continue;
            }

            if (!questRowsByQuestId.TryGetValue(questItem.QuestId, out var questRows) || questRows.Count == 0)
            {
                continue;
            }

            var quest = questRows[0].Quest;
            var questId = quest.QuestId ?? questItem.QuestId;
            if (string.IsNullOrWhiteSpace(questId))
            {
                continue;
            }

            distinctQuestIds.Add(questId);
            var questTitle = QuestBoardViewModelShared.ResolveQuestDisplayName(
                questId,
                quest.Title ?? quest.QuestName,
                globalLocaleValue);

            foreach (var objective in QuestBoardViewModelShared.FlattenObjectives(quest.Objectives))
            {
                if (!ObjectiveMatchesMap(objective.Map, normalizedMap))
                {
                    continue;
                }

                var questType = objective.QuestType ?? string.Empty;
                var isBringOrPlant = BringOrPlantTypes.Contains(questType);
                var isFindOrHandover = FindOrHandoverTypes.Contains(questType);

                if (objective.RequiredItems is { Count: > 0 })
                {
                    var targetDict = isBringOrPlant ? bringOrPlant : findOrHandover;
                    if (isBringOrPlant || isFindOrHandover)
                    {
                        foreach (var req in objective.RequiredItems)
                        {
                            var label = ResolveItemLabel(req);
                            if (string.IsNullOrWhiteSpace(label))
                            {
                                continue;
                            }

                            var isQuestItem = req.IsQuestItem == true;
                            var key = $"{label}|{req.FoundInRaid}|{isQuestItem}";
                            AddItem(targetDict, key, label, Math.Max(1, req.Quantity), req.FoundInRaid, isQuestItem, questId, questTitle);

                            if (req.TargetItemTpls is not null && req.TargetItemTpls.Any(isSpecialItemTpl))
                            {
                                AddConstraint(
                                    specialConstraints,
                                    "Special Item",
                                    label,
                                    questId,
                                    questTitle);
                            }
                        }
                    }
                }
                else if (isBringOrPlant)
                {
                    var label = !string.IsNullOrWhiteSpace(objective.ConditionText)
                        ? objective.ConditionText.Trim()
                        : string.Equals(questType, "LaunchFlare", StringComparison.OrdinalIgnoreCase)
                            ? "Signal flare"
                            : "Marker / plant item";
                    var count = Math.Max(1, objective.RequiredCount ?? 1);
                    AddItem(
                        bringOrPlant,
                        $"{label}|False|False",
                        label,
                        count,
                        foundInRaid: false,
                        isQuestItem: false,
                        questId,
                        questTitle);
                }

                if (objective.WeaponAssembly is not null)
                {
                    var summary = !string.IsNullOrWhiteSpace(objective.ConditionText)
                        ? objective.ConditionText.Trim()
                        : "Weapon assembly requirement";
                    AddConstraint(specialConstraints, "Weapon", summary, questId, questTitle);
                }
                else if (MentionsKeyOrKeycard(objective.ConditionText))
                {
                    AddConstraint(
                        specialConstraints,
                        "Key",
                        objective.ConditionText!.Trim(),
                        questId,
                        questTitle);
                }
            }
        }

        if (bringOrPlant.Count == 0 && findOrHandover.Count == 0 && specialConstraints.Count == 0)
        {
            return null;
        }

        return new QuestBoardMapRaidPrepModel(
            MapId: normalizedMap,
            MapLabel: QuestBoardRenderHelpers.GetMapBucketLabel(normalizedMap, mapDisplayName),
            QuestCount: distinctQuestIds.Count,
            BringOrPlantItems: FinalizeItems(bringOrPlant),
            FindOrHandoverItems: FinalizeItems(findOrHandover),
            SpecialConstraints: FinalizeConstraints(specialConstraints));
    }

    private static bool ObjectiveMatchesMap(MapRefDto? map, string activeMapKey)
    {
        if (map is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            var normalized = QuestBoardRenderHelpers.NormalizeMapBucketId(map.Id) ?? map.Id;
            if (string.Equals(normalized, activeMapKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (map.Ids is null)
        {
            return false;
        }

        foreach (var mapId in map.Ids)
        {
            var normalized = QuestBoardRenderHelpers.NormalizeMapBucketId(mapId) ?? mapId;
            if (string.Equals(normalized, activeMapKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string ResolveItemLabel(QuestItemRequirementDto req)
    {
        if (req.TargetItemLabels is { Count: > 0 })
        {
            var labels = req.TargetItemLabels
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Select(l => l.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (labels.Count > 0)
            {
                return string.Join(" / ", labels);
            }
        }

        if (req.TargetItemTpls is { Count: > 0 })
        {
            var tpls = req.TargetItemTpls
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (tpls.Count > 0)
            {
                return string.Join(" / ", tpls);
            }
        }

        return string.Empty;
    }

    private static bool MentionsKeyOrKeycard(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var tokenStart = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isLetter = i < text.Length && char.IsLetter(text[i]);
            if (isLetter)
            {
                if (tokenStart < 0)
                {
                    tokenStart = i;
                }
            }
            else if (tokenStart >= 0)
            {
                var word = text.AsSpan(tokenStart, i - tokenStart);
                if (word.Equals("key", StringComparison.OrdinalIgnoreCase)
                    || word.Equals("keys", StringComparison.OrdinalIgnoreCase)
                    || word.Equals("keycard", StringComparison.OrdinalIgnoreCase)
                    || word.Equals("keycards", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                tokenStart = -1;
            }
        }

        return false;
    }

    private static void AddItem(
        Dictionary<string, ItemAccumulator> dict,
        string key,
        string label,
        int quantity,
        bool foundInRaid,
        bool isQuestItem,
        string questId,
        string questTitle)
    {
        if (!dict.TryGetValue(key, out var acc))
        {
            acc = new ItemAccumulator(label, foundInRaid, isQuestItem);
            dict[key] = acc;
        }

        acc.TotalCount += quantity;
        acc.QuestIds.Add(questId);
        acc.QuestTitles.Add(questTitle);
    }

    private static void AddConstraint(
        Dictionary<string, ConstraintAccumulator> dict,
        string kind,
        string summary,
        string questId,
        string questTitle)
    {
        var key = $"{kind}|{summary}";
        if (!dict.TryGetValue(key, out var acc))
        {
            acc = new ConstraintAccumulator(kind, summary);
            dict[key] = acc;
        }

        acc.QuestIds.Add(questId);
        acc.QuestTitles.Add(questTitle);
    }

    private static IReadOnlyList<QuestBoardMapRaidPrepItemModel> FinalizeItems(Dictionary<string, ItemAccumulator> items)
        => items.Values
            .OrderBy(i => i.Label, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(i => i.FoundInRaidOnly)
            .Select(i => new QuestBoardMapRaidPrepItemModel(
                Label: i.Label,
                TotalCount: i.TotalCount,
                FoundInRaidOnly: i.FoundInRaidOnly,
                IsQuestItem: i.IsQuestItem,
                QuestIds: i.QuestIds.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
                QuestTitles: i.QuestTitles.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()))
            .ToList();

    private static IReadOnlyList<QuestBoardMapRaidPrepConstraintModel> FinalizeConstraints(
        Dictionary<string, ConstraintAccumulator> constraints)
        => constraints.Values
            .OrderBy(c => c.Kind, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Summary, StringComparer.OrdinalIgnoreCase)
            .Select(c => new QuestBoardMapRaidPrepConstraintModel(
                Kind: c.Kind,
                Summary: c.Summary,
                QuestIds: c.QuestIds.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
                QuestTitles: c.QuestTitles.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()))
            .ToList();

    private sealed class ItemAccumulator(string label, bool foundInRaidOnly, bool isQuestItem)
    {
        public string Label { get; } = label;
        public bool FoundInRaidOnly { get; } = foundInRaidOnly;
        public bool IsQuestItem { get; } = isQuestItem;
        public int TotalCount { get; set; }
        public HashSet<string> QuestIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> QuestTitles { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ConstraintAccumulator(string kind, string summary)
    {
        public string Kind { get; } = kind;
        public string Summary { get; } = summary;
        public HashSet<string> QuestIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> QuestTitles { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
