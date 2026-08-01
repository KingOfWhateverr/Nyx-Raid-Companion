using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

[Injectable(InjectionType.Singleton)]
public sealed class QuestZoneCatalogService
{
    private readonly QuestZoneCatalogFileService _fileCatalog;
    private readonly QuestZoneCatalogResolver _resolver;
    private readonly QuestZoneCatalogRuntimeState _runtimeState;

    public QuestZoneCatalogService(
        QuestZoneCatalogFileService fileCatalog,
        QuestZoneCatalogResolver resolver,
        QuestZoneCatalogRuntimeState runtimeState)
    {
        _fileCatalog = fileCatalog;
        _resolver = resolver;
        _runtimeState = runtimeState;

        _fileCatalog.LoadOrCreate();
    }

    public string? TryResolveMapId(string zoneId)
    {
        var key = Normalize(zoneId);
        if (key is null)
        {
            return null;
        }

        var overlayCandidates = _runtimeState.GetOverlayCandidates(key);
        if (overlayCandidates.Count == 1)
        {
            return overlayCandidates[0];
        }

        if (overlayCandidates.Count > 1)
        {
            return null;
        }

        var fileMapId = _fileCatalog.Read(catalog => _resolver.TryResolveMapId(catalog, key));
        if (!string.IsNullOrWhiteSpace(fileMapId))
        {
            return fileMapId;
        }

        var derivedCandidates = _runtimeState.GetDerivedCandidates(key);
        return derivedCandidates.Count == 1 ? derivedCandidates[0] : null;
    }

    public IReadOnlyList<string> TryResolveMapIds(string zoneId)
    {
        var key = Normalize(zoneId);
        if (key is null)
        {
            return Array.Empty<string>();
        }

        var overlayCandidates = _runtimeState.GetOverlayCandidates(key);
        if (overlayCandidates.Count > 0)
        {
            return overlayCandidates;
        }

        var fileCandidates = _fileCatalog.Read(catalog => _resolver.TryResolveMapIds(catalog, key));
        if (fileCandidates.Count > 0)
        {
            return fileCandidates;
        }

        return _runtimeState.GetDerivedCandidates(key);
    }

    public string? TryResolveMapId(string zoneId, string questId, string conditionId)
    {
        var key = Normalize(zoneId);
        if (key is null)
        {
            return null;
        }

        var overlayCandidates = _runtimeState.GetOverlayCandidates(key);
        if (overlayCandidates.Count == 1)
        {
            return overlayCandidates[0];
        }

        if (overlayCandidates.Count > 1)
        {
            return null;
        }

        var fileMapId = _fileCatalog.Read(catalog => _resolver.TryResolveMapId(catalog, key, questId, conditionId));
        if (!string.IsNullOrWhiteSpace(fileMapId))
        {
            return fileMapId;
        }

        var unscopedFileMapId = _fileCatalog.Read(catalog => _resolver.TryResolveMapId(catalog, key));
        if (!string.IsNullOrWhiteSpace(unscopedFileMapId))
        {
            return unscopedFileMapId;
        }

        var derivedCandidates = _runtimeState.GetDerivedCandidates(key);
        return derivedCandidates.Count == 1 ? derivedCandidates[0] : null;
    }

    public IReadOnlyList<string> TryResolveMapIds(string zoneId, string questId, string conditionId)
    {
        var key = Normalize(zoneId);
        if (key is null)
        {
            return Array.Empty<string>();
        }

        var overlayCandidates = _runtimeState.GetOverlayCandidates(key);
        if (overlayCandidates.Count > 0)
        {
            return overlayCandidates;
        }

        var fileScopedCandidates = _fileCatalog.Read(catalog => _resolver.TryResolveMapIds(catalog, key, questId, conditionId));
        if (fileScopedCandidates.Count > 0)
        {
            return fileScopedCandidates;
        }

        var fileCandidates = _fileCatalog.Read(catalog => _resolver.TryResolveMapIds(catalog, key));
        if (fileCandidates.Count > 0)
        {
            return fileCandidates;
        }

        return _runtimeState.GetDerivedCandidates(key);
    }

    public QuestZoneCatalogSnapshotDto GetSnapshot()
    {
        return _runtimeState.GetSnapshot();
    }

    public DerivedZoneCatalogSnapshotDto? GetDerivedSnapshot()
    {
        return _runtimeState.GetDerivedSnapshot();
    }

    public void ReplaceDerived(DerivedZoneCatalogSnapshotDto snapshot)
    {
        _runtimeState.ReplaceDerived(snapshot);
    }

    public QuestZoneCatalogApplyResult Apply(ClientZoneCatalogEnvelopeDto payload)
    {
        var result = _runtimeState.Apply(payload);
        if (result.Ok && result.Snapshot is not null)
        {
            PersistLatest(result.Snapshot);
        }

        return result;
    }

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static void PersistLatest(QuestZoneCatalogSnapshotDto snapshot)
    {
        try
        {
            var dataDir = ModPathResolver.EnsureDataDirectory();
            var path = Path.Combine(dataDir, "client_zone_catalog_latest.json");
            var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            AtomicFileWriter.WriteAllText(path, json);
        }
        catch
        {
            // Best-effort persistence. Failures should not prevent serving the UI.
        }
    }
}

public sealed record QuestZoneCatalogApplyResult(
    bool Ok,
    string? Error,
    QuestZoneCatalogSnapshotDto? Snapshot,
    IReadOnlyList<string> InvalidEntries)
{
    public static QuestZoneCatalogApplyResult Success(QuestZoneCatalogSnapshotDto snapshot, IReadOnlyList<string> invalidEntries)
        => new(true, null, snapshot, invalidEntries);

    public static QuestZoneCatalogApplyResult Failure(string error)
        => new(false, error, null, Array.Empty<string>());
}
