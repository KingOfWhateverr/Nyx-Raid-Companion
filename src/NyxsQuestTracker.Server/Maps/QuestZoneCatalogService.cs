using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Orchestrates zone resolution across the client runtime overlay, the file-backed catalog, and derived fallback data.
/// <para>
/// Quest trigger zones are defined in client runtime scenes (Unity objects such as TriggerWithId).
/// The server does not have authoritative spatial data for these triggers.
/// </para>
/// </summary>
[Injectable]
public sealed class QuestZoneCatalogService
{
    private readonly QuestZoneCatalogFileService _fileCatalog;
    private readonly QuestZoneCatalogResolver _resolver;
    private readonly QuestZoneCatalogRuntimeState _runtimeState;

    /// <summary>Creates the zone catalog service.</summary>
    /// <param name="fileCatalog">Loaded file-backed catalog snapshot cache.</param>
    /// <param name="resolver">Catalog lookup/query logic.</param>
    /// <param name="runtimeState">Mutable in-session overlay and derived fallback state.</param>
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

    /// <summary>
    /// Attempts to resolve a quest zone identifier to a map id.
    /// Returns <c>null</c> when unknown or ambiguous.
    /// </summary>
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

    /// <summary>
    /// Attempts to resolve a quest zone identifier to all candidate map ids.
    /// </summary>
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

    /// <summary>
    /// Attempts to resolve a quest zone identifier to a map id, using quest/condition provenance to break ties.
    /// Returns <c>null</c> when unknown or ambiguous.
    /// </summary>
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

    /// <summary>
    /// Attempts to resolve a quest zone identifier to all candidate map ids, using quest/condition provenance.
    /// </summary>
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

    /// <summary>
    /// Gets a stable snapshot of the current client overlay.
    /// </summary>
    public QuestZoneCatalogSnapshotDto GetSnapshot()
    {
        return _runtimeState.GetSnapshot();
    }

    /// <summary>
    /// Gets the last derived catalog snapshot, if any.
    /// </summary>
    public DerivedZoneCatalogSnapshotDto? GetDerivedSnapshot()
    {
        return _runtimeState.GetDerivedSnapshot();
    }

    /// <summary>
    /// Replaces the derived (locale-based) zone catalog.
    /// </summary>
    public void ReplaceDerived(DerivedZoneCatalogSnapshotDto snapshot)
    {
        _runtimeState.ReplaceDerived(snapshot);
    }

    /// <summary>
    /// Replaces the current client overlay with the provided payload.
    /// </summary>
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
            File.WriteAllText(path, json);
        }
        catch
        {
            // Best-effort persistence. Failures should not prevent serving the UI.
        }
    }
}

/// <summary>Result of applying a client-supplied zone catalog payload.</summary>
/// <param name="Ok">True when the payload was accepted and a new snapshot was published.</param>
/// <param name="Error">Stable error code when <paramref name="Ok"/> is false.</param>
/// <param name="Snapshot">Published snapshot when successful.</param>
/// <param name="InvalidEntries">Non-fatal validation errors captured while parsing the payload.</param>
public sealed record QuestZoneCatalogApplyResult(
    bool Ok,
    string? Error,
    QuestZoneCatalogSnapshotDto? Snapshot,
    IReadOnlyList<string> InvalidEntries)
{
    /// <summary>Creates a successful apply result.</summary>
    /// <param name="snapshot">Published snapshot.</param>
    /// <param name="invalidEntries">Non-fatal validation errors captured while parsing the payload.</param>
    public static QuestZoneCatalogApplyResult Success(QuestZoneCatalogSnapshotDto snapshot, IReadOnlyList<string> invalidEntries)
        => new(true, null, snapshot, invalidEntries);

    /// <summary>Creates a failed apply result.</summary>
    /// <param name="error">Stable error code.</param>
    public static QuestZoneCatalogApplyResult Failure(string error)
        => new(false, error, null, Array.Empty<string>());
}
