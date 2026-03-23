using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Indexing;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Diagnostics;
using NyxsQuestTracker.Server.Maps;
using NyxsQuestTracker.Server.Status;
using SPTarkov.Server.Core.Models.Utils;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;
using SptQuestCondition = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestCondition;

namespace NyxsQuestTracker.Server.Indexing;

public sealed partial class QuestIndexBuilder
{
    private sealed record QuestDefinitionBuildModel(
        SptQuest Quest,
        string QuestId,
        string NameLocaleKey,
        string DisplayQuestName,
        string? TraderId,
        string? DbLocation,
        string RequiredSide,
        int? MinLevel,
        IReadOnlyList<SptQuestCondition> StartConditions,
        IReadOnlyList<object?> FinishConditions,
        IReadOnlyList<object?> FailConditions);

    private sealed record QuestObjectiveBuildModel(
        IReadOnlyList<QuestIndexObjectiveDto> Objectives,
        IReadOnlyList<QuestIndexObjectiveDto> FailObjectives,
        int RootCount,
        int LeafCount,
        QuestDisplayLocationDto DisplayLocation);

    private sealed record QuestPrerequisiteBuildModel(
        IReadOnlyList<QuestLinkDto> Links,
        int? AcceptDelaySecondsMin,
        int? AcceptDelaySecondsMax);

    private sealed record QuestRewardBuildModel(
        IReadOnlyList<QuestRewardDto> StartingItems,
        IReadOnlyList<QuestRewardDto> Rewards,
        IReadOnlyList<QuestRewardDto> FailRewards);

    private sealed class QuestDefinitionProjector
    {
        private readonly QuestIndexBuilder _owner;

        public QuestDefinitionProjector(QuestIndexBuilder owner)
        {
            _owner = owner;
        }

        public QuestDefinitionBuildModel? Project(
            SptQuest quest,
            string profileSide,
            QuestVisibilityStore.QuestVisibilitySettingsDto visibility,
            SptQuestConfigProvider.QuestConfigSnapshot questConfig,
            QuestIndexDiagnosticsCollector diagnostics,
            int maxValidQuestLevel)
        {
            var questId = quest.Id.ToString();
            var requiredSide = questConfig.TryGetRequiredSideOverride(questId) ?? NormalizeRequiredSide(quest.Side);
            if (!IsQuestVisibleForProfile(requiredSide, profileSide))
            {
                return null;
            }

            var eventCategory = _owner._eventQuestCatalogFile.GetCategory(questId);
            if (eventCategory != EventQuestCategory.None)
            {
                var showCategory = eventCategory switch
                {
                    EventQuestCategory.Christmas => visibility.ShowChristmasEventQuests,
                    EventQuestCategory.Halloween => visibility.ShowHalloweenEventQuests,
                    EventQuestCategory.MortarStrikes => visibility.ShowMortarStrikesEventQuests,
                    _ => visibility.ShowAllEventQuests,
                };

                if (!showCategory)
                {
                    return null;
                }
            }

            var nameLocaleKey = quest.Name ?? quest.QuestName ?? questId;
            var displayQuestName = _owner._displayNameResolver.QuestNameOrId(questId, nameLocaleKey);

            string? dbLocation;
            try { dbLocation = quest.Location; }
            catch { dbLocation = null; }

            string? traderId;
            try { traderId = quest.TraderId.ToString(); }
            catch { traderId = null; }

            var finishConditions = quest.Conditions?.AvailableForFinish ?? [];
            var startConditions = quest.Conditions?.AvailableForStart ?? [];
            var failConditions = quest.Conditions?.Fail ?? [];
            var minLevel = ExtractMinLevel(questId, displayQuestName, startConditions, diagnostics.MinLevelAnomalies, maxValidQuestLevel);

            return new QuestDefinitionBuildModel(
                quest,
                questId,
                nameLocaleKey,
                displayQuestName,
                traderId,
                dbLocation,
                requiredSide,
                minLevel,
                startConditions,
                finishConditions,
                failConditions);
        }
    }

    private sealed class QuestObjectiveExtractor
    {
        private readonly QuestIndexBuilder _owner;

        public QuestObjectiveExtractor(QuestIndexBuilder owner)
        {
            _owner = owner;
        }

        public QuestObjectiveBuildModel Extract(
            QuestDefinitionBuildModel definition,
            IReadOnlyDictionary<string, string?> questNameHintsById,
            MapCatalog? mapCatalog,
            MapResolutionCounters mapResolutionCounters,
            QuestIndexDiagnosticsCollector diagnostics)
        {
            var finishRoots = SerializeConditionRoots(definition.QuestId, definition.FinishConditions, "finish", diagnostics);
            var failRoots = SerializeConditionRoots(definition.QuestId, definition.FailConditions, "fail", diagnostics);

            var objectives = BuildObjectives(finishRoots, definition.QuestId, "Finish", diagnostics);
            var failObjectives = BuildObjectives(failRoots, definition.QuestId, "Fail", diagnostics);

            WarnOnEmptyRoots(definition.QuestId, objectives, failObjectives);

            objectives = _owner.PopulateObjectiveTexts(definition.QuestId, objectives, questNameHintsById, isFailObjectiveSet: false);
            failObjectives = _owner.PopulateObjectiveTexts(definition.QuestId, failObjectives, questNameHintsById, isFailObjectiveSet: true);
            objectives = _owner.PopulateObjectiveItemLabels(objectives);
            objectives = _owner.FinalizeObjectives(definition.QuestId, definition.DbLocation, objectives, mapCatalog, mapResolutionCounters);
            failObjectives = _owner.FinalizeObjectives(definition.QuestId, definition.DbLocation, failObjectives, mapCatalog, mapResolutionCounters);

            return new QuestObjectiveBuildModel(
                objectives,
                failObjectives,
                objectives.Count,
                objectives.Sum(o => o.Leaves.Count),
                DeriveDisplayLocation(objectives));
        }

        private List<JsonElement> SerializeConditionRoots(
            string questId,
            IReadOnlyList<object?> conditions,
            string category,
            QuestIndexDiagnosticsCollector diagnostics)
        {
            var roots = new List<JsonElement>(conditions.Count);
            foreach (var condition in conditions)
            {
                try
                {
                    if (condition is null)
                    {
                        throw new InvalidOperationException($"Quest {questId} has null {category} condition root.");
                    }

                    roots.Add(_owner.SerializeToJsonElement(condition));
                }
                catch (Exception ex)
                {
                    var typeName = condition?.GetType().FullName ?? "null";
                    var msg = $"Failed to serialize {category} condition ({typeName}) for quest {questId}: {ex.Message}";
                    diagnostics.BuildErrors.Add(msg);
                    _owner._logger.Error($"[Nyx''s Quest Tracker] {msg}\n{ex}");
                }
            }

            return roots;
        }

        private IReadOnlyList<QuestIndexObjectiveDto> BuildObjectives(
            IReadOnlyList<JsonElement> roots,
            string questId,
            string category,
            QuestIndexDiagnosticsCollector diagnostics)
        {
            try
            {
                return ConditionFlattener.BuildObjectives(roots, diagnostics.UnknownConditionTypes, diagnostics.ConditionDiagnostics);
            }
            catch (QuestDataBoundsException ex)
            {
                var msg = $"{category} condition bounds error for quest {questId}: {ex.Message} (path={ex.Path}, conditionType={ex.ConditionType})";
                diagnostics.BuildErrors.Add(msg);
                _owner._logger.Error($"[Nyx''s Quest Tracker] {msg}\n{ex}");
                return Array.Empty<QuestIndexObjectiveDto>();
            }
        }

        private void WarnOnEmptyRoots(
            string questId,
            IReadOnlyList<QuestIndexObjectiveDto> objectives,
            IReadOnlyList<QuestIndexObjectiveDto> failObjectives)
        {
            for (var i = 0; i < objectives.Count; i++)
            {
                if (objectives[i].Leaves.Count == 0)
                {
                    _owner._logger.Warning($"[Nyx''s Quest Tracker] Empty objective root emitted (questId={questId}, rootConditionId={objectives[i].RootConditionId}, rootConditionType={objectives[i].RootConditionType}).");
                }
            }

            for (var i = 0; i < failObjectives.Count; i++)
            {
                if (failObjectives[i].Leaves.Count == 0)
                {
                    _owner._logger.Warning($"[Nyx''s Quest Tracker] Empty fail objective root emitted (questId={questId}, rootConditionId={failObjectives[i].RootConditionId}, rootConditionType={failObjectives[i].RootConditionType}).");
                }
            }
        }
    }

    private sealed class QuestPrerequisiteExtractor
    {
        private readonly QuestIndexBuilder _owner;

        public QuestPrerequisiteExtractor(QuestIndexBuilder owner)
        {
            _owner = owner;
        }

        public QuestPrerequisiteBuildModel Extract(QuestDefinitionBuildModel definition, Dictionary<string, int> unknownConditionTypes)
        {
            var links = _owner.ExtractQuestLinks(definition.QuestId, definition.StartConditions.Cast<object?>().ToList(), definition.FailConditions, unknownConditionTypes);
            var (acceptDelayMinSeconds, acceptDelayMaxSeconds) = _owner.ExtractAcceptDelaySecondsRange(definition.QuestId, definition.StartConditions.Cast<object?>().ToList(), unknownConditionTypes);
            return new QuestPrerequisiteBuildModel(links, acceptDelayMinSeconds, acceptDelayMaxSeconds);
        }
    }

    private sealed class QuestRewardAssemblyService
    {
        private readonly QuestIndexBuilder _owner;

        public QuestRewardAssemblyService(QuestIndexBuilder owner)
        {
            _owner = owner;
        }

        public QuestRewardBuildModel Assemble(QuestDefinitionBuildModel definition)
        {
            JsonElement questJson;
            try
            {
                questJson = _owner._rewardExtractor.SerializeQuest(definition.Quest, _owner.SerializeToJsonElement);
            }
            catch
            {
                questJson = default;
            }

            var rewards = questJson.ValueKind == JsonValueKind.Object
                ? _owner._rewardExtractor.ExtractQuestSuccessRewards(questJson, definition.TraderId)
                : Array.Empty<QuestRewardDto>();
            var derivedAssortRewards = _owner._questAssortUnlockIndex.GetRewardsForQuest(definition.QuestId);
            var derivedProductionRewards = _owner._questProductionUnlockIndex.GetRewardsForQuest(definition.QuestId);
            rewards = _owner._rewardExtractor.MergeRewards(rewards, derivedAssortRewards, derivedProductionRewards);

            var startingItems = questJson.ValueKind == JsonValueKind.Object
                ? _owner._rewardExtractor.ExtractQuestStartedItemRewards(questJson)
                : Array.Empty<QuestRewardDto>();

            var failRewards = questJson.ValueKind == JsonValueKind.Object
                ? _owner._rewardExtractor.ExtractQuestFailRewards(questJson, definition.TraderId)
                : Array.Empty<QuestRewardDto>();

            return new QuestRewardBuildModel(startingItems, rewards, failRewards);
        }
    }

    private sealed class QuestIndexDiagnosticsCollector
    {
        public Dictionary<string, int> UnknownConditionTypes { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> BuildErrors { get; } = new(64);

        public ConditionDiagnosticsCollector ConditionDiagnostics { get; } = new();

        public List<MinLevelAnomalyDto> MinLevelAnomalies { get; } = new(16);

        public void Log(ISptLogger<NyxsQuestTrackerMod> logger)
        {
            if (BuildErrors.Count > 0)
            {
                var top = string.Join(" | ", BuildErrors.Take(8));
                logger.Error($"[Nyx''s Quest Tracker] Quest index build encountered {BuildErrors.Count} error(s). Top: {top}");
            }

            if (UnknownConditionTypes.Count > 0)
            {
                var unknownTop = string.Join(", ", UnknownConditionTypes
                    .OrderByDescending(kv => kv.Value)
                    .Take(10)
                    .Select(kv => $"{kv.Key}={kv.Value}"));
                logger.Warning($"[Nyx''s Quest Tracker] Unknown condition types observed (count={UnknownConditionTypes.Count}). Top: {unknownTop}");
            }
        }
    }

    private sealed class QuestIndexDtoAssembler
    {
        public QuestIndexQuestDto AssembleQuest(
            QuestDefinitionBuildModel definition,
            QuestObjectiveBuildModel objectiveBuild,
            QuestPrerequisiteBuildModel prerequisiteBuild,
            QuestRewardBuildModel rewardBuild,
            string? traderName)
        {
            return new QuestIndexQuestDto(
                QuestId: definition.QuestId,
                NameLocaleKey: definition.NameLocaleKey,
                Name: definition.DisplayQuestName,
                TraderId: definition.TraderId,
                TraderName: traderName,
                DbLocation: definition.DbLocation,
                DisplayLocation: objectiveBuild.DisplayLocation,
                MinLevel: definition.MinLevel,
                RequiredSide: definition.RequiredSide,
                AcceptDelaySecondsMin: prerequisiteBuild.AcceptDelaySecondsMin,
                AcceptDelaySecondsMax: prerequisiteBuild.AcceptDelaySecondsMax,
                StartingItems: rewardBuild.StartingItems,
                Rewards: rewardBuild.Rewards,
                FailRewards: rewardBuild.FailRewards,
                Links: prerequisiteBuild.Links,
                ObjectiveRootCount: objectiveBuild.RootCount,
                ObjectiveLeafCount: objectiveBuild.LeafCount,
                Status: 0,
                Objectives: objectiveBuild.Objectives,
                FailObjectives: objectiveBuild.FailObjectives);
        }

        public List<QuestIndexQuestDto> FinalizeQuestOrdering(List<QuestIndexQuestDto> quests)
        {
            return quests
                .OrderBy(q => q.TraderId is null)
                .ThenBy(q => q.TraderId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(q => q.QuestId, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public QuestIndexResponseDto AssembleResponse(
            string apiVersion,
            IReadOnlyList<QuestIndexQuestDto> quests,
            int totalObjectiveRoots,
            int totalObjectiveLeaves,
            MapResolutionCounters mapResolutionCounters,
            long buildDurationMs)
        {
            var stats = new QuestIndexStatsDto(
                QuestCount: quests.Count,
                ObjectiveRootCount: totalObjectiveRoots,
                ObjectiveLeafCount: totalObjectiveLeaves,
                MapResolvedLeafCount: mapResolutionCounters.Resolved,
                MapUnresolvedLeafCount: mapResolutionCounters.Unresolved,
                MapResolvedByLocationIdCount: mapResolutionCounters.ResolvedByLocationId,
                MapResolvedByZoneIdCount: mapResolutionCounters.ResolvedByZoneId,
                MapResolvedByAliasCount: mapResolutionCounters.ResolvedByAlias,
                MapResolvedByTargetCount: mapResolutionCounters.ResolvedByTarget);

            var indexVersion = ComputeContentHash(apiVersion, stats, quests);
            return new QuestIndexResponseDto(
                ApiVersion: apiVersion,
                IndexVersion: indexVersion,
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                BuildDurationMs: buildDurationMs,
                Stats: stats,
                Quests: quests);
        }
    }


    private sealed class QuestConditionTreeScanner
    {
        private readonly QuestIndexBuilder _owner;

        public QuestConditionTreeScanner(QuestIndexBuilder owner)
        {
            _owner = owner;
        }

        public IReadOnlyList<QuestLinkDto> ExtractQuestLinks(
                string questId,
                IReadOnlyList<object?> startConditions,
                IReadOnlyList<object?> failConditions,
                Dictionary<string, int> unknownConditionTypes)
        {
            var links = new List<QuestLinkDto>();
            var dedupe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddLink(string kind, string targetQuestId, IReadOnlyList<int>? statuses)
            {
                if (string.IsNullOrWhiteSpace(targetQuestId))
                {
                    return;
                }

                // Normalize status ordering for stable dedupe keys and stable client output.
                if (statuses is not null)
                {
                    statuses = statuses.OrderBy(s => s).ToArray();
                }

                var key = statuses is null
                    ? $"{kind}:{targetQuestId}"
                    : $"{kind}:{targetQuestId}:{string.Join(',', statuses)}";

                if (!dedupe.Add(key))
                {
                    return;
                }

                links.Add(new QuestLinkDto(kind, targetQuestId.Trim(), statuses));
            }

            foreach (var root in SafeSerializeConditionRoots(startConditions, unknownConditionTypes, questId, "start"))
            {
                ScanForQuestLinks(root, kind: QuestLinkKinds.Prerequisite, AddLink);
            }

            foreach (var root in SafeSerializeConditionRoots(failConditions, unknownConditionTypes, questId, "fail"))
            {
                ScanForQuestLinks(root, kind: QuestLinkKinds.FailsWhenTargetStatus, AddLink);
            }

            // Stable ordering for client diffing.
            return links
                .OrderBy(l => l.Kind, StringComparer.OrdinalIgnoreCase)
                .ThenBy(l => l.TargetQuestId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(l => l.TargetStatuses is null ? string.Empty : string.Join(',', l.TargetStatuses), StringComparer.Ordinal)
                .ToList();
        }

        public IEnumerable<JsonElement> SafeSerializeConditionRoots(
                IReadOnlyList<object?> conditions,
                Dictionary<string, int> unknownConditionTypes,
                string questId,
                string category)
        {
            _ = unknownConditionTypes; // retained for signature compatibility; serialization is now fail-fast.

            if (conditions.Count == 0)
            {
                return Array.Empty<JsonElement>();
            }

            var results = new List<JsonElement>(conditions.Count);

            foreach (var cond in conditions)
            {
                if (cond is null)
                {
                    throw new QuestDataBoundsException(
                        message: $"Quest {questId} has null {category} condition root.",
                        questId: questId,
                        category: category);
                }

                try
                {
                    results.Add(_owner.SerializeToJsonElement(cond));
                }
                catch (Exception ex)
                {
                    var typeName = cond.GetType().FullName ?? "<unknown>";
                    throw new QuestDataBoundsException(
                        message: $"Failed to serialize {category} condition ({typeName}) for quest {questId}.",
                        questId: questId,
                        category: category,
                        innerException: ex);
                }
            }

            return results;
        }

        public (int? MinSeconds, int? MaxSeconds) ExtractAcceptDelaySecondsRange(
                string questId,
                IReadOnlyList<object?> startConditions,
                Dictionary<string, int> unknownConditionTypes)
        {
            int? maxMin = null;
            int? maxMax = null;

            void Consider(int minSeconds, int maxSeconds)
            {
                if (minSeconds < 0)
                {
                    return;
                }

                maxMin = maxMin.HasValue ? Math.Max(maxMin.Value, minSeconds) : minSeconds;
                maxMax = maxMax.HasValue ? Math.Max(maxMax.Value, maxSeconds) : maxSeconds;
            }

            foreach (var root in SafeSerializeConditionRoots(startConditions, unknownConditionTypes, questId, "start"))
            {
                ScanForAcceptDelayRanges(root, Consider);
            }

            return (maxMin, maxMax);
        }

        public static void ScanForQuestLinks(JsonElement element, string kind, Action<string, string, IReadOnlyList<int>?> emit)
        {
            // Walk the JSON payload looking for condition objects where conditionType == "Quest".
            // Recurse over all properties/arrays to tolerate modded shapes.
            if (element.ValueKind == JsonValueKind.Object)
            {
                string? conditionType = null;
                if (element.TryGetProperty("conditionType", out var ct) && ct.ValueKind == JsonValueKind.String)
                {
                    conditionType = ct.GetString();
                }

                if (conditionType is not null && conditionType.Equals("Quest", StringComparison.OrdinalIgnoreCase))
                {
                    // SPT quest conditions normally use a scalar "target" questId, but some packs emit an array of questIds.
                    // Treat both shapes as strict/authoritative and emit one link per target questId.
                    var targetQuestIds = new List<string>(capacity: 1);
                    if (element.TryGetProperty("target", out var target))
                    {
                        if (target.ValueKind == JsonValueKind.String)
                        {
                            var s = target.GetString();
                            if (!string.IsNullOrWhiteSpace(s))
                            {
                                targetQuestIds.Add(s);
                            }
                        }
                        else if (target.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in target.EnumerateArray())
                            {
                                if (item.ValueKind != JsonValueKind.String)
                                {
                                    continue;
                                }

                                var s = item.GetString();
                                if (!string.IsNullOrWhiteSpace(s))
                                {
                                    targetQuestIds.Add(s);
                                }
                            }
                        }
                    }

                    IReadOnlyList<int>? statuses = null;
                    if (element.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.Array)
                    {
                        var list = new List<int>();
                        foreach (var v in st.EnumerateArray())
                        {
                            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i))
                            {
                                list.Add(i);
                            }
                        }

                        if (list.Count > 0)
                        {
                            statuses = list;
                        }
                    }

                    if (targetQuestIds.Count > 0)
                    {
                        foreach (var t in targetQuestIds)
                        {
                            emit(kind, t, statuses);
                        }
                    }
                }

                foreach (var prop in element.EnumerateObject())
                {
                    ScanForQuestLinks(prop.Value, kind, emit);
                }

                return;
            }

            if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    ScanForQuestLinks(item, kind, emit);
                }
            }
        }

        public static void ScanForAcceptDelayRanges(JsonElement element, Action<int, int> emit)
        {
            static bool TryGetInt(JsonElement e, out int value)
            {
                value = 0;
                if (e.ValueKind == JsonValueKind.Number)
                {
                    if (e.TryGetInt32(out value))
                    {
                        return true;
                    }

                    // Some packs may emit floats; coerce deterministically.
                    if (e.TryGetDouble(out var d))
                    {
                        value = (int)Math.Round(d);
                        return true;
                    }

                    return false;
                }

                if (e.ValueKind == JsonValueKind.String)
                {
                    var s = e.GetString();
                    return int.TryParse(s, out value);
                }

                return false;
            }

            if (element.ValueKind == JsonValueKind.Object)
            {
                string? conditionType = null;
                if (element.TryGetProperty("conditionType", out var ct) && ct.ValueKind == JsonValueKind.String)
                {
                    conditionType = ct.GetString();
                }

                if (conditionType is not null && conditionType.Equals("Quest", StringComparison.OrdinalIgnoreCase))
                {
                    if (element.TryGetProperty("availableAfter", out var aa) && TryGetInt(aa, out var availableAfterSeconds))
                    {
                        var dispersionSeconds = 0;
                        if (element.TryGetProperty("dispersion", out var ds) && TryGetInt(ds, out var d))
                        {
                            dispersionSeconds = d;
                        }

                        var minSeconds = availableAfterSeconds;
                        var maxSeconds = availableAfterSeconds + Math.Max(0, dispersionSeconds);
                        emit(minSeconds, maxSeconds);
                    }
                }

                // Recurse into all properties to tolerate modded shapes.
                foreach (var prop in element.EnumerateObject())
                {
                    ScanForAcceptDelayRanges(prop.Value, emit);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    ScanForAcceptDelayRanges(item, emit);
                }
            }
        }
    }

    private sealed class QuestObjectiveMapFinalizer
    {
        private readonly QuestIndexBuilder _owner;

        public QuestObjectiveMapFinalizer(QuestIndexBuilder owner)
        {
            _owner = owner;
        }

        public IReadOnlyList<QuestIndexObjectiveDto> Finalize(
                string questId,
                string? dbLocation,
                IReadOnlyList<QuestIndexObjectiveDto> objectives,
                MapCatalog? catalog,
                MapResolutionCounters counters)
        {
            if (objectives.Count == 0)
            {
                return objectives;
            }

            var finalized = new List<QuestIndexObjectiveDto>(objectives.Count);



            // Preserve the DB array order for objective roots (AvailableForFinish order).
            // We do this in two phases so ExitStatus can infer map scope from prerequisite gating.
            var provisionalObjectives = new List<(QuestIndexObjectiveDto Objective, List<QuestIndexObjectiveLeafDto> Leaves)>(objectives.Count);

            QuestIndexObjectiveLeafDto ApplyQuestItemHints(QuestIndexObjectiveLeafDto l)
            {
                if (l.RequiredItems is null || l.RequiredItems.Count == 0)
                {
                    return l;
                }

                // Mark item requirements that exclusively target quest items.
                // This drives:
                //  - zone-catalog harvesting (type=item, questItem=true),
                //  - leaving Find/Handover map resolution unresolved until manually curated, and
                //  - excluding quest items from the Progress → Items tab.
                var updatedReqs = new List<QuestItemRequirementDto>(l.RequiredItems.Count);
                var anyQuestItemReq = false;
                string? singleQuestItemTpl = null;

                foreach (var req in l.RequiredItems)
                {
                    if (req is null || req.TargetItemTpls is null || req.TargetItemTpls.Count == 0)
                    {
                        continue;
                    }

                    var allQuestItems = true;
                    for (var i = 0; i < req.TargetItemTpls.Count; i++)
                    {
                        var tpl = req.TargetItemTpls[i];
                        if (!_owner._displayNameResolver.IsQuestItemTpl(tpl))
                        {
                            allQuestItems = false;
                            break;
                        }
                    }

                    var updatedReq = req with { IsQuestItem = allQuestItems ? true : null };
                    updatedReqs.Add(updatedReq);

                    if (allQuestItems)
                    {
                        anyQuestItemReq = true;

                        // Only provide a resolution token when the requirement is unambiguous.
                        if (req.TargetItemTpls.Count == 1)
                        {
                            singleQuestItemTpl ??= req.TargetItemTpls[0];
                        }
                        else
                        {
                            // Multiple quest-item candidates: do not choose a token automatically.
                            singleQuestItemTpl = null;
                        }
                    }
                }

                var updatedLeaf = l with { RequiredItems = updatedReqs };

                if (!anyQuestItemReq || string.IsNullOrWhiteSpace(singleQuestItemTpl))
                {
                    return updatedLeaf;
                }

                // Only use the item tpl as a "zone token" for item-acquisition leaves.
                // Do NOT attach quest-item tpl tokens to hand-in leaves; they would inherit the find location
                // and incorrectly show a concrete map for turn-in objectives.
                var t = (updatedLeaf.ConditionType ?? string.Empty).Trim();
                if (t.Equals("FindItem", StringComparison.OrdinalIgnoreCase) ||
                    t.Equals("CollectItem", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(updatedLeaf.ZoneId))
                    {
                        updatedLeaf = updatedLeaf with { ZoneId = singleQuestItemTpl };
                    }
                }

                return updatedLeaf;
            }


            // Phase 1: resolve each leaf independently.
            foreach (var objective in objectives)
            {
                var provisional = new List<QuestIndexObjectiveLeafDto>(objective.Leaves.Count);

                foreach (var leaf in objective.Leaves)
                {
                    // Propagate quest-level location scope into leaves that do not already carry a location hint.
                    // Some quests use MongoId-style location values; MapIdentityRegistry will canonicalize later.
                    var leafForResolution = ApplyQuestItemHints(leaf);

                    if (string.IsNullOrWhiteSpace(leafForResolution.LocationId) &&
                        !string.IsNullOrWhiteSpace(dbLocation) &&
                        !dbLocation.Equals("any", StringComparison.OrdinalIgnoreCase))
                    {
                        leafForResolution = leafForResolution with { LocationId = dbLocation };
                    }

                    var map = _owner._objectiveMapAssigner.ResolveMap(questId, leafForResolution);
                    var objectiveId = $"{questId}:{leafForResolution.ConditionId}";

                    map = _owner.NormalizeMapRef(map);
                    var isKnown = NyxsQuestTracker.Core.Indexing.QuestConditionTypes.IsKnown(leaf.ConditionType);
                    var resolution = !isKnown
                        ? ObjectiveResolutionState.Unknown
                        : (map.Source != MapSource.Unresolved && map.Source != MapSource.CatalogUnavailable
                            ? ObjectiveResolutionState.Resolved
                            : ObjectiveResolutionState.Unresolved);

                    provisional.Add(leafForResolution with
                    {
                        ObjectiveId = objectiveId,
                        Map = map,
                        Resolution = resolution,
                    });
                }

                provisionalObjectives.Add((objective, provisional));
            }

            // Build a prerequisite lookup for this quest: conditionId -> resolved map.
            // This lets ExitStatus inherit location scope from its CompleteCondition gating.
            var mapByConditionId = new Dictionary<string, MapRefDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var (objective, leaves) in provisionalObjectives)
            {
                foreach (var leaf in leaves)
                {
                    if (string.IsNullOrWhiteSpace(leaf.ConditionId) || leaf.Map is null)
                    {
                        continue;
                    }

                    // First-come wins deterministically (flattener traversal + root ordering).
                    if (!mapByConditionId.ContainsKey(leaf.ConditionId))
                    {
                        mapByConditionId[leaf.ConditionId] = leaf.Map;
                    }
                }
            }

            // Phase 1.5: parent-scope inference for tokenless child leaves.
            // Some quest structures (notably VisitPlace) omit any zone/location hint and rely on being grouped under
            // a parent condition that DOES carry a zone/location. When the leaf has a parentId and the parent resolved
            // deterministically (single or multiple maps), inherit that scope.
            for (var i = 0; i < provisionalObjectives.Count; i++)
            {
                var (objective, leaves) = provisionalObjectives[i];
                var updated = new List<QuestIndexObjectiveLeafDto>(leaves.Count);
                var changed = false;

                foreach (var leaf in leaves)
                {
                    if (leaf.Map is null ||
                        (leaf.Map.Source != MapSource.Unresolved && leaf.Map.Source != MapSource.CatalogUnavailable) ||
                        string.IsNullOrWhiteSpace(leaf.ParentId))
                    {
                        updated.Add(leaf);
                        continue;
                    }

                    if (!mapByConditionId.TryGetValue(leaf.ParentId, out var parentMap))
                    {
                        updated.Add(leaf);
                        continue;
                    }

                    if (parentMap.Source == MapSource.Unresolved || parentMap.Source == MapSource.CatalogUnavailable)
                    {
                        updated.Add(leaf);
                        continue;
                    }

                    // Preserve multiple-map payloads, but mark the source as inference.
                    var inferred = parentMap.Source == MapSource.MultipleMaps
                        ? parentMap with { Source = MapSource.SiblingInference }
                        : _owner.NormalizeMapRef(new MapRefDto(parentMap.Id, null, MapSource.SiblingInference));

                    var isKnown = NyxsQuestTracker.Core.Indexing.QuestConditionTypes.IsKnown(leaf.ConditionType);
                    var resolution = !isKnown
                        ? ObjectiveResolutionState.Unknown
                        : ObjectiveResolutionState.Resolved;

                    updated.Add(leaf with { Map = inferred, Resolution = resolution });
                    changed = true;
                }

                if (changed)
                {
                    provisionalObjectives[i] = (objective, updated);
                }
            }

            // Build a quest-level eligible map set from any explicit multi-map hints.
            // The quest DB frequently expresses "eligible maps" as a Location.target list under one CounterCreator
            // objective (often paired with HealthEffect), while other objectives in the same quest omit a location hint.
            // ConditionFlattener collapses list-valued targets into comma-delimited strings and stores them in LocationId
            // for CounterCreator leaves; therefore, we must harvest eligible maps from both:
            //  1) explicit Location leaves (when present), and
            //  2) any comma-delimited LocationId hints that expand to multiple concrete maps.
            var eligibleMapIds = new List<string>();

            static void AddEligibleMapsFromCommaList(string commaList, List<string> sink)
            {
                if (string.IsNullOrWhiteSpace(commaList))
                {
                    return;
                }

                var canonicalIds = new List<string>();
                foreach (var raw in commaList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var c = MapIdentityRegistry.TryResolveCanonicalId(raw);
                    if (string.IsNullOrWhiteSpace(c))
                    {
                        continue;
                    }

                    if (!canonicalIds.Contains(c, StringComparer.OrdinalIgnoreCase))
                    {
                        canonicalIds.Add(c);
                    }
                }

                if (canonicalIds.Count < 3)
                {
                    return;
                }

                foreach (var id in canonicalIds)
                {
                    if (!sink.Contains(id, StringComparer.OrdinalIgnoreCase))
                    {
                        sink.Add(id);
                    }
                }
            }

            foreach (var (_, leaves) in provisionalObjectives)
            {
                foreach (var leaf in leaves)
                {
                    if (leaf.Map is not null &&
                        string.Equals(leaf.ConditionType, "Location", StringComparison.OrdinalIgnoreCase) &&
                        leaf.Map.Source == MapSource.MultipleMaps &&
                        leaf.Map.Ids is not null &&
                        leaf.Map.Ids.Count >= 3)
                    {
                        foreach (var id in leaf.Map.Ids)
                        {
                            if (string.IsNullOrWhiteSpace(id))
                            {
                                continue;
                            }

                            if (!eligibleMapIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                            {
                                eligibleMapIds.Add(id);
                            }
                        }

                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(leaf.LocationId) && leaf.LocationId.Contains(','))
                    {
                        AddEligibleMapsFromCommaList(leaf.LocationId, eligibleMapIds);
                    }
                }
            }

            MapRefDto? eligibleMapRef = null;
            if (eligibleMapIds.Count >= 3)
            {
                var names = eligibleMapIds
                    .Select(id => _owner._mapLocale.GetDisplayName(id) ?? id)
                    .ToList();

                eligibleMapRef = new MapRefDto(
                    Id: null,
                    Name: null,
                    Source: MapSource.MultipleMaps,
                    Ids: eligibleMapIds,
                    Names: names);
            }

            // Pre-compute a simple per-objective "scope" for sequence inference.
            // If an objective has exactly one concrete map id across its leaves (excluding unresolved and synthetic ids), use it.
            // Otherwise, it does not contribute a deterministic scope.
            var objectiveScopeIds = new List<string?>(provisionalObjectives.Count);
            foreach (var (_, leaves) in provisionalObjectives)
            {
                var ids = leaves
                    .Select(l => l.Map?.Id)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Where(id => !string.Equals(id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase))
                    .Where(id => !string.Equals(id, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase))
                    .Where(id => !string.Equals(id, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase))
                    .Where(id => !string.Equals(id, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase))
                    .Where(id => !string.Equals(id, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase))
                    .Where(id => !string.Equals(id, MapConstants.SellId, StringComparison.OrdinalIgnoreCase))
                    .Where(id => !string.Equals(id, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase))
                    .Where(id => !string.Equals(id, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase))
                    .Where(id => !string.Equals(id, MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase))
                    .Where(id => !string.Equals(id, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase))
                    .Where(id => !string.Equals(id, MapConstants.ArenaId, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                objectiveScopeIds.Add(ids.Count == 1 ? ids[0] : null);
            }

            // Phase 2: ExitStatus needs special location inference.
            // 1) If paired with ExitName, resolve the ExitName via quest-zones exit entries.
            // 2) Otherwise, infer from the (unique) resolved map of other sibling leaves in the same objective.
            // 3) Otherwise, if ExitStatus is gated by CompleteCondition(target), infer from the (unique) resolved map
            //    of its prerequisite targets.

            for (var objectiveIndex = 0; objectiveIndex < provisionalObjectives.Count; objectiveIndex++)
            {
                var (objective, provisional) = provisionalObjectives[objectiveIndex];

                var exitNameCandidates = provisional
                    .Where(l => string.Equals(l.ConditionType, "ExitName", StringComparison.OrdinalIgnoreCase))
                    .Select(l => l.ExitName)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var siblingResolvedMapIds = provisional
                    .Where(l => !string.Equals(l.ConditionType, "ExitStatus", StringComparison.OrdinalIgnoreCase))
                    .Select(l => l.Map?.Id)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var updatedLeaves = new List<QuestIndexObjectiveLeafDto>(provisional.Count);

                foreach (var leaf in provisional)
                {
                    if (!string.Equals(leaf.ConditionType, "ExitStatus", StringComparison.OrdinalIgnoreCase) || leaf.Map is null)
                    {
                        counters.Observe(leaf);
                        updatedLeaves.Add(leaf);
                        continue;
                    }

                    if (leaf.Map.Source != MapSource.Unresolved && leaf.Map.Source != MapSource.CatalogUnavailable)
                    {
                        counters.Observe(leaf);
                        updatedLeaves.Add(leaf);
                        continue;
                    }

                    // Prefer explicit exitName on the leaf, otherwise use the paired ExitName if unambiguous.
                    var exitName = !string.IsNullOrWhiteSpace(leaf.ExitName)
                        ? leaf.ExitName
                        : (exitNameCandidates.Count == 1 ? exitNameCandidates[0] : null);

                    MapRefDto? inferred = null;


                    if (!string.IsNullOrWhiteSpace(exitName))
                    {
                        var exfilMap = _owner._objectiveMapAssigner.ResolveMap(
                            questId,
                            leaf with { ConditionType = "ExitName", Target = exitName, ExitName = exitName });

                        if (exfilMap.Source != MapSource.Unresolved && exfilMap.Source != MapSource.CatalogUnavailable)
                        {
                            inferred = _owner.NormalizeMapRef(exfilMap);
                        }
                    }

                    if (inferred is null && siblingResolvedMapIds.Count == 1)
                    {
                        inferred = _owner.NormalizeMapRef(new MapRefDto(siblingResolvedMapIds[0], null, MapSource.SiblingInference));
                    }
                    else
                    {
                        // Prerequisite inference: if gated by CompleteCondition(target), inherit the unique prerequisite map.
                        var gatedBy = leaf.VisibilityConditionTargets ?? Array.Empty<string>();
                        if (gatedBy.Count > 0)
                        {
                            MapRefDto? candidate = null;

                            foreach (var targetId in gatedBy)
                            {
                                if (string.IsNullOrWhiteSpace(targetId))
                                {
                                    continue;
                                }

                                if (!mapByConditionId.TryGetValue(targetId, out var targetMap))
                                {
                                    continue;
                                }

                                if (targetMap.Source == MapSource.Unresolved || targetMap.Source == MapSource.CatalogUnavailable)
                                {
                                    continue;
                                }

                                if (candidate is null)
                                {
                                    candidate = targetMap;
                                    continue;
                                }

                                // Require the prerequisite maps to collapse to a single deterministic candidate.
                                var sameSingle = !string.IsNullOrWhiteSpace(candidate.Id) &&
                                                 !string.IsNullOrWhiteSpace(targetMap.Id) &&
                                                 string.Equals(candidate.Id, targetMap.Id, StringComparison.OrdinalIgnoreCase);

                                var sameMultiple = candidate.Source == MapSource.MultipleMaps &&
                                                   targetMap.Source == MapSource.MultipleMaps &&
                                                   candidate.Ids is not null && targetMap.Ids is not null &&
                                                   candidate.Ids.SequenceEqual(targetMap.Ids, StringComparer.OrdinalIgnoreCase);

                                if (sameSingle || sameMultiple)
                                {
                                    continue;
                                }

                                candidate = null;
                                break;
                            }

                            if (candidate is not null)
                            {
                                inferred = candidate.Source == MapSource.MultipleMaps
                                    ? candidate with { Source = MapSource.SiblingInference }
                                    : _owner.NormalizeMapRef(new MapRefDto(candidate.Id, null, MapSource.SiblingInference));
                            }
                        }

                        // Sequence inference: if an ExitStatus objective is surrounded by location-scoped objectives,
                        // inherit the nearest (prefer forward) concrete map scope.
                        if (inferred is null)
                        {
                            for (var d = 1; d < objectiveScopeIds.Count; d++)
                            {
                                var forward = objectiveIndex + d;
                                if (forward < objectiveScopeIds.Count && objectiveScopeIds[forward] is not null)
                                {
                                    inferred = _owner.NormalizeMapRef(new MapRefDto(objectiveScopeIds[forward], null, MapSource.SiblingInference));
                                    break;
                                }

                                var back = objectiveIndex - d;
                                if (back >= 0 && objectiveScopeIds[back] is not null)
                                {
                                    inferred = _owner.NormalizeMapRef(new MapRefDto(objectiveScopeIds[back], null, MapSource.SiblingInference));
                                    break;
                                }
                            }
                        }

                        // Eligible map allow-list inference: apply a quest-level location allow-list when present.
                        if (inferred is null && eligibleMapRef is not null)
                        {
                            inferred = eligibleMapRef with { Source = MapSource.RuleBased };
                        }
                    }

                    // Sequence inference: if no other deterministic hints exist, infer from the nearest objective
                    // in this quest that resolved to exactly one concrete map.
                    // Prefer the closest objective by index distance, scanning outward.
                    if (inferred is null)
                    {
                        for (var distance = 1; distance < provisionalObjectives.Count; distance++)
                        {
                            var prior = objectiveIndex - distance;
                            var next = objectiveIndex + distance;

                            string? scope = null;
                            if (next < objectiveScopeIds.Count)
                            {
                                scope = objectiveScopeIds[next];
                            }

                            if (scope is null && prior >= 0)
                            {
                                scope = objectiveScopeIds[prior];
                            }

                            if (!string.IsNullOrWhiteSpace(scope))
                            {
                                inferred = _owner.NormalizeMapRef(new MapRefDto(scope, null, MapSource.SiblingInference));
                                break;
                            }
                        }
                    }

                    // Eligible-map inference: if the quest provides an explicit multi-map allow-list and the
                    // ExitStatus objective has no map hint, scope it to that allow-list.
                    if (inferred is null && eligibleMapRef is not null)
                    {
                        inferred = eligibleMapRef with { Source = MapSource.RuleBased };
                    }

                    // Final fallback: some quests intentionally allow extracting from *any* map (no ExitName/Location/InZone
                    // hints, no prerequisite gating, and no other deterministic map-scoped objectives).
                    // In those cases, leaving ExitStatus as Unresolved is misleading; treat it as the synthetic
                    // Any Location map.
                    //
                    // IMPORTANT: Only apply this when the quest itself provides no deterministic concrete map scope.
                    // If the quest has other map-scoped objectives, keep ExitStatus unresolved so the UI continues
                    // to surface missing inference/mapping rather than silently broadening the scope.
                    if (inferred is null)
                    {
                        var questHasAnyDeterministicMapScope = objectiveScopeIds.Any(id => !string.IsNullOrWhiteSpace(id));
                        if (!questHasAnyDeterministicMapScope)
                        {
                            inferred = ObjectiveMapTables.AnyLocation() with { Source = MapSource.RuleBased };
                        }
                    }

                    if (inferred is null)
                    {
                        counters.Observe(leaf);
                        updatedLeaves.Add(leaf);
                        continue;
                    }

                    var isKnown = NyxsQuestTracker.Core.Indexing.QuestConditionTypes.IsKnown(leaf.ConditionType);
                    var resolution = !isKnown
                        ? ObjectiveResolutionState.Unknown
                        : ObjectiveResolutionState.Resolved;

                    var updated = leaf with
                    {
                        Map = inferred,
                        Resolution = resolution,
                    };

                    counters.Observe(updated);
                    updatedLeaves.Add(updated);
                }

                // After maps + locale texts are finalized, observe quest zone tokens (no inference).
                foreach (var leaf in updatedLeaves)
                {
                    _owner.ObserveQuestZones(questId: questId, leaf: leaf);
                }

                // Preserve flattener traversal order for leaves (fixed schema container traversal).
                finalized.Add(objective with { Leaves = updatedLeaves });
            }

            return finalized;
        }
    }

}
