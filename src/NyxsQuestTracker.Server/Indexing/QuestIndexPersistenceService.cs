using System.IO;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Indexing;

internal sealed class QuestIndexPersistenceService
{
    private readonly QuestIndexProvider _owner;

    public QuestIndexPersistenceService(QuestIndexProvider owner)
    {
        _owner = owner;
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
            WriteIndented = false
        });

        var hash = QuestIndexDiskCache.ComputeSha256Hex(bytes);
        var wrote = QuestIndexDiskCache.WriteIfChanged(bytes, hash);
        _owner._logger.Debug($"[Nyx''s Quest Tracker] {contextLabel} persisted index to disk (changed={wrote}, sha256={hash}).");
        _owner._runtimeState.UpdatePersistedIndexContentHash(hash);
    }
}
