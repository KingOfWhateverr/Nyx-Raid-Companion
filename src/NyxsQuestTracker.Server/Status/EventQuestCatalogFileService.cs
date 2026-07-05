using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Status;

/// <summary>
/// Loads and serves event-quest catalog data used by quest visibility filters.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class EventQuestCatalogFileService
{
    private const string RuntimeFileName = "event-quests.json";
    private const string MasterFileRelativePath = "Assets/event-quests.master.json";

    private enum RuntimeFileProvisioning
    {
        Existing = 0,
        CopiedFromMaster = 1,
        GeneratedFromQuestConfig = 2,
        CreatedEmpty = 3
    }

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _gate = new();

    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    private EventQuestCatalogFileDto _catalog = new();

    private HashSet<string> _halloweenQuestIds = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _christmasQuestIds = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _generalQuestIds = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _mortarStrikesQuestIds = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Creates an event quest catalog service.
    /// </summary>
    /// <param name="logger">SPT logger.</param>
    public EventQuestCatalogFileService(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Loads the event quest catalog from disk, creating it when missing.
    /// </summary>
    public void LoadOrCreate()
    {
        lock (_gate)
        {
            var provisioning = EnsureRuntimeFileExists();

            _catalog = LoadUnsafe();

            // If the master file is present but intentionally empty, try to seed from SPT's quest.json once.
            // This keeps the quest.json dependency limited to initial generation while allowing later manual curation.
            if (provisioning == RuntimeFileProvisioning.CopiedFromMaster && IsEmptyCatalogUnsafe(_catalog))
            {
                var generated = TryGenerateFromQuestConfigUnsafe();
                if (generated is not null && !IsEmptyCatalogUnsafe(generated))
                {
                    PersistUnsafe(GetRuntimePath(), generated);
                    _catalog = generated;
                }
            }

            BuildLookupSetsUnsafe(_catalog);
        }
    }

    private static bool IsEmptyCatalogUnsafe(EventQuestCatalogFileDto dto)
    {
        return (dto.HalloweenQuestIds?.Count ?? 0) == 0
            && (dto.ChristmasQuestIds?.Count ?? 0) == 0
            && (dto.GeneralQuestIds?.Count ?? 0) == 0
            && (dto.MortarStrikesQuestIds?.Count ?? 0) == 0;
    }

    /// <summary>
    /// Gets the current in-memory event quest catalog snapshot.
    /// </summary>
    public EventQuestCatalogFileDto GetSnapshot()
    {
        lock (_gate)
        {
            return Clone(_catalog);
        }
    }

    /// <summary>
    /// Gets event category for a quest id.
    /// </summary>
    /// <param name="questId">Quest id.</param>
    public EventQuestCategory GetCategory(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return EventQuestCategory.None;
        }

        var id = questId.Trim();
        if (id.Length == 0)
        {
            return EventQuestCategory.None;
        }

        lock (_gate)
        {
            if (_halloweenQuestIds.Contains(id)) return EventQuestCategory.Halloween;
            if (_christmasQuestIds.Contains(id)) return EventQuestCategory.Christmas;
            if (_generalQuestIds.Contains(id)) return EventQuestCategory.General;
            if (_mortarStrikesQuestIds.Contains(id)) return EventQuestCategory.MortarStrikes;
            return EventQuestCategory.None;
        }
    }

    private RuntimeFileProvisioning EnsureRuntimeFileExists()
    {
        var runtimePath = GetRuntimePath();
        if (File.Exists(runtimePath))
        {
            return RuntimeFileProvisioning.Existing;
        }

        var masterPath = GetMasterPath();
        var dataDir = ModPathResolver.EnsureDataDirectory();

        var result = CatalogFileProvisioner.EnsureRuntimeFileExists(
            runtimePath: runtimePath,
            masterPath: masterPath,
            fallbackDirectory: dataDir,
            tryGenerate: p =>
            {
                var generated = TryGenerateFromQuestConfigUnsafe();
                if (generated is null)
                {
                    return false;
                }

                PersistUnsafe(p, generated);
                _logger.Info($"[Nyx''s Quest Tracker] Generated '{RuntimeFileName}' from SPT quest.json eventQuests.");
                return true;
            },
            createEmpty: p =>
            {
                PersistUnsafe(p, new EventQuestCatalogFileDto());
                _logger.Warning($"[Nyx''s Quest Tracker] Created empty '{RuntimeFileName}' (no master file and quest.json missing or unreadable).");
            });

        if (result == CatalogFileProvisioner.Result.CopiedFromMaster)
        {
            _logger.Info($"[Nyx''s Quest Tracker] Created '{RuntimeFileName}' from shipped master.");
            return RuntimeFileProvisioning.CopiedFromMaster;
        }

        if (result == CatalogFileProvisioner.Result.Generated)
        {
            return RuntimeFileProvisioning.GeneratedFromQuestConfig;
        }

        if (result == CatalogFileProvisioner.Result.CreatedEmpty)
        {
            return RuntimeFileProvisioning.CreatedEmpty;
        }

        return RuntimeFileProvisioning.Existing;
    }

    private static string GetRuntimePath()
    {
        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, RuntimeFileName);
    }

    private static string GetMasterPath()
    {
        var asmDir = ModPathResolver.GetAssemblyDirectory();
        return Path.Combine(asmDir, MasterFileRelativePath);
    }

    private EventQuestCatalogFileDto LoadUnsafe()
    {
        var runtimePath = GetRuntimePath();

        try
        {
            var json = File.ReadAllText(runtimePath);
            var dto = JsonSerializer.Deserialize<EventQuestCatalogFileDto>(json, s_json) ?? new EventQuestCatalogFileDto();
            return Normalize(dto);
        }
        catch (Exception ex)
        {
            _logger.Warning($"[Nyx''s Quest Tracker] Failed to read '{RuntimeFileName}' (using empty catalog): {ex.Message}");
            return new EventQuestCatalogFileDto();
        }
    }

    private static void PersistUnsafe(string runtimePath, EventQuestCatalogFileDto dto)
    {
        var normalized = Normalize(dto);
        var json = JsonSerializer.Serialize(normalized, s_json);
        File.WriteAllText(runtimePath, json);
    }

    private static EventQuestCatalogFileDto Normalize(EventQuestCatalogFileDto dto)
    {
        dto.HalloweenQuestIds = SortDistinct(dto.HalloweenQuestIds);
        dto.ChristmasQuestIds = SortDistinct(dto.ChristmasQuestIds);
        dto.GeneralQuestIds = SortDistinct(dto.GeneralQuestIds);
        dto.MortarStrikesQuestIds = SortDistinct(dto.MortarStrikesQuestIds);
        return dto;
    }

    private static List<string> SortDistinct(IEnumerable<string>? ids)
    {
        if (ids is null)
        {
            return [];
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            set.Add(id.Trim());
        }

        return set.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static EventQuestCatalogFileDto Clone(EventQuestCatalogFileDto dto)
    {
        return new EventQuestCatalogFileDto
        {
            Version = dto.Version,
            HalloweenQuestIds = dto.HalloweenQuestIds.ToList(),
            ChristmasQuestIds = dto.ChristmasQuestIds.ToList(),
            GeneralQuestIds = dto.GeneralQuestIds.ToList(),
            MortarStrikesQuestIds = dto.MortarStrikesQuestIds.ToList()
        };
    }

    private void BuildLookupSetsUnsafe(EventQuestCatalogFileDto dto)
    {
        _halloweenQuestIds = new HashSet<string>(dto.HalloweenQuestIds ?? [], StringComparer.OrdinalIgnoreCase);
        _christmasQuestIds = new HashSet<string>(dto.ChristmasQuestIds ?? [], StringComparer.OrdinalIgnoreCase);
        _generalQuestIds = new HashSet<string>(dto.GeneralQuestIds ?? [], StringComparer.OrdinalIgnoreCase);
        _mortarStrikesQuestIds = new HashSet<string>(dto.MortarStrikesQuestIds ?? [], StringComparer.OrdinalIgnoreCase);
    }

    private EventQuestCatalogFileDto? TryGenerateFromQuestConfigUnsafe()
    {
        var path = SptQuestConfigProvider.GetQuestConfigPath();
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json);

            var root = doc.RootElement;
            if (!root.TryGetProperty("eventQuests", out var eventQuestsEl) || eventQuestsEl.ValueKind != JsonValueKind.Object)
            {
                return new EventQuestCatalogFileDto();
            }

            var dto = new EventQuestCatalogFileDto();

            foreach (var questProp in eventQuestsEl.EnumerateObject())
            {
                var questId = questProp.Name;
                if (string.IsNullOrWhiteSpace(questId))
                {
                    continue;
                }

                var questObj = questProp.Value;
                if (questObj.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (!questObj.TryGetProperty("season", out var seasonEl) || seasonEl.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var season = seasonEl.GetString();
                if (string.IsNullOrWhiteSpace(season))
                {
                    continue;
                }

                var id = questId.Trim();
                var s = season.Trim();

                if (string.Equals(s, "Christmas", StringComparison.OrdinalIgnoreCase))
                {
                    dto.ChristmasQuestIds.Add(id);
                }
                else if (string.Equals(s, "Halloween", StringComparison.OrdinalIgnoreCase))
                {
                    dto.HalloweenQuestIds.Add(id);
                }
                else
                {
                    dto.GeneralQuestIds.Add(id);
                }
            }

            return Normalize(dto);
        }
        catch
        {
            return null;
        }
    }
}
