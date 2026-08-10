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
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Status;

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
    private readonly QuestConfig _questConfig;

    private EventQuestCatalogFileDto _catalog = new();

    private HashSet<string> _halloweenQuestIds = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _christmasQuestIds = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _generalQuestIds = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _mortarStrikesQuestIds = new(StringComparer.OrdinalIgnoreCase);

    public EventQuestCatalogFileService(
        ISptLogger<NyxsQuestTrackerMod> logger,
        QuestConfig questConfig)
    {
        _logger = logger;
        _questConfig = questConfig;
    }

    public void LoadOrCreate()
    {
        lock (_gate)
        {
            var provisioning = EnsureRuntimeFileExists();

            _catalog = LoadUnsafe();

            // If the master file is present but intentionally empty, seed it once from SPT's injected config.
            // Later edits to Nyx's runtime catalog remain manually curatable.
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

    public EventQuestCatalogFileDto GetSnapshot()
    {
        lock (_gate)
        {
            return Clone(_catalog);
        }
    }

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
                _logger.Info($"[Nyx''s Quest Tracker] Generated '{RuntimeFileName}' from SPT's injected event quest config.");
                return true;
            },
            createEmpty: p =>
            {
                PersistUnsafe(p, new EventQuestCatalogFileDto());
                _logger.Warning($"[Nyx''s Quest Tracker] Created empty '{RuntimeFileName}' (no master file or injected event quest data).");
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
        AtomicFileWriter.WriteAllText(runtimePath, json);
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
        try
        {
            return ProjectEventQuests(_questConfig.EventQuests);
        }
        catch
        {
            return null;
        }
    }

    internal static EventQuestCatalogFileDto ProjectEventQuests(
        IEnumerable<KeyValuePair<MongoId, EventQuestData>>? eventQuests)
    {
        var dto = new EventQuestCatalogFileDto();

        foreach (var (questId, eventData) in eventQuests ?? Array.Empty<KeyValuePair<MongoId, EventQuestData>>())
        {
            var id = questId.ToString();
            if (string.IsNullOrWhiteSpace(id) || eventData is null)
            {
                continue;
            }

            switch (eventData.Season)
            {
                case SeasonalEventType.Christmas:
                    dto.ChristmasQuestIds.Add(id);
                    break;
                case SeasonalEventType.Halloween:
                    dto.HalloweenQuestIds.Add(id);
                    break;
                default:
                    dto.GeneralQuestIds.Add(id);
                    break;
            }
        }

        return Normalize(dto);
    }
}
