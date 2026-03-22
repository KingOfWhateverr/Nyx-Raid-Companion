using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardByMapViewRenderer
{
    private const string UnresolvedSectionKey = MapConstants.NoMapId;

    internal static void Render(StringBuilder sb, RenderContext ctx)
        => RenderCore(sb, ctx.Rows, ctx.AllRows, ctx.Html, ctx.MapDisplayName, ctx.Map);

    internal static void Render(StringBuilder sb, List<Row> rows)
        => RenderCore(
            sb,
            rows,
            rows,
            static v => NyxsQuestTracker.Server.Web.Rendering.HtmlEscaper.Encode(v),
            QuestBoardRenderHelpers.MapDisplayName,
            null);

    private static void RenderCore(
        StringBuilder sb,
        IReadOnlyList<Row> rows,
        IReadOnlyList<Row> allRows,
        Func<string?, string> html,
        Func<string, string> mapDisplayName,
        string? selectedMapFilter)
    {
        var normalizedSelectedMap = QuestBoardRenderHelpers.NormalizeMapBucketId(selectedMapFilter);

        var orderedRows = rows.OrderBy(r => r.Order).ToList();

        var questById = orderedRows
            .Where(r => r.Quest?.QuestId is not null)
            .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key))
            .Select(g => g.First().Quest)
            .ToDictionary(q => q.QuestId, q => q, StringComparer.OrdinalIgnoreCase);

        var dependentsByQuestId = BuildDependentsByQuestId(questById);

        var questOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var order = 0;
        foreach (var r in orderedRows)
        {
            var id = r.Quest.QuestId ?? string.Empty;
            if (id.Length == 0)
            {
                continue;
            }

            if (!questOrder.ContainsKey(id))
            {
                questOrder[id] = order++;
            }
        }

        var questRowsByQuestId = orderedRows
            .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.Order).ToList(), StringComparer.OrdinalIgnoreCase);

        var orderedQuestIds = questRowsByQuestId.Keys
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .OrderBy(id => questOrder.TryGetValue(id, out var index) ? index : int.MaxValue)
            .ToList();

        var sections = BuildMapSections(orderedQuestIds, questRowsByQuestId, mapDisplayName, normalizedSelectedMap);

        var objectiveNumberByQuestAndCondition = allRows
            .Where(r => !string.IsNullOrWhiteSpace(r.Quest.QuestId) && !string.IsNullOrWhiteSpace(r.Objective.ConditionId))
            .GroupBy(r => string.Concat(r.Quest.QuestId, "::", r.Objective.ConditionId), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().ObjectiveNumber ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        sb.Append("<div class='qbQuestPane' data-qb-quest-pane='1'>");
        sb.Append("<div class='qbQuestPaneList'>");
        sb.Append("<div class='qbQuestPaneListHeader'>Quests</div>");
        sb.Append("<div class='qbQuestPaneRows'>");

        var questIndex = 0;
        foreach (var section in sections)
        {
            sb.Append("<div class='qbQuestPaneSectionHeader' data-qb-quest-pane-section='1' data-section-key='")
                .Append(html(section.SectionKey))
                .Append("'>")
                .Append(html(section.SectionLabel))
                .Append("</div>");

            foreach (var questId in section.QuestIds)
            {
                if (!questRowsByQuestId.TryGetValue(questId, out var objectiveRows) || objectiveRows.Count == 0)
                {
                    continue;
                }

                var first = objectiveRows[0];
                var questTitle = first.Quest.Title ?? "(Unknown quest)";
                var minLevel = first.Quest.MinLevel;
                var side = first.Quest.RequiredSide;
                var traderName = first.Trader.Name ?? "(Unknown trader)";

                var paneKey = string.Concat(section.SectionKey, "::", questId);

                sb.Append("<div class='qbQuestPaneRow")
                    .Append(questIndex == 0 ? " active" : string.Empty)
                    .Append("' data-qb-quest-row='1' data-qb-pane-key='")
                    .Append(html(paneKey))
                    .Append("' data-quest-id='")
                    .Append(html(questId))
                    .Append("' role='button' tabindex='0'>");
                sb.Append("<div class='qbQuestPaneRowTop'>");
                sb.Append("<div class='qbQuestPaneRowMain'>");
                sb.Append("<div class='qbQuestPaneRowTitle'>");
                sb.Append("<span class='qbQuestPaneTitleText'>")
                    .Append(html(questTitle))
                    .Append("</span>");

                if (QuestBoardRenderHelpers.IsEventQuest(questId))
                {
                    sb.Append(" <span class='qbEventTag'>Event</span>");
                }

                if (!string.IsNullOrWhiteSpace(side) && !string.Equals(side, "any", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append(" <span class='badge'>").Append(html(side.ToUpperInvariant())).Append("</span>");
                }
                sb.Append("</div>");
                sb.Append("<div class='qbQuestPaneMetaLevelLine'><span class='qbQuestPaneMetaLevel'>")
                    .Append(minLevel.HasValue ? $"Min Lv {minLevel.Value}+" : "Min Lv —")
                    .Append("</span></div>");
                sb.Append("</div>");
                sb.Append("<div class='qbQuestPaneMetaPillRow'>");
                sb.Append("<span class='qbQuestPaneMetaTrader qbQuestPaneMetaPill'>").Append(html(traderName)).Append("</span>");
                sb.Append("<span class='qbQuestPaneMetaMap qbQuestPaneMetaPill'>").Append(html(section.SectionLabel)).Append("</span>");
                sb.Append("</div>");
                sb.Append("<span class='qbQuestPaneMetaObjectives' aria-label='Objective status'>");
                foreach (var objectiveRow in objectiveRows)
                {
                    var objectiveId = objectiveRow.Objective.ObjectiveId ?? string.Empty;
                    sb.Append("<span class='qbObjState qbQuestPaneMetaObjectiveState'");
                    if (!string.IsNullOrWhiteSpace(objectiveId))
                    {
                        sb.Append(" data-objective-id='").Append(html(objectiveId)).Append("'");
                    }

                    sb.Append(">·</span>");
                }

                sb.Append("</span>");
                sb.Append("<div class='qbQuestPaneRowStatus'>");
                sb.Append("<span class='qbQuestStatusBadge qbQuestStatusLabel is-status-inactive' data-quest-id='")
                    .Append(html(questId))
                    .Append("'>Locked</span><span class='qbQuestStatusDot is-status-inactive' data-quest-id='")
                    .Append(html(questId))
                    .Append("'></span>");
                sb.Append("</div>");
                sb.Append("</div>");
                sb.Append("</div>");
                questIndex++;
            }
        }

        sb.Append("</div>");
        sb.Append("</div>");
        sb.Append("<div class='qbQuestPaneInfo'><div class='qbQuestPaneInfoInner'>");

        questIndex = 0;
        foreach (var section in sections)
        {
            foreach (var questId in section.QuestIds)
            {
                if (!questRowsByQuestId.TryGetValue(questId, out var sectionQuestRows) || sectionQuestRows.Count == 0)
                {
                    continue;
                }

                var first = sectionQuestRows[0];
                var quest = first.Quest;
                var questTitle = quest.Title ?? "(Unknown quest)";
                var minLevel = quest.MinLevel;
                var traderName = first.Trader.Name ?? "(Unknown trader)";
                var paneKey = string.Concat(section.SectionKey, "::", questId);
                var activeMapKey = !string.IsNullOrWhiteSpace(normalizedSelectedMap)
                    ? normalizedSelectedMap!
                    : section.SectionKey;

                var prereqIds = (quest.PrerequisiteQuestIds ?? Array.Empty<string>())
                .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
                .OrderBy(id => questById[id].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToList();

                var dependentIds = dependentsByQuestId.TryGetValue(questId, out var dependentList)
                    ? dependentList
                        .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
                        .OrderBy(id => questById[id].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                    : new List<string>();

                var failObjectives = FlattenObjectives(quest.FailConditions).ToList();

                sb.Append("<section class='qbQuestPaneDetail")
                    .Append(questIndex == 0 ? " active" : string.Empty)
                    .Append("' data-qb-quest-detail='1' data-qb-quest-row='1' data-qb-pane-key='")
                    .Append(html(paneKey))
                    .Append("' data-quest-id='")
                    .Append(html(questId))
                    .Append("'>");
                sb.Append("<div class='qbQuestPaneDetailTitle'><div class='name'>")
                    .Append(html(questTitle))
                    .Append("</div></div>");
                sb.Append("<div class='qbQuestPaneDetailMeta'>");
                sb.Append("<span class='qbQuestStatusBadge qbQuestPaneDetailStatus is-status-inactive' data-quest-id='")
                    .Append(html(questId))
                    .Append("'>Locked</span>");
                sb.Append("<span class='qbQuestPaneDetailTrader'>Trader: ").Append(html(traderName)).Append("</span>");
                sb.Append("<span class='qbQuestPaneDetailLevel'>Level: ")
                    .Append(minLevel.HasValue ? minLevel.Value.ToString(CultureInfo.InvariantCulture) : "—")
                    .Append("+</span>");
                sb.Append("<span class='mono qbQuestPaneDetailQuestId qbQuestIdCell'>")
                    .Append(html(questId))
                    .Append("</span>");
                if (QuestBoardRenderHelpers.IsEventQuest(questId))
                {
                    sb.Append("<span class='qbEventTag'>Event</span>");
                }

                var startDelay = QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax);
                if (!string.IsNullOrWhiteSpace(startDelay))
                {
                    sb.Append("<span class='qbQuestPaneDetailDelay'>Start Delay: ").Append(html(startDelay)).Append("</span>");
                }
                sb.Append("</div>");

                sb.Append("<div class='qbQuestPaneDetailColumns'>");
                AppendQuestLinkColumn(sb, html, "Prerequisites", prereqIds, questById);
                AppendQuestLinkColumn(sb, html, "Unlocks", dependentIds, questById);
                AppendObjectiveColumn(sb, html, "Fail Conditions", failObjectives, isFailColumn: true);
                sb.Append("</div>");

                sb.Append("<div class='qbQuestPaneObjectiveList'>");
                foreach (var objective in FlattenObjectives(quest.Objectives))
                {
                    var objectiveId = objective.ObjectiveId ?? string.Empty;
                    var conditionId = objective.ConditionId ?? string.Empty;
                    var objectiveNumber = string.Empty;
                    if (!string.IsNullOrWhiteSpace(questId) && !string.IsNullOrWhiteSpace(conditionId))
                    {
                        objectiveNumberByQuestAndCondition.TryGetValue(string.Concat(questId, "::", conditionId), out objectiveNumber);
                    }

                    var shouldApplyOffMapGray = !string.IsNullOrWhiteSpace(activeMapKey)
                        && !string.Equals(activeMapKey, UnresolvedSectionKey, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(activeMapKey, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase);
                    var isOffMap = shouldApplyOffMapGray
                        && !ObjectiveContainsMapKey(objective.Map, activeMapKey);

                    sb.Append("<div class='qbQuestPaneObjective");
                    if (isOffMap)
                    {
                        sb.Append(" qbQuestPaneObjectiveOffMap");
                    }
                    sb.Append("'>");
                    sb.Append("<div class='qbQuestPaneObjectiveLine'>");
                    sb.Append("<span class='qbQuestConditionStatus'><span class='qbObjState' data-objective-id='")
                        .Append(html(objectiveId))
                        .Append("'>·</span></span>");
                    QuestBoardRenderHelpers.AppendObjectiveMapBadge(sb, html, objective.Map, mapDisplayName, "qbQuestConditionMapPane");
                    sb.Append("<span class='qbObjectiveQuantity' data-objective-quantity='")
                        .Append(html(objectiveId))
                        .Append("'></span>");
                    sb.Append("<span class='qbQuestConditionDesc'>");

                    if (!string.IsNullOrWhiteSpace(objectiveNumber))
                    {
                        sb.Append("<span class='dim'>")
                            .Append(objectiveNumber)
                            .Append(".</span> ");
                    }

                    sb.Append(html(objective.ConditionText ?? "(No description)"));
                    if (string.IsNullOrWhiteSpace(objectiveNumber))
                    {
                        sb.Append(" <span class='dim'>(Optional)</span>");
                    }

                    if (!string.IsNullOrWhiteSpace(conditionId))
                    {
                        sb.Append(" <span class='mono qbObjectiveIdCell'>").Append(html(conditionId)).Append("</span>");
                    }

                    sb.Append("</span>");
                    sb.Append("</div>");
                    sb.Append("</div>");
                }

                sb.Append("</div>");
                sb.Append("<div class='qbQuestPaneRewardsWrap'>");
                AppendRewardColumn(sb, html, quest.Rewards);
                sb.Append("</div>");
                sb.Append("</section>");
                questIndex++;
            }
        }

        sb.Append("</div></div>");
        sb.Append("</div>");
    }

    private static IReadOnlyList<(string SectionKey, string SectionLabel, List<string> QuestIds)> BuildMapSections(
        IReadOnlyList<string> orderedQuestIds,
        IReadOnlyDictionary<string, List<Row>> questRowsByQuestId,
        Func<string, string> mapDisplayName,
        string? normalizedSelectedMap)
    {
        if (!string.IsNullOrWhiteSpace(normalizedSelectedMap))
        {
            var selectedMapQuests = new List<string>();

            foreach (var questId in orderedQuestIds)
            {
                if (!questRowsByQuestId.TryGetValue(questId, out var questRows) || questRows.Count == 0)
                {
                    continue;
                }

                var selectedQuestSectionKeys = ComputeQuestCategoryKeys(questRows);
                if (selectedQuestSectionKeys.Contains(normalizedSelectedMap, StringComparer.OrdinalIgnoreCase))
                {
                    selectedMapQuests.Add(questId);
                }
            }

            if (selectedMapQuests.Count > 0)
            {
                return new[]
                {
                    (
                        SectionKey: normalizedSelectedMap,
                        SectionLabel: ResolveSectionLabel(normalizedSelectedMap, mapDisplayName),
                        QuestIds: selectedMapQuests
                    )
                };
            }
        }

        var questsBySection = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var questId in orderedQuestIds)
        {
            if (!questRowsByQuestId.TryGetValue(questId, out var questRows) || questRows.Count == 0)
            {
                continue;
            }

            foreach (var sectionKey in ComputeQuestCategoryKeys(questRows))
            {
                if (!questsBySection.TryGetValue(sectionKey, out var sectionQuestIds))
                {
                    sectionQuestIds = new List<string>();
                    questsBySection[sectionKey] = sectionQuestIds;
                }

                if (!sectionQuestIds.Contains(questId, StringComparer.OrdinalIgnoreCase))
                {
                    sectionQuestIds.Add(questId);
                }
            }
        }

        var sectionKeys = questsBySection.Keys
            .OrderBy(GetSectionSortIndex)
            .ThenBy(key => GetSectionSortLabel(key, mapDisplayName), StringComparer.OrdinalIgnoreCase)
            .ThenBy(key => key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var sections = new List<(string SectionKey, string SectionLabel, List<string> QuestIds)>();

        foreach (var key in sectionKeys)
        {
            if (!questsBySection.TryGetValue(key, out var quests) || quests.Count == 0)
            {
                continue;
            }

            var label = ResolveSectionLabel(key, mapDisplayName);
            sections.Add((key, label, quests));
        }

        return sections;
    }

    private static IEnumerable<string> ComputeQuestCategoryKeys(IReadOnlyList<Row> questRows)
    {
        var concreteMapKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasAnyLocation = false;

        foreach (var row in questRows)
        {
            var map = row.Objective.Map;
            if (map is null)
            {
                continue;
            }

            if (map.Source == MapSource.Unresolved ||
                map.Source == MapSource.CatalogUnavailable ||
                map.Source == MapSource.Unknown)
            {
                continue;
            }

            var rawIds = new List<string>();
            if (!string.IsNullOrWhiteSpace(map.Id))
            {
                rawIds.Add(map.Id);
            }

            if (map.Ids is not null)
            {
                foreach (var id in map.Ids)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        rawIds.Add(id);
                    }
                }
            }

            if (rawIds.Count == 0)
            {
                continue;
            }

            var normalizedIds = rawIds
                .Select(id => QuestBoardRenderHelpers.NormalizeMapBucketId(id) ?? id)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (normalizedIds.Count == 0)
            {
                continue;
            }

            if (normalizedIds.Any(id => string.Equals(id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)))
            {
                hasAnyLocation = true;
                continue;
            }

            if (map.Source == MapSource.MultipleMaps && normalizedIds.Count >= 3)
            {
                hasAnyLocation = true;
                continue;
            }

            foreach (var normalizedId in normalizedIds)
            {
                if (string.Equals(normalizedId, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(normalizedId, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase))
                {
                    concreteMapKeys.Add(normalizedId);
                    continue;
                }

                if (string.Equals(normalizedId, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase))
                {
                    concreteMapKeys.Add(normalizedId);
                    continue;
                }

                if (string.Equals(normalizedId, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalizedId, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalizedId, MapConstants.SellId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalizedId, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase))
                {
                    concreteMapKeys.Add(normalizedId);
                    continue;
                }

                concreteMapKeys.Add(normalizedId);
            }
        }

        if (concreteMapKeys.Count > 1)
        {
            foreach (var key in concreteMapKeys
                .OrderBy(MapIdentityRegistry.GetUiOrderIndex)
                .ThenBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                yield return key;
            }

            yield break;
        }

        if (concreteMapKeys.Count == 1)
        {
            yield return concreteMapKeys.First();
            yield break;
        }

        if (hasAnyLocation)
        {
            yield return MapConstants.AnyLocationId;
            yield break;
        }

        yield return UnresolvedSectionKey;
    }

    private static int GetSectionSortIndex(string key)
    {
        if (string.Equals(key, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase))
        {
            return int.MaxValue - 3;
        }

        if (string.Equals(key, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase))
        {
            return int.MaxValue - 3;
        }

        if (string.Equals(key, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase))
        {
            return int.MaxValue - 6;
        }

        if (string.Equals(key, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase))
        {
            return int.MaxValue - 5;
        }

        if (string.Equals(key, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase))
        {
            return int.MaxValue - 4;
        }

        if (string.Equals(key, MapConstants.SellId, StringComparison.OrdinalIgnoreCase))
        {
            return int.MaxValue - 3;
        }

        if (string.Equals(key, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase))
        {
            return int.MaxValue - 2;
        }

        if (string.Equals(key, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase))
        {
            return int.MaxValue - 1;
        }

        if (string.Equals(key, UnresolvedSectionKey, StringComparison.OrdinalIgnoreCase))
        {
            return int.MaxValue;
        }

        return MapIdentityRegistry.GetUiOrderIndex(key);
    }

    private static string GetSectionSortLabel(string key, Func<string, string> mapDisplayName)
        => ResolveSectionLabel(key, mapDisplayName);

    private static string ResolveSectionLabel(string key, Func<string, string> mapDisplayName)
    {
        if (string.Equals(key, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase))
        {
            return MapConstants.AnyLocationName;
        }

        if (string.Equals(key, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase))
        {
            return MapConstants.SkillName;
        }

        if (string.Equals(key, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase))
        {
            return MapConstants.QuestName;
        }

        if (string.Equals(key, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase))
        {
            return MapConstants.LoyaltyName;
        }

        if (string.Equals(key, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase))
        {
            return MapConstants.GunsmithName;
        }

        if (string.Equals(key, MapConstants.SellId, StringComparison.OrdinalIgnoreCase))
        {
            return MapConstants.SellName;
        }

        if (string.Equals(key, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase))
        {
            return MapConstants.EquipmentName;
        }

        if (string.Equals(key, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase))
        {
            return MapConstants.HandInName;
        }

        if (string.Equals(key, UnresolvedSectionKey, StringComparison.OrdinalIgnoreCase))
        {
            return MapConstants.NoMapName;
        }

        return QuestBoardRenderHelpers.GetMapBucketLabel(key, mapDisplayName);
    }

    private static Dictionary<string, List<string>> BuildDependentsByQuestId(
        IReadOnlyDictionary<string, QuestBranchDto> questById)
    {
        var dependentsByQuestId = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in questById.Keys)
        {
            dependentsByQuestId[id] = new List<string>();
        }

        foreach (var q in questById.Values)
        {
            foreach (var p in q.PrerequisiteQuestIds ?? Array.Empty<string>())
            {
                if (!questById.ContainsKey(p))
                {
                    continue;
                }

                dependentsByQuestId[p].Add(q.QuestId);
            }
        }

        return dependentsByQuestId;
    }

    private static IEnumerable<string> ObjectiveMapKeys(MapRefDto? map)
    {
        if (map is null)
        {
            yield return UnresolvedSectionKey;
            yield break;
        }

        var rawIds = new List<string>();
        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            rawIds.Add(map.Id);
        }

        if (map.Ids is not null)
        {
            foreach (var id in map.Ids)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    rawIds.Add(id);
                }
            }
        }

        if (rawIds.Count == 0)
        {
            yield return UnresolvedSectionKey;
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawId in rawIds)
        {
            var normalized = QuestBoardRenderHelpers.NormalizeMapBucketId(rawId) ?? rawId;
            if (string.Equals(normalized, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase))
            {
                normalized = UnresolvedSectionKey;
            }

            if (seen.Add(normalized))
            {
                yield return normalized;
            }
        }
    }

    private static bool ObjectiveContainsMapKey(MapRefDto? map, string sectionKey)
        => ObjectiveMapKeys(map).Any(k => string.Equals(k, sectionKey, StringComparison.OrdinalIgnoreCase));

    private static void AppendQuestLinkColumn(
        StringBuilder sb,
        Func<string?, string> html,
        string title,
        IReadOnlyList<string> questIds,
        IReadOnlyDictionary<string, QuestBranchDto> questById)
    {
        sb.Append("<section class='qbQuestPaneInfoSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>").Append(html(title)).Append("</h4>");
        sb.Append("<ul class='qbQuestPaneInfoList'>");

        if (questIds.Count == 0)
        {
            sb.Append("<li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li>");
        }
        else
        {
            foreach (var questId in questIds)
            {
                var label = questById.TryGetValue(questId, out var quest) ? quest.Title : "(Unknown quest)";
                sb.Append("<li class='qbQuestPaneInfoItem'>").Append(html(label)).Append("</li>");
            }
        }

        sb.Append("</ul>");
        sb.Append("</section>");
    }

    private static void AppendRewardColumn(StringBuilder sb, Func<string?, string> html, IReadOnlyList<QuestRewardDto>? rewards)
    {
        sb.Append("<section class='qbQuestPaneInfoSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>Rewards</h4>");
        sb.Append("<ul class='qbQuestPaneInfoList'>");

        if (rewards is null || rewards.Count == 0)
        {
            sb.Append("<li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li>");
        }
        else
        {
            foreach (var reward in rewards)
            {
                sb.Append("<li class='qbQuestPaneInfoItem'>");
                var rewardLabel = reward.Label ?? string.Empty;
                var displayAmount = reward.Amount is not null ? reward.Amount.Value.ToString(CultureInfo.InvariantCulture) : null;

                if (string.IsNullOrWhiteSpace(displayAmount))
                {
                    displayAmount = TryExtractTraderRepAmount(rewardLabel);
                    if (!string.IsNullOrWhiteSpace(displayAmount))
                    {
                        rewardLabel = RemoveTraderRepAmount(rewardLabel);
                    }
                }

                if (!string.IsNullOrWhiteSpace(displayAmount))
                {
                    sb.Append("<span class='mono'>").Append(html(displayAmount)).Append("</span>");
                }

                sb.Append("<span>").Append(html(rewardLabel)).Append("</span>");

                sb.Append("</li>");
            }
        }

        sb.Append("</ul>");
        sb.Append("</section>");
    }

    private static string? TryExtractTraderRepAmount(string label)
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

    private static string RemoveTraderRepAmount(string label)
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

    private static void AppendObjectiveColumn(
        StringBuilder sb,
        Func<string?, string> html,
        string title,
        IReadOnlyList<QuestConditionNodeDto> objectives,
        bool isFailColumn)
    {
        sb.Append("<section class='qbQuestPaneInfoSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>").Append(html(title)).Append("</h4>");
        sb.Append("<ul class='qbQuestPaneInfoList'>");

        if (objectives.Count == 0)
        {
            sb.Append("<li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li>");
        }
        else
        {
            foreach (var objective in objectives)
            {
                sb.Append("<li class='qbQuestPaneInfoItem'>");
                // Fail conditions are not map-scoped; suppress map badges to avoid noisy "No Location".
                if (!isFailColumn)
                {
                    sb.Append("<span class='qbQuestPaneInfoBadge'>")
                        .Append(html(ResolveObjectiveMapName(objective.Map)))
                        .Append("</span>");
                }

                if (!isFailColumn && !string.IsNullOrWhiteSpace(objective.QuestType))
                {
                    sb.Append("<span>").Append(html(objective.QuestType)).Append("</span>");
                }

                sb.Append("<span class='mono'>")
                    .Append(html(objective.ConditionText ?? "(No description)"))
                    .Append("</span>");
                sb.Append("</li>");
            }
        }

        sb.Append("</ul>");
        sb.Append("</section>");
    }

    private static IEnumerable<QuestConditionNodeDto> FlattenObjectives(IReadOnlyList<QuestConditionNodeDto>? roots)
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
            var n = stack.Pop();
            yield return n;

            if (n.Children is null || n.Children.Count == 0)
            {
                continue;
            }

            for (var i = n.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(n.Children[i]);
            }
        }
    }

    private static string ResolveObjectiveMapName(MapRefDto? map)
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
}
