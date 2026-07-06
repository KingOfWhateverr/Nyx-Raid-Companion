using System;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class QuestIndexDiagnosticsService
{
    private readonly QuestIndexBuildPipeline _buildPipeline;
    private readonly QuestIndexBuildCache _buildCache;

    public QuestIndexDiagnosticsService(
        QuestIndexBuildPipeline buildPipeline,
        QuestIndexBuildCache buildCache)
    {
        _buildPipeline = buildPipeline;
        _buildCache = buildCache;
    }

    public ConditionDiagnosticsResponseDto GetOrBuildConditionDiagnostics(bool forceRebuild = false)
    {
        _buildPipeline.GetOrBuild(forceRebuild);
        return _buildCache.GetConditionDiagnosticsOrDefault(QuestIndexDiagnosticsDefaults.BuildNoMapCatalogDiagnostics());
    }

    public MinLevelDiagnosticsResponseDto GetOrBuildMinLevelDiagnostics(bool forceRebuild = false)
    {
        _buildPipeline.GetOrBuild(forceRebuild);
        return _buildCache.GetMinLevelDiagnosticsOrDefault(QuestIndexProvider.MaxValidQuestLevel);
    }

    public QuestDiagnosticsResponseDto? TryGetQuestDiagnostics(string questId, bool forceRebuild = false)
    {
        var index = _buildPipeline.GetOrBuild(forceRebuild);
        var quest = index.Quests.FirstOrDefault(q => q.QuestId.Equals(questId, StringComparison.OrdinalIgnoreCase));
        if (quest is null)
        {
            return null;
        }

        var leaves = quest.Objectives.SelectMany(o => o.Leaves).ToList();
        var resolved = leaves.Count(l => l.Map is not null && l.Map.Source != MapSource.Unresolved && l.Map.Source != MapSource.CatalogUnavailable);
        var unresolved = leaves.Count - resolved;

        return new QuestDiagnosticsResponseDto(
            GeneratedAtUtc: index.GeneratedAtUtc,
            QuestId: quest.QuestId,
            Name: quest.Name,
            TraderId: quest.TraderId,
            ObjectiveRootCount: quest.ObjectiveRootCount,
            ObjectiveLeafCount: quest.ObjectiveLeafCount,
            MapResolvedLeafCount: resolved,
            MapUnresolvedLeafCount: unresolved,
            Objectives: quest.Objectives);
    }
}
