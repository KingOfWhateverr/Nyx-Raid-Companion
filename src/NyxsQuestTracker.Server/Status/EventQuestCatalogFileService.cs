using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NyxsQuestTracker.Core;
using NyxsQuestTracker.Core.Hashing;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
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

    private const string GeneralCategory = EventQuestCategoryTokens.General;
    private const string ChristmasCategory = EventQuestCategoryTokens.Christmas;
    private const string HalloweenCategory = EventQuestCategoryTokens.Halloween;
    private const string MortarStrikesCategory = EventQuestCategoryTokens.MortarStrikes;

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _gate = new();
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly QuestConfig _questConfig;

    private ParsedCatalog _catalog = ParsedCatalog.Empty;
    private bool _loaded;
    private long _runtimeFileLength = -1;
    private DateTime _runtimeFileLastWriteUtc = DateTime.MinValue;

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
            EnsureRuntimeFileExists();
            ReloadUnsafe();
        }
    }

    public EventQuestCatalogFileDto GetSnapshot()
    {
        lock (_gate)
        {
            EnsureLoadedUnsafe();
            return Clone(_catalog.Catalog);
        }
    }

    public EventQuestClassificationSnapshot GetClassificationSnapshot()
    {
        lock (_gate)
        {
            EnsureLoadedUnsafe();
            // SPT's injected config is deliberately projected on every call. Other mods may
            // change it after Nyx's catalog file was loaded.
            return BuildClassificationSnapshot(_catalog, _questConfig.EventQuests);
        }
    }

    private void EnsureRuntimeFileExists()
    {
        var runtimePath = GetRuntimePath();
        var masterPath = GetMasterPath();
        var dataDir = ModPathResolver.EnsureDataDirectory();

        var result = CatalogFileProvisioner.EnsureRuntimeFileExists(
            runtimePath: runtimePath,
            masterPath: masterPath,
            fallbackDirectory: dataDir,
            tryGenerate: null,
            createEmpty: path => PersistUnsafe(path, new EventQuestCatalogFileDto()));

        if (result == CatalogFileProvisioner.Result.CopiedFromMaster)
        {
            _logger.Info($"[Nyx''s Quest Tracker] Created '{RuntimeFileName}' from shipped version {QuestBoardVersions.Schemas.EventQuestsCatalog} master.");
        }
        else if (result == CatalogFileProvisioner.Result.CreatedEmpty)
        {
            _logger.Warning($"[Nyx''s Quest Tracker] Created empty version {QuestBoardVersions.Schemas.EventQuestsCatalog} '{RuntimeFileName}' (shipped master was unavailable).");
        }
    }

    private static string GetRuntimePath()
    {
        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, RuntimeFileName);
    }

    private static string GetMasterPath()
    {
        var assemblyDir = ModPathResolver.GetAssemblyDirectory();
        return Path.Combine(assemblyDir, MasterFileRelativePath);
    }

    private ParsedCatalog LoadUnsafe()
    {
        try
        {
            return ParseAndNormalize(File.ReadAllText(GetRuntimePath()));
        }
        catch (Exception ex)
        {
            _logger.Warning($"[Nyx''s Quest Tracker] Failed to read '{RuntimeFileName}' (using empty overrides): {ex.Message}");
            return ParsedCatalog.Empty;
        }
    }

    private void EnsureLoadedUnsafe()
    {
        var runtimePath = GetRuntimePath();
        if (!File.Exists(runtimePath))
        {
            EnsureRuntimeFileExists();
        }

        var file = new FileInfo(runtimePath);
        if (!_loaded
            || file.Length != _runtimeFileLength
            || file.LastWriteTimeUtc != _runtimeFileLastWriteUtc)
        {
            ReloadUnsafe();
        }
    }

    private void ReloadUnsafe()
    {
        _catalog = LoadUnsafe();

        var file = new FileInfo(GetRuntimePath());
        if (file.Exists)
        {
            _runtimeFileLength = file.Length;
            _runtimeFileLastWriteUtc = file.LastWriteTimeUtc;
        }
        else
        {
            _runtimeFileLength = -1;
            _runtimeFileLastWriteUtc = DateTime.MinValue;
        }

        _loaded = true;
    }

    private static void PersistUnsafe(string runtimePath, EventQuestCatalogFileDto dto)
    {
        var normalized = Normalize(dto, isLegacy: false);
        var json = JsonSerializer.Serialize(normalized, s_json);
        AtomicFileWriter.WriteAllText(runtimePath, json);
    }

    internal static ParsedCatalog ParseAndNormalize(string json)
    {
        using var document = JsonDocument.Parse(json);
        var dto = document.RootElement.Deserialize<EventQuestCatalogFileDto>(s_json)
            ?? new EventQuestCatalogFileDto();
        var declaresVersion = document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement
                .EnumerateObject()
                .Any(property => string.Equals(property.Name, "version", StringComparison.OrdinalIgnoreCase));
        var isLegacy = dto.Version < QuestBoardVersions.Schemas.EventQuestsCatalog || (!declaresVersion && HasLegacyFields(dto));
        return new ParsedCatalog(Normalize(dto, isLegacy), isLegacy);
    }

    internal static EventQuestClassificationSnapshot BuildClassificationSnapshot(
        ParsedCatalog parsedCatalog,
        IEnumerable<KeyValuePair<MongoId, EventQuestData>>? eventQuests)
    {
        var injectedGates = ProjectEventQuestGates(eventQuests);
        var injectedIds = new HashSet<string>(
            injectedGates.Select(gate => gate.QuestId),
            StringComparer.OrdinalIgnoreCase);

        var hints = parsedCatalog.IsLegacy
            ? BuildLegacyHints(parsedCatalog.Catalog)
            : BuildExplicitHints(parsedCatalog.Catalog);

        var explicitCategories = hints
            .Where(hint => hint.Source == EventQuestCategoryHintSource.Explicit)
            .GroupBy(hint => hint.QuestId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group
                    .Select(hint => hint.Category)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(category => category, StringComparer.Ordinal)
                    .ToArray(),
                StringComparer.OrdinalIgnoreCase);

        var additionalGates = parsedCatalog.Catalog.AdditionalGates
            .Where(gate => !injectedIds.Contains(gate.QuestId))
            .Select(gate => new EventQuestGateDefinition(
                gate.QuestId,
                explicitCategories.TryGetValue(gate.QuestId, out var categories)
                    ? categories
                    : [gate.Category]))
            .OrderBy(gate => gate.QuestId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var revision = ComputeRevision(injectedGates, additionalGates, hints);
        return new EventQuestClassificationSnapshot(revision, injectedGates, additionalGates, hints);
    }

    internal static IReadOnlyList<EventQuestGateDefinition> ProjectEventQuestGates(
        IEnumerable<KeyValuePair<MongoId, EventQuestData>>? eventQuests)
    {
        var categoriesById = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (questId, eventData) in eventQuests ?? Array.Empty<KeyValuePair<MongoId, EventQuestData>>())
        {
            var id = questId.ToString().Trim();
            if (id.Length == 0 || eventData is null)
            {
                continue;
            }

            if (!categoriesById.TryGetValue(id, out var categories))
            {
                categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                categoriesById[id] = categories;
            }

            categories.Add(ToCategoryToken(eventData.Season));
        }

        return categoriesById
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new EventQuestGateDefinition(
                pair.Key,
                pair.Value.OrderBy(category => category, StringComparer.Ordinal).ToArray()))
            .ToArray();
    }

    private static EventQuestCatalogFileDto Normalize(EventQuestCatalogFileDto dto, bool isLegacy)
    {
        if (isLegacy)
        {
            return new EventQuestCatalogFileDto
            {
                Version = dto.Version < QuestBoardVersions.Schemas.EventQuestsCatalog
                    ? dto.Version
                    : QuestBoardVersions.Schemas.EventQuestsCatalog - 1,
                AdditionalGates = [],
                ChainCategoryOverrides = [],
                HalloweenQuestIds = SortDistinct(dto.HalloweenQuestIds),
                ChristmasQuestIds = SortDistinct(dto.ChristmasQuestIds),
                GeneralQuestIds = SortDistinct(dto.GeneralQuestIds),
                MortarStrikesQuestIds = SortDistinct(dto.MortarStrikesQuestIds)
            };
        }

        return new EventQuestCatalogFileDto
        {
            Version = Math.Max(QuestBoardVersions.Schemas.EventQuestsCatalog, dto.Version),
            AdditionalGates = NormalizeAdditionalGates(dto.AdditionalGates),
            ChainCategoryOverrides = NormalizeCategoryOverrides(dto.ChainCategoryOverrides),
            HalloweenQuestIds = null,
            ChristmasQuestIds = null,
            GeneralQuestIds = null,
            MortarStrikesQuestIds = null
        };
    }

    private static Dictionary<string, string> NormalizeCategoryOverrides(
        IReadOnlyDictionary<string, string>? overrides)
    {
        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rawQuestId, rawCategory) in overrides ?? new Dictionary<string, string>())
        {
            if (string.IsNullOrWhiteSpace(rawQuestId)
                || !TryNormalizeCategory(rawCategory, out var category))
            {
                continue;
            }

            normalized[rawQuestId.Trim()] = category;
        }

        return normalized
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.OrdinalIgnoreCase);
    }

    private static List<EventQuestAdditionalGateDto> NormalizeAdditionalGates(
        IEnumerable<EventQuestAdditionalGateDto>? gates)
    {
        var normalized = new Dictionary<string, EventQuestAdditionalGateDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var gate in gates ?? [])
        {
            if (gate is null
                || string.IsNullOrWhiteSpace(gate.QuestId)
                || !TryNormalizeCategory(gate.Category, out var category))
            {
                continue;
            }

            var id = gate.QuestId.Trim();
            normalized[id] = new EventQuestAdditionalGateDto
            {
                QuestId = id,
                Category = category
            };
        }

        return normalized.Values
            .OrderBy(gate => gate.QuestId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<EventQuestCategoryHint> BuildExplicitHints(EventQuestCatalogFileDto catalog)
    {
        var hintsById = catalog.AdditionalGates.ToDictionary(
            gate => gate.QuestId,
            gate => gate.Category,
            StringComparer.OrdinalIgnoreCase);
        foreach (var (questId, category) in catalog.ChainCategoryOverrides)
        {
            hintsById[questId] = category;
        }

        return hintsById
            .Select(pair => new EventQuestCategoryHint(
                pair.Key,
                pair.Value,
                EventQuestCategoryHintSource.Explicit))
            .OrderBy(hint => hint.QuestId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(hint => hint.Category, StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<EventQuestCategoryHint> BuildLegacyHints(EventQuestCatalogFileDto catalog)
    {
        var hints = new List<EventQuestCategoryHint>();
        AddLegacyHints(hints, catalog.HalloweenQuestIds, HalloweenCategory);
        AddLegacyHints(hints, catalog.ChristmasQuestIds, ChristmasCategory);
        AddLegacyHints(hints, catalog.GeneralQuestIds, GeneralCategory);
        AddLegacyHints(hints, catalog.MortarStrikesQuestIds, MortarStrikesCategory);

        return hints
            .Distinct()
            .OrderBy(hint => hint.QuestId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(hint => hint.Category, StringComparer.Ordinal)
            .ToArray();
    }

    private static void AddLegacyHints(
        ICollection<EventQuestCategoryHint> hints,
        IEnumerable<string>? questIds,
        string category)
    {
        foreach (var questId in questIds ?? [])
        {
            hints.Add(new EventQuestCategoryHint(
                questId,
                category,
                EventQuestCategoryHintSource.Legacy));
        }
    }

    private static string ComputeRevision(
        IReadOnlyList<EventQuestGateDefinition> injectedGates,
        IReadOnlyList<EventQuestGateDefinition> additionalGates,
        IReadOnlyList<EventQuestCategoryHint> hints)
    {
        var input = new StringBuilder();
        AppendGates(input, 'i', injectedGates);
        AppendGates(input, 'a', additionalGates);

        foreach (var hint in hints
                     .OrderBy(value => value.QuestId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(value => value.Category, StringComparer.Ordinal)
                     .ThenBy(value => value.Source))
        {
            input.Append("h|")
                .Append(hint.QuestId.ToLowerInvariant()).Append('|')
                .Append(hint.Category).Append('|')
                .Append((int)hint.Source).Append('\n');
        }

        return Sha256Hex.Compute(input.ToString());
    }

    private static void AppendGates(
        StringBuilder input,
        char source,
        IEnumerable<EventQuestGateDefinition> gates)
    {
        foreach (var gate in gates.OrderBy(value => value.QuestId, StringComparer.OrdinalIgnoreCase))
        {
            input.Append(source).Append('|').Append(gate.QuestId.ToLowerInvariant()).Append('|');
            foreach (var category in gate.Categories.OrderBy(value => value, StringComparer.Ordinal))
            {
                input.Append(category).Append(',');
            }

            input.Append('\n');
        }
    }

    private static bool HasLegacyFields(EventQuestCatalogFileDto dto)
        => dto.HalloweenQuestIds is not null
            || dto.ChristmasQuestIds is not null
            || dto.GeneralQuestIds is not null
            || dto.MortarStrikesQuestIds is not null;

    private static List<string> SortDistinct(IEnumerable<string>? ids)
    {
        return (ids ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static EventQuestCatalogFileDto Clone(EventQuestCatalogFileDto dto)
    {
        return new EventQuestCatalogFileDto
        {
            Version = dto.Version,
            AdditionalGates = dto.AdditionalGates
                .Select(gate => new EventQuestAdditionalGateDto
                {
                    QuestId = gate.QuestId,
                    Category = gate.Category
                })
                .ToList(),
            ChainCategoryOverrides = new Dictionary<string, string>(
                dto.ChainCategoryOverrides,
                StringComparer.OrdinalIgnoreCase),
            HalloweenQuestIds = dto.HalloweenQuestIds?.ToList(),
            ChristmasQuestIds = dto.ChristmasQuestIds?.ToList(),
            GeneralQuestIds = dto.GeneralQuestIds?.ToList(),
            MortarStrikesQuestIds = dto.MortarStrikesQuestIds?.ToList()
        };
    }

    private static string ToCategoryToken(SeasonalEventType season)
    {
        return season switch
        {
            SeasonalEventType.Christmas => ChristmasCategory,
            SeasonalEventType.Halloween => HalloweenCategory,
            _ => GeneralCategory
        };
    }

    private static bool TryNormalizeCategory(string? value, out string category)
    {
        category = EventQuestChainClassifier.NormalizeCategory(value) ?? string.Empty;
        return category.Length != 0;
    }

    internal sealed record ParsedCatalog(EventQuestCatalogFileDto Catalog, bool IsLegacy)
    {
        public static ParsedCatalog Empty { get; } = new(
            new EventQuestCatalogFileDto(),
            IsLegacy: false);
    }
}
