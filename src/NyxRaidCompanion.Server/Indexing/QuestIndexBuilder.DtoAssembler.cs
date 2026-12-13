using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed class QuestIndexDtoAssembler
{
    public QuestIndexQuestDto AssembleQuest(
        QuestDefinitionBuildModel definition,
        QuestObjectiveBuildModel objectiveBuild,
        QuestPrerequisiteBuildModel prerequisiteBuild,
        QuestRewardBuildModel rewardBuild,
        string? traderName,
        QuestEventMetadataDto? eventMetadata)
    {
        return new QuestIndexQuestDto(
            QuestId: definition.QuestId,
            QuestName: definition.InternalQuestName,
            NameLocaleKey: definition.NameLocaleKey,
            Name: definition.DisplayQuestName,
            TraderId: definition.TraderId,
            TraderName: traderName,
            DbLocation: definition.DbLocation,
            DisplayLocation: objectiveBuild.DisplayLocation,
            MinLevel: definition.MinLevel,
            StartRequirements: prerequisiteBuild.StartRequirements,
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
            FailObjectives: objectiveBuild.FailObjectives,
            FailRules: objectiveBuild.FailRules,
            Event: eventMetadata,
            IsModded: QuestSourceClassifier.Classify(definition.QuestId, definition.TraderId).IsModded);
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
        long buildDurationMs,
        string? localeCode = null)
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

        var indexVersion = QuestIndexBuilder.ComputeContentHash(apiVersion, stats, quests, localeCode);
        return new QuestIndexResponseDto(
            ApiVersion: apiVersion,
            IndexVersion: indexVersion,
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            BuildDurationMs: buildDurationMs,
            Stats: stats,
            Quests: quests);
    }
}
