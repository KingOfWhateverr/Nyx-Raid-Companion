using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]
public sealed partial class QuestIndexProvider : IOnLoad
{
    internal const string CurrentApiVersion = "1";

    // Escape from Tarkov currently caps PMC level at 79. Any extracted quest level above this is treated as invalid.
    internal const int MaxValidQuestLevel = 79;

    internal readonly QuestIndexRuntimeState _runtimeState;
    internal readonly QuestIndexSourceReader _questSourceReader;
    internal readonly QuestIndexBuildPipeline _buildPipeline;
    internal readonly QuestIndexWarmupService _warmupService;
    internal readonly QuestIndexDiagnosticsService _diagnosticsService;
    internal readonly QuestTreeDebugService _treeDebugService;
    internal readonly SptDisplayNameResolver _displayNameResolver;

    public sealed record IndexBuildStateSnapshot(
        string State,
        string? StartedUtc,
        string? CompletedUtc,
        string? LastError);

    public IndexBuildStateSnapshot GetIndexBuildStateSnapshot()
    {
        var (state, startedTicks, completedTicks, lastError) = _runtimeState.GetBuildStateSnapshot();

        var started = startedTicks == 0 ? null : new DateTime(startedTicks, DateTimeKind.Utc).ToString("O");
        var completed = completedTicks == 0 ? null : new DateTime(completedTicks, DateTimeKind.Utc).ToString("O");

        return new IndexBuildStateSnapshot(state.ToString(), started, completed, lastError);
    }

    public bool IsIndexBuildInProgress => _runtimeState.IsBuildInProgress;

    public QuestIndexProvider(
        QuestIndexRuntimeState runtimeState,
        QuestIndexSourceReader questSourceReader,
        QuestIndexBuildPipeline buildPipeline,
        QuestIndexWarmupService warmupService,
        QuestIndexDiagnosticsService diagnosticsService,
        QuestTreeDebugService treeDebugService,
        SptDisplayNameResolver displayNameResolver)
    {
        _runtimeState = runtimeState;
        _questSourceReader = questSourceReader;
        _buildPipeline = buildPipeline;
        _warmupService = warmupService;
        _diagnosticsService = diagnosticsService;
        _treeDebugService = treeDebugService;
        _displayNameResolver = displayNameResolver;
    }

    public bool TryKickoffRebuildAsync(string trigger)
    {
        return _warmupService.TryKickoffRebuildAsync(trigger);
    }

    public void KickoffStartupWarmAsync()
    {
        _warmupService.KickoffStartupWarmAsync();
    }

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        KickoffStartupWarmAsync();
        return Task.CompletedTask;
    }

    internal Task CurrentBackgroundWork => _warmupService.CurrentBackgroundWork;

    public QuestTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
    {
        return _buildPipeline.GetOrBuildTree(forceRebuild);
    }

    public IReadOnlyList<SptQuest> GetRawQuestsFromDb()
    {
        // Do not cache here; callers use this for debugging the live DB shape.
        return _questSourceReader.GetRawQuestsFromDb();
    }

    public QuestIndexResponseDto GetOrBuild(bool forceRebuild = false)
    {
        return _buildPipeline.GetOrBuild(forceRebuild);
    }

    public QuestIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger)
    {
        return _buildPipeline.GetOrBuild(forceRebuild, trigger);
    }

    public ConditionDiagnosticsResponseDto GetOrBuildConditionDiagnostics(bool forceRebuild = false)
    {
        return _diagnosticsService.GetOrBuildConditionDiagnostics(forceRebuild);
    }

    public MinLevelDiagnosticsResponseDto GetOrBuildMinLevelDiagnostics(bool forceRebuild = false)
    {
        return _diagnosticsService.GetOrBuildMinLevelDiagnostics(forceRebuild);
    }

    public QuestDiagnosticsResponseDto? TryGetQuestDiagnostics(string questId, bool forceRebuild = false)
    {
        return _diagnosticsService.TryGetQuestDiagnostics(questId, forceRebuild);
    }

    internal QuestTreeDebugDto? TryGetQuestTreeDebug(string questId, bool includeTree = false, bool forceRebuild = false)
    {
        if (forceRebuild)
        {
            _buildPipeline.GetOrBuild(forceRebuild: true, trigger: "tree_debug");
        }

        return _treeDebugService.TryGetQuestTreeDebug(questId, includeTree);
    }

    internal QuestLocaleDumpDto GetQuestLocalesDump(string questId, bool includeObjectives, bool forceRebuild = false)
    {
        var tree = GetOrBuildTree(forceRebuild);

        if (string.IsNullOrWhiteSpace(questId))
        {
            return new QuestLocaleDumpDto(
                QuestId: "",
                Language: "en",
                GeneratedAtUtc: DateTime.UtcNow,
                Entries: Array.Empty<QuestLocaleEntryDto>());
        }

        IReadOnlyList<string> conditionIds = Array.Empty<string>();
        if (includeObjectives)
        {
            var quest = tree.Traders
                .SelectMany(t => t.Quests)
                .FirstOrDefault(x => string.Equals(x.QuestId, questId, StringComparison.OrdinalIgnoreCase));

            if (quest is not null)
            {
                conditionIds = quest.Objectives
                    .Select(o => o.ConditionId)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }

        var entries = _displayNameResolver.DumpQuestLocales(questId, conditionIds);

        return new QuestLocaleDumpDto(
            QuestId: questId,
            Language: "en",
            GeneratedAtUtc: DateTime.UtcNow,
            Entries: entries);
    }

    public QuestLocaleDumpDto GetObjectiveLocalesDump(string objectiveConditionId, bool forceRebuild = false)
    {
        var tree = GetOrBuildTree(forceRebuild);

        if (string.IsNullOrWhiteSpace(objectiveConditionId))
        {
            return new QuestLocaleDumpDto(
                QuestId: "",
                Language: "en",
                GeneratedAtUtc: DateTime.UtcNow,
                Entries: Array.Empty<QuestLocaleEntryDto>());
        }

        var owningQuestId = tree.Traders
            .SelectMany(t => t.Quests)
            .SelectMany(q => q.Objectives.Select(o => new { q.QuestId, o.ConditionId }))
            .FirstOrDefault(x => string.Equals(x.ConditionId, objectiveConditionId, StringComparison.OrdinalIgnoreCase))
            ?.QuestId;

        if (string.IsNullOrWhiteSpace(owningQuestId))
        {
            return new QuestLocaleDumpDto(
                QuestId: "",
                Language: "en",
                GeneratedAtUtc: DateTime.UtcNow,
                Entries: Array.Empty<QuestLocaleEntryDto>());
        }

        var entries = _displayNameResolver.DumpQuestLocales(owningQuestId, new[] { objectiveConditionId });

        return new QuestLocaleDumpDto(
            QuestId: owningQuestId,
            Language: "en",
            GeneratedAtUtc: DateTime.UtcNow,
            Entries: entries);
    }
}
