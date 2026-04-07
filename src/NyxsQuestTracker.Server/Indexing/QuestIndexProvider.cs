using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxsQuestTracker.Server.Indexing;

/// <summary>
/// Public facade for quest index access, cache lifecycle, warmup, and debug helpers.
/// <para>
/// Uses <see cref="QuestHelper.GetQuestsFromDb"/> as the source of truth and delegates runtime orchestration
/// to focused services for build, cache, diagnostics, warmup, and tree-debug inspection.
/// </para>
/// </summary>
[Injectable]
public sealed partial class QuestIndexProvider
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

    /// <summary>Stable snapshot of the index build state for diagnostics and UI polling.</summary>
    /// <param name="State">One of: NotStarted, Building, Ready, Failed.</param>
    /// <param name="StartedUtc">UTC start timestamp (ISO 8601) when available.</param>
    /// <param name="CompletedUtc">UTC completion timestamp (ISO 8601) when available.</param>
    /// <param name="LastError">Last error message when <paramref name="State"/> is Failed.</param>
    public sealed record IndexBuildStateSnapshot(
        string State,
        string? StartedUtc,
        string? CompletedUtc,
        string? LastError);

    /// <summary>Gets a snapshot of the current index build state.</summary>
    public IndexBuildStateSnapshot GetIndexBuildStateSnapshot()
    {
        var (state, startedTicks, completedTicks, lastError) = _runtimeState.GetBuildStateSnapshot();

        var started = startedTicks == 0 ? null : new DateTime(startedTicks, DateTimeKind.Utc).ToString("O");
        var completed = completedTicks == 0 ? null : new DateTime(completedTicks, DateTimeKind.Utc).ToString("O");

        return new IndexBuildStateSnapshot(state.ToString(), started, completed, lastError);
    }

    /// <summary>True when an index build is currently in progress.</summary>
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

    /// <summary>
    /// Kicks off a rebuild of the quest index asynchronously.
    /// <para>
    /// This is intended for explicit user/admin actions (e.g., the Settings page rebuild button).
    /// It never blocks the server thread and is safe to call multiple times; if a build is already
    /// in progress, the request is ignored.
    /// </para>
    /// </summary>
    /// <param name="trigger">A short trigger label used for logs (e.g., "manual").</param>
    /// <returns><c>true</c> if a new rebuild task was started; otherwise <c>false</c>.</returns>
    public bool TryKickoffRebuildAsync(string trigger)
    {
        return _warmupService.TryKickoffRebuildAsync(trigger);
    }

    /// <summary>
    /// Kicks off a best-effort startup warm/persist asynchronously.
    /// <para>
    /// This method is intended to be called from the official startup lifecycle (PostDBModLoader).
    /// It does not block server startup, and it is safe to call multiple times.
    /// </para>
    /// </summary>
    public void KickoffStartupWarmAsync()
    {
        _warmupService.KickoffStartupWarmAsync();
    }

    /// <summary>
    /// Best-effort startup warm that builds and persists the index once the SPT DB layer is available.
    /// <para>
    /// This method is intentionally idempotent and safe to call from multiple lifecycle/capture points.
    /// </para>
    /// </summary>
    public void WarmAndPersistOnStartup()
    {
        _warmupService.WarmAndPersistOnStartup();
    }

    /// <summary>
    /// Get the cached v2 tree index, or build it on-demand.
    /// </summary>
    public QuestTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
    {
        return _buildPipeline.GetOrBuildTree(forceRebuild);
    }

    /// <summary>
    /// Returns the raw quest table as loaded from SPT's database.
    /// This is the same source of truth used to build the QuestBoard index.
    /// </summary>
    public IReadOnlyList<SptQuest> GetRawQuestsFromDb()
    {
        // Do not cache here; callers use this for debugging the live DB shape.
        return _questSourceReader.GetRawQuestsFromDb();
    }

    /// <summary>
    /// Get the cached quest index, or build it on-demand.
    /// </summary>
    public QuestIndexResponseDto GetOrBuild(bool forceRebuild = false)
    {
        return _buildPipeline.GetOrBuild(forceRebuild);
    }

    /// <summary>
    /// Get the cached quest index, or build it on-demand.
    /// </summary>
    public QuestIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger)
    {
        return _buildPipeline.GetOrBuild(forceRebuild, trigger);
    }

    /// <summary>
    /// Get cached condition/map diagnostics for the last index build.
    /// </summary>
    public ConditionDiagnosticsResponseDto GetOrBuildConditionDiagnostics(bool forceRebuild = false)
    {
        return _diagnosticsService.GetOrBuildConditionDiagnostics(forceRebuild);
    }

    /// <summary>
    /// Get cached quest min-level diagnostics for the last index build.
    /// </summary>
    public MinLevelDiagnosticsResponseDto GetOrBuildMinLevelDiagnostics(bool forceRebuild = false)
    {
        return _diagnosticsService.GetOrBuildMinLevelDiagnostics(forceRebuild);
    }

    /// <summary>
    /// Get a per-quest view of objectives and map resolution results for diagnostics.
    /// </summary>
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

    /// <summary>
    /// Dumps locale entries for a single objective/condition id by first resolving the owning quest id.
    /// </summary>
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
