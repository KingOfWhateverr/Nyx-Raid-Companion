using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.IO;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class EventTaskCatalogFileService
{
    private const string RuntimeFileName = "event-tasks.json";
    private const string LegacyRuntimeFileName = "event-quests.json";
    private const string MasterFileRelativePath = "Assets/event-tasks.master.json";

    private const string GeneralCategory = EventTaskCategoryTokens.General;
    private const string ChristmasCategory = EventTaskCategoryTokens.Christmas;
    private const string HalloweenCategory = EventTaskCategoryTokens.Halloween;
    private const string MortarStrikesCategory = EventTaskCategoryTokens.MortarStrikes;

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly SptTaskConfigProvider _taskConfig;
    private readonly string? _runtimePath;

    private ParsedCatalog _catalog = ParsedCatalog.Empty;
    private EventTaskClassificationSnapshot? _snapshot;
    private long _nextCheck;
    private bool _loaded;
    private long _runtimeFileLength = -1;
    private DateTime _runtimeFileLastWriteUtc = DateTime.MinValue;

    public EventTaskCatalogFileService(
        ISptLogger<NyxRaidCompanionMod> logger,
        SptTaskConfigProvider taskConfig)
        : this(logger, taskConfig, runtimePath: null)
    {
    }

    internal EventTaskCatalogFileService(
        ISptLogger<NyxRaidCompanionMod> logger,
        SptTaskConfigProvider taskConfig,
        string? runtimePath)
    {
        _logger = logger;
        _taskConfig = taskConfig;
        _runtimePath = runtimePath;
    }

    public void LoadOrCreate()
    {
        lock (_gate)
        {
            EnsureRuntimeFileExists();
            ReloadUnsafe();
            _snapshot = null;
        }
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _loaded = false;
            _snapshot = null;
        }
    }

    public EventTaskClassificationSnapshot GetClassificationSnapshot()
    {
        lock (_gate)
        {
            if (_snapshot is not null && Environment.TickCount64 < _nextCheck)
            {
                return _snapshot;
            }
            EnsureLoadedUnsafe();
            _snapshot = BuildClassificationSnapshot(_catalog, _taskConfig.ReadEventTaskGates());
            _nextCheck = Environment.TickCount64 + 2000;
            return _snapshot;
        }
    }

    private void EnsureRuntimeFileExists()
    {
        var runtimePath = GetRuntimePath();
        if (File.Exists(runtimePath))
        {
            return;
        }

        var dataDir = Path.GetDirectoryName(Path.GetFullPath(runtimePath))!;
        var legacyPath = Path.Combine(dataDir, LegacyRuntimeFileName);
        if (File.Exists(legacyPath))
        {
            try
            {
                // Keep the original bytes and schema, including v2 category hints and fields from newer mods.
                AtomicFileWriter.WriteAllBytes(runtimePath, File.ReadAllBytes(legacyPath), overwrite: false);
                _logger.Info($"{NyxRaidCompanionMod.LogPrefix} Seeded '{RuntimeFileName}' from '{LegacyRuntimeFileName}'.");
            }
            catch (IOException) when (File.Exists(runtimePath))
            {
                // Another caller provisioned the runtime catalog file first.
            }

            return;
        }

        var masterPath = GetMasterPath();

        var result = CatalogFileProvisioner.EnsureRuntimeFileExists(
            runtimePath: runtimePath,
            masterPath: masterPath,
            fallbackDirectory: dataDir,
            tryGenerate: null,
            createEmpty: path => PersistUnsafe(path, new EventTaskCatalogFileDto()));

        if (result == CatalogFileProvisioner.Result.CopiedFromMaster)
        {
            _logger.Info($"{NyxRaidCompanionMod.LogPrefix} Created '{RuntimeFileName}' from shipped version {RaidBoardVersions.Schemas.EventTasksCatalog} master.");
        }
        else if (result == CatalogFileProvisioner.Result.CreatedEmpty)
        {
            _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Created empty version {RaidBoardVersions.Schemas.EventTasksCatalog} '{RuntimeFileName}' (shipped master was unavailable).");
        }
    }

    private string GetRuntimePath()
        => _runtimePath ?? Path.Combine(ModPathResolver.EnsureDataDirectory(), RuntimeFileName);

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
            _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Failed to read '{RuntimeFileName}' (using empty overrides): {ex.Message}");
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

    private static void PersistUnsafe(string runtimePath, EventTaskCatalogFileDto dto)
    {
        var normalized = Normalize(dto, isLegacy: false);
        var json = JsonSerializer.Serialize(normalized, s_json);
        AtomicFileWriter.WriteAllText(runtimePath, json);
    }

    internal static ParsedCatalog ParseAndNormalize(string json)
    {
        using var document = JsonDocument.Parse(json);
        var dto = document.RootElement.Deserialize<EventTaskCatalogFileDto>(s_json)
            ?? new EventTaskCatalogFileDto();
        var declaresVersion = document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement
                .EnumerateObject()
                .Any(property => string.Equals(property.Name, "version", StringComparison.OrdinalIgnoreCase));
        var isLegacy = dto.Version < RaidBoardVersions.Schemas.EventTasksCatalog || (!declaresVersion && HasLegacyFields(dto));
        return new ParsedCatalog(Normalize(dto, isLegacy), isLegacy);
    }

    internal static EventTaskClassificationSnapshot BuildClassificationSnapshot(
        ParsedCatalog parsedCatalog,
        IReadOnlyList<EventTaskGateDefinition> injectedGates)
    {
        var injectedIds = new HashSet<string>(
            injectedGates.Select(gate => gate.TaskId),
            StringComparer.OrdinalIgnoreCase);

        var hints = parsedCatalog.IsLegacy
            ? BuildLegacyHints(parsedCatalog.Catalog)
            : BuildExplicitHints(parsedCatalog.Catalog);

        var explicitCategories = hints
            .Where(hint => hint.Source == EventTaskCategoryHintSource.Explicit)
            .GroupBy(hint => hint.TaskId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group
                    .Select(hint => hint.Category)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(category => category, StringComparer.Ordinal)
                    .ToArray(),
                StringComparer.OrdinalIgnoreCase);

        var additionalGates = parsedCatalog.Catalog.AdditionalGates
            .Where(gate => !injectedIds.Contains(gate.TaskId))
            .Select(gate => new EventTaskGateDefinition(
                gate.TaskId,
                explicitCategories.TryGetValue(gate.TaskId, out var categories)
                    ? categories
                    : [gate.Category]))
            .OrderBy(gate => gate.TaskId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var revision = ComputeRevision(injectedGates, additionalGates, hints);
        return new EventTaskClassificationSnapshot(revision, injectedGates, additionalGates, hints);
    }

    private static EventTaskCatalogFileDto Normalize(EventTaskCatalogFileDto dto, bool isLegacy)
    {
        if (isLegacy)
        {
            return new EventTaskCatalogFileDto
            {
                Version = dto.Version < RaidBoardVersions.Schemas.EventTasksCatalog
                    ? dto.Version
                    : RaidBoardVersions.Schemas.EventTasksCatalog - 1,
                AdditionalGates = [],
                ChainCategoryOverrides = [],
                HalloweenTaskIds = SortDistinct(dto.HalloweenTaskIds),
                ChristmasTaskIds = SortDistinct(dto.ChristmasTaskIds),
                GeneralTaskIds = SortDistinct(dto.GeneralTaskIds),
                MortarStrikesTaskIds = SortDistinct(dto.MortarStrikesTaskIds)
            };
        }

        return new EventTaskCatalogFileDto
        {
            Version = Math.Max(RaidBoardVersions.Schemas.EventTasksCatalog, dto.Version),
            AdditionalGates = NormalizeAdditionalGates(dto.AdditionalGates),
            ChainCategoryOverrides = NormalizeCategoryOverrides(dto.ChainCategoryOverrides),
            HalloweenTaskIds = null,
            ChristmasTaskIds = null,
            GeneralTaskIds = null,
            MortarStrikesTaskIds = null
        };
    }

    private static Dictionary<string, string> NormalizeCategoryOverrides(
        IReadOnlyDictionary<string, string>? overrides)
    {
        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rawTaskId, rawCategory) in overrides ?? new Dictionary<string, string>())
        {
            if (string.IsNullOrWhiteSpace(rawTaskId)
                || !TryNormalizeCategory(rawCategory, out var category))
            {
                continue;
            }

            normalized[rawTaskId.Trim()] = category;
        }

        return normalized
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.OrdinalIgnoreCase);
    }

    private static List<EventTaskAdditionalGateDto> NormalizeAdditionalGates(
        IEnumerable<EventTaskAdditionalGateDto>? gates)
    {
        var normalized = new Dictionary<string, EventTaskAdditionalGateDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var gate in gates ?? [])
        {
            if (gate is null
                || string.IsNullOrWhiteSpace(gate.TaskId)
                || !TryNormalizeCategory(gate.Category, out var category))
            {
                continue;
            }

            var id = gate.TaskId.Trim();
            normalized[id] = new EventTaskAdditionalGateDto
            {
                TaskId = id,
                Category = category
            };
        }

        return normalized.Values
            .OrderBy(gate => gate.TaskId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<EventTaskCategoryHint> BuildExplicitHints(EventTaskCatalogFileDto catalog)
    {
        var hintsById = catalog.AdditionalGates.ToDictionary(
            gate => gate.TaskId,
            gate => gate.Category,
            StringComparer.OrdinalIgnoreCase);
        foreach (var (taskId, category) in catalog.ChainCategoryOverrides)
        {
            hintsById[taskId] = category;
        }

        return hintsById
            .Select(pair => new EventTaskCategoryHint(
                pair.Key,
                pair.Value,
                EventTaskCategoryHintSource.Explicit))
            .OrderBy(hint => hint.TaskId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(hint => hint.Category, StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<EventTaskCategoryHint> BuildLegacyHints(EventTaskCatalogFileDto catalog)
    {
        var hints = new List<EventTaskCategoryHint>();
        AddLegacyHints(hints, catalog.HalloweenTaskIds, HalloweenCategory);
        AddLegacyHints(hints, catalog.ChristmasTaskIds, ChristmasCategory);
        AddLegacyHints(hints, catalog.GeneralTaskIds, GeneralCategory);
        AddLegacyHints(hints, catalog.MortarStrikesTaskIds, MortarStrikesCategory);

        return hints
            .Distinct()
            .OrderBy(hint => hint.TaskId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(hint => hint.Category, StringComparer.Ordinal)
            .ToArray();
    }

    private static void AddLegacyHints(
        ICollection<EventTaskCategoryHint> hints,
        IEnumerable<string>? taskIds,
        string category)
    {
        foreach (var taskId in taskIds ?? [])
        {
            hints.Add(new EventTaskCategoryHint(
                taskId,
                category,
                EventTaskCategoryHintSource.Legacy));
        }
    }

    private static string ComputeRevision(
        IReadOnlyList<EventTaskGateDefinition> injectedGates,
        IReadOnlyList<EventTaskGateDefinition> additionalGates,
        IReadOnlyList<EventTaskCategoryHint> hints)
    {
        var input = new StringBuilder();
        AppendGates(input, 'i', injectedGates);
        AppendGates(input, 'a', additionalGates);

        foreach (var hint in hints
                     .OrderBy(value => value.TaskId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(value => value.Category, StringComparer.Ordinal)
                     .ThenBy(value => value.Source))
        {
            input.Append("h|")
                .Append(hint.TaskId.ToLowerInvariant()).Append('|')
                .Append(hint.Category).Append('|')
                .Append((int)hint.Source).Append('\n');
        }

        return Sha256Hex.Compute(input.ToString());
    }

    private static void AppendGates(
        StringBuilder input,
        char source,
        IEnumerable<EventTaskGateDefinition> gates)
    {
        foreach (var gate in gates.OrderBy(value => value.TaskId, StringComparer.OrdinalIgnoreCase))
        {
            input.Append(source).Append('|').Append(gate.TaskId.ToLowerInvariant()).Append('|');
            foreach (var category in gate.Categories.OrderBy(value => value, StringComparer.Ordinal))
            {
                input.Append(category).Append(',');
            }

            input.Append('\n');
        }
    }

    private static bool HasLegacyFields(EventTaskCatalogFileDto dto)
        => dto.HalloweenTaskIds is not null
            || dto.ChristmasTaskIds is not null
            || dto.GeneralTaskIds is not null
            || dto.MortarStrikesTaskIds is not null;

    private static List<string> SortDistinct(IEnumerable<string>? ids)
    {
        return (ids ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool TryNormalizeCategory(string? value, out string category)
    {
        category = EventTaskChainClassifier.NormalizeCategory(value) ?? string.Empty;
        return category.Length != 0;
    }

    internal sealed record ParsedCatalog(EventTaskCatalogFileDto Catalog, bool IsLegacy)
    {
        public static ParsedCatalog Empty { get; } = new(
            new EventTaskCatalogFileDto(),
            IsLegacy: false);
    }
}
