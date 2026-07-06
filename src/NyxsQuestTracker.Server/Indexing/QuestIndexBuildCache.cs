using System;
using System.IO;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class QuestIndexBuildCache
{
    private readonly QuestIndexRuntimeState _runtimeState;
    private readonly QuestIndexBuilder _questIndexBuilder;
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public QuestIndexBuildCache(
        QuestIndexRuntimeState runtimeState,
        QuestIndexBuilder questIndexBuilder,
        ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _runtimeState = runtimeState;
        _questIndexBuilder = questIndexBuilder;
        _logger = logger;
    }

    public bool TryGetCachedIndex(string filterSignature, out QuestIndexResponseDto cachedIndex)
    {
        return _runtimeState.TryGetCachedIndex(filterSignature, out cachedIndex);
    }

    public bool HasCachedIndexForDifferentFilter(string filterSignature)
    {
        return _runtimeState.HasCachedIndexForDifferentFilter(filterSignature);
    }

    public bool HasCachedIndex => _runtimeState.HasCachedIndex;

    public bool TryGetCachedIndexByContentHash(string contentHash, out QuestIndexResponseDto cachedIndex)
    {
        return _runtimeState.TryGetCachedIndexByContentHash(contentHash, out cachedIndex);
    }

    public bool TryGetCachedTree(string contentHash, out QuestTreeIndexResponseDto cachedTree)
    {
        return _runtimeState.TryGetCachedTree(contentHash, out cachedTree);
    }

    public void StoreSuccessfulBuild(
        QuestIndexResponseDto dto,
        string contentHash,
        string filterSignature,
        ConditionDiagnosticsResponseDto conditionDiagnostics,
        MinLevelDiagnosticsResponseDto minLevelDiagnostics)
    {
        _runtimeState.StoreSuccessfulBuild(
            dto,
            contentHash,
            filterSignature,
            conditionDiagnostics,
            minLevelDiagnostics);
    }

    public void StoreTree(QuestTreeIndexResponseDto tree, string contentHash)
    {
        _runtimeState.StoreTree(tree, contentHash);
    }

    public string GetCurrentFilterSignature()
    {
        return _questIndexBuilder.GetCurrentFilterSignature();
    }

    public ConditionDiagnosticsResponseDto GetConditionDiagnosticsOrDefault(MapCatalogDiagnosticsDto mapCatalog)
    {
        return _runtimeState.GetConditionDiagnosticsOrDefault(mapCatalog);
    }

    public MinLevelDiagnosticsResponseDto GetMinLevelDiagnosticsOrDefault(int maxValidLevel)
    {
        return _runtimeState.GetMinLevelDiagnosticsOrDefault(maxValidLevel);
    }

    public bool SnapshotPresent()
    {
        var (indexPath, hashPath) = QuestIndexDiskCache.GetPaths();
        return File.Exists(indexPath) && File.Exists(hashPath);
    }

    public void PersistIndex(QuestIndexResponseDto index, string contextLabel)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(index, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = false,
        });

        var hash = QuestIndexDiskCache.ComputeSha256Hex(bytes);
        var wrote = QuestIndexDiskCache.WriteIfChanged(bytes, hash);
        _logger.Debug($"[Nyx''s Quest Tracker] {contextLabel} persisted index to disk (changed={wrote}, sha256={hash}).");
        _runtimeState.UpdatePersistedIndexContentHash(hash);
    }
}
