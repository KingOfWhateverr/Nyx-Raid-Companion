using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Status;


/// <summary>
/// Loads SPT quest config overrides for side-restricted quests.
/// </summary>
[Injectable]
public sealed class SptQuestConfigProvider
{
    private static readonly object Gate = new();
    private static QuestConfigSnapshot? s_cached;
    private static int s_missingLogged;

    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    /// <summary>
    /// Creates an SPT quest config provider.
    /// </summary>
    /// <param name="logger">SPT logger.</param>
    public SptQuestConfigProvider(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Gets the current quest config snapshot, loading from disk on first access.
    /// </summary>
    public QuestConfigSnapshot GetOrLoad()
    {
        lock (Gate)
        {
            if (s_cached is not null)
            {
                return s_cached;
            }

            var path = GetQuestConfigPath();
            if (!File.Exists(path))
            {
                if (System.Threading.Interlocked.Exchange(ref s_missingLogged, 1) == 0)
                {
                    _logger.Warning($"[Nyx''s Quest Tracker] quest.json not found at '{path}'. Side override filters will be disabled until the file exists.");
                }

                s_cached = QuestConfigSnapshot.Empty;
                return s_cached;
            }

            try
            {
                var json = File.ReadAllText(path);
                using var doc = JsonDocument.Parse(json);

                var root = doc.RootElement;

                var usecOnly = ReadIdSet(root, "usecOnlyQuests");
                var bearOnly = ReadIdSet(root, "bearOnlyQuests");

                s_cached = new QuestConfigSnapshot(usecOnly, bearOnly);
                return s_cached;
            }
            catch (Exception ex)
            {
                _logger.Warning($"[Nyx''s Quest Tracker] Failed to parse quest.json (side override filters disabled): {ex.Message}");
                s_cached = QuestConfigSnapshot.Empty;
                return s_cached;
            }
        }
    }

    /// <summary>
    /// Resolves quest config file path.
    /// </summary>
    public static string GetQuestConfigPath()
    {
        return Path.Combine(AppContext.BaseDirectory, "SPT_Data", "configs", "quest.json");
    }

    private static HashSet<string> ReadIdSet(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in prop.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var id = el.GetString();
            if (!string.IsNullOrWhiteSpace(id))
            {
                set.Add(id.Trim());
            }
        }

        return set;
    }

    /// <summary>
    /// Snapshot of side-restricted quest id sets.
    /// </summary>
    /// <param name="UsecOnlyQuestIds">Quest ids restricted to USEC.</param>
    /// <param name="BearOnlyQuestIds">Quest ids restricted to BEAR.</param>
    public sealed record QuestConfigSnapshot(
        IReadOnlySet<string> UsecOnlyQuestIds,
        IReadOnlySet<string> BearOnlyQuestIds)
    {
        /// <summary>Empty snapshot with no side overrides.</summary>
        public static QuestConfigSnapshot Empty => new(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        /// <summary>
        /// Tries to resolve required side override for a quest id.
        /// </summary>
        /// <param name="questId">Quest id.</param>
        public string? TryGetRequiredSideOverride(string questId)
        {
            if (string.IsNullOrWhiteSpace(questId))
            {
                return null;
            }

            var id = questId.Trim();
            if (UsecOnlyQuestIds.Contains(id)) return "usec";
            if (BearOnlyQuestIds.Contains(id)) return "bear";
            return null;
        }
    }
}
