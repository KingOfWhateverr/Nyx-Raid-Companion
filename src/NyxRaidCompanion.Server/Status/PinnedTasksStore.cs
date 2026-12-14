using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class PinnedTasksStore
{
    internal const int CurrentSchemaVersion = RaidBoardVersions.Schemas.Pins;
    internal const int MaxPinsPerProfile = 500;
    private const string FileName = "pins.json";

    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly string? _customFilePath;

    private bool _loaded;
    private PinnedTasksDocumentDto _document = new();

    public PinnedTasksStore(ISptLogger<NyxRaidCompanionMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal PinnedTasksStore(ISptLogger<NyxRaidCompanionMod> logger, string? filePath)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    public bool HasProfileEntry(string? profileId) => GetPinsSnapshot(profileId).Initialized;

    public (IReadOnlyList<string> TaskIds, IReadOnlyList<string> HideoutTargets, IReadOnlyList<string> CraftIds, bool Initialized)
        GetPinsSnapshot(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return (Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), false);
        }

        var id = profileId.Trim();
        lock (_gate)
        {
            EnsureLoaded();
            return (
                ReadProfileMapValue(_document.ByProfileId, id),
                ReadProfileMapValue(_document.HideoutByProfileId, id),
                ReadProfileMapValue(_document.CraftsByProfileId, id),
                _document.ByProfileId.ContainsKey(id)
                    || _document.HideoutByProfileId.ContainsKey(id)
                    || _document.CraftsByProfileId.ContainsKey(id));
        }
    }

    public IReadOnlyList<string> GetPinnedTaskIds(string? profileId)
        => GetProfilePins(profileId, static doc => doc.ByProfileId);

    public IReadOnlyList<string> GetPinnedHideoutTargets(string? profileId)
        => GetProfilePins(profileId, static doc => doc.HideoutByProfileId);

    public IReadOnlyList<string> GetPinnedCraftIds(string? profileId)
        => GetProfilePins(profileId, static doc => doc.CraftsByProfileId);

    public IReadOnlyList<string> SetPinnedTaskIds(string? profileId, IEnumerable<string>? taskIds)
        => UpdateProfilePins(
            profileId,
            updateTasks: true,
            taskIds: taskIds,
            updateHideout: false,
            hideoutTargets: null,
            updateCrafts: false,
            craftIds: null).PinnedTaskIds;

    public IReadOnlyList<string> SetPinnedHideoutTargets(string? profileId, IEnumerable<string>? targets)
        => UpdateProfilePins(
            profileId,
            updateTasks: false,
            taskIds: null,
            updateHideout: true,
            hideoutTargets: targets,
            updateCrafts: false,
            craftIds: null).PinnedHideoutTargets;

    public IReadOnlyList<string> SetPinnedCraftIds(string? profileId, IEnumerable<string>? craftIds)
        => UpdateProfilePins(
            profileId,
            updateTasks: false,
            taskIds: null,
            updateHideout: false,
            hideoutTargets: null,
            updateCrafts: true,
            craftIds: craftIds).PinnedCraftIds;

    public (IReadOnlyList<string> PinnedTaskIds, IReadOnlyList<string> PinnedHideoutTargets) SetAllPins(
        string? profileId,
        IEnumerable<string>? taskIds,
        IEnumerable<string>? hideoutTargets)
    {
        var updated = UpdateProfilePins(
            profileId,
            updateTasks: true,
            taskIds: taskIds,
            updateHideout: true,
            hideoutTargets: hideoutTargets,
            updateCrafts: false,
            craftIds: null);
        return (updated.PinnedTaskIds, updated.PinnedHideoutTargets);
    }

    public (IReadOnlyList<string> PinnedTaskIds, IReadOnlyList<string> PinnedHideoutTargets, IReadOnlyList<string> PinnedCraftIds) SetAllPins(
        string? profileId,
        IEnumerable<string>? taskIds,
        IEnumerable<string>? hideoutTargets,
        IEnumerable<string>? craftIds)
        => UpdateProfilePins(
            profileId,
            updateTasks: true,
            taskIds: taskIds,
            updateHideout: true,
            hideoutTargets: hideoutTargets,
            updateCrafts: true,
            craftIds: craftIds);

    public (IReadOnlyList<string> PinnedTaskIds, IReadOnlyList<string> PinnedHideoutTargets, IReadOnlyList<string> PinnedCraftIds) SetPins(
        string? profileId,
        bool updateTasks = false,
        IEnumerable<string>? taskIds = null,
        bool updateHideout = false,
        IEnumerable<string>? hideoutTargets = null,
        bool updateCrafts = false,
        IEnumerable<string>? craftIds = null)
        => UpdateProfilePins(
            profileId,
            updateTasks,
            taskIds,
            updateHideout,
            hideoutTargets,
            updateCrafts,
            craftIds);

    private IReadOnlyList<string> GetProfilePins(
        string? profileId,
        Func<PinnedTasksDocumentDto, Dictionary<string, IReadOnlyList<string>>> mapSelector)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return Array.Empty<string>();
        }

        var normalizedProfileId = profileId.Trim();
        lock (_gate)
        {
            EnsureLoaded();
            return mapSelector(_document).TryGetValue(normalizedProfileId, out var pins)
                ? pins
                : Array.Empty<string>();
        }
    }

    private (IReadOnlyList<string> PinnedTaskIds, IReadOnlyList<string> PinnedHideoutTargets, IReadOnlyList<string> PinnedCraftIds) UpdateProfilePins(
        string? profileId,
        bool updateTasks,
        IEnumerable<string>? taskIds,
        bool updateHideout,
        IEnumerable<string>? hideoutTargets,
        bool updateCrafts,
        IEnumerable<string>? craftIds)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return (Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
        }

        var normalizedProfileId = profileId.Trim();
        var normalizedTasks = updateTasks ? NormalizeTaskIds(taskIds) : null;
        var normalizedHideout = updateHideout ? NormalizeHideoutTargets(hideoutTargets) : null;
        var normalizedCrafts = updateCrafts ? NormalizeCraftIds(craftIds) : null;

        lock (_gate)
        {
            EnsureLoaded(forWrite: true);

            var updatedTasksMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.ByProfileId,
                StringComparer.OrdinalIgnoreCase);
            var updatedHideoutMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.HideoutByProfileId,
                StringComparer.OrdinalIgnoreCase);
            var updatedCraftsMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.CraftsByProfileId,
                StringComparer.OrdinalIgnoreCase);

            ApplyProfileUpdate(updatedTasksMap, normalizedProfileId, normalizedTasks);
            ApplyProfileUpdate(updatedHideoutMap, normalizedProfileId, normalizedHideout);
            ApplyProfileUpdate(updatedCraftsMap, normalizedProfileId, normalizedCrafts);
            updatedTasksMap.TryAdd(normalizedProfileId, Array.Empty<string>());

            var updatedDoc = new PinnedTasksDocumentDto
            {
                SchemaVersion = CurrentSchemaVersion,
                ByProfileId = updatedTasksMap,
                HideoutByProfileId = updatedHideoutMap,
                CraftsByProfileId = updatedCraftsMap,
            };

            var path = ResolvePath();
            JsonFileBackedStore.Save(path, updatedDoc, Sanitize);
            _document = updatedDoc;
            _loaded = true;

            return (
                ReadProfileMapValue(updatedTasksMap, normalizedProfileId),
                ReadProfileMapValue(updatedHideoutMap, normalizedProfileId),
                ReadProfileMapValue(updatedCraftsMap, normalizedProfileId));
        }
    }

    private static void ApplyProfileUpdate(
        Dictionary<string, IReadOnlyList<string>> map,
        string normalizedProfileId,
        IReadOnlyList<string>? normalizedValues)
    {
        if (normalizedValues is null)
        {
            return;
        }

        map[normalizedProfileId] = normalizedValues;
    }

    private static IReadOnlyList<string> ReadProfileMapValue(
        Dictionary<string, IReadOnlyList<string>> map,
        string normalizedProfileId)
        => map.TryGetValue(normalizedProfileId, out var values) ? values : Array.Empty<string>();

    internal static IReadOnlyList<string> NormalizeTaskIds(IEnumerable<string>? taskIds)
        => NormalizeDistinctIds(taskIds);

    internal static IReadOnlyList<string> NormalizeCraftIds(IEnumerable<string>? craftIds)
        => NormalizeDistinctIds(craftIds);

    private static IReadOnlyList<string> NormalizeDistinctIds(IEnumerable<string>? ids)
    {
        if (ids is null)
        {
            return Array.Empty<string>();
        }

        return ids
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Select(static id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxPinsPerProfile)
            .ToArray();
    }

    internal static IReadOnlyList<string> NormalizeHideoutTargets(IEnumerable<string>? targets)
    {
        if (targets is null)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in targets)
        {
            if (!TryNormalizeHideoutTarget(raw, out var normalized))
            {
                continue;
            }

            if (seen.Add(normalized))
            {
                list.Add(normalized);
                if (list.Count >= MaxPinsPerProfile)
                {
                    break;
                }
            }
        }

        return list.ToArray();
    }

    private static bool TryNormalizeHideoutTarget(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        var colonIndex = trimmed.IndexOf(':');
        if (colonIndex <= 0 || colonIndex >= trimmed.Length - 1)
        {
            return false;
        }

        if (trimmed.IndexOf(':', colonIndex + 1) >= 0)
        {
            return false;
        }

        var areaPart = trimmed.AsSpan(0, colonIndex).Trim();
        var levelPart = trimmed.AsSpan(colonIndex + 1).Trim();
        if (!int.TryParse(areaPart, NumberStyles.None, CultureInfo.InvariantCulture, out var areaType)
            || !int.TryParse(levelPart, NumberStyles.None, CultureInfo.InvariantCulture, out var level))
        {
            return false;
        }

        if (areaType < 0 || level < 1)
        {
            return false;
        }

        normalized = $"{areaType.ToString(CultureInfo.InvariantCulture)}:{level.ToString(CultureInfo.InvariantCulture)}";
        return true;
    }

    private void EnsureLoaded(bool forWrite = false)
    {
        if (_loaded && !forWrite)
        {
            return;
        }

        var path = ResolvePath();
        var result = JsonFileBackedStore.Load<PinnedTasksDocumentDto>(path, CurrentSchemaVersion, Sanitize, LogLoadFailure);
        _loaded = result.CanCache;
        if (forWrite)
        {
            JsonFileBackedStore.PrepareWrite(path, result);
        }

        if (result.Status != JsonStoreLoadStatus.TransientError)
        {
            _document = result.Value ?? new PinnedTasksDocumentDto();
        }
    }

    private void LogLoadFailure(string message)
        => _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Pinned tasks: {message}");

    private static PinnedTasksDocumentDto? Sanitize(PinnedTasksDocumentDto? dto)
    {
        if (dto is null)
        {
            return null;
        }

        var tasksByProfile = SanitizeProfileMap(dto.ByProfileId, NormalizeTaskIds);
        ReadTaskPinAlias(tasksByProfile, dto.TaskIds, dto.ProfileId);
        ReadTaskPinAlias(tasksByProfile, dto.LegacyTaskIds, dto.ProfileId);

        return new PinnedTasksDocumentDto
        {
            SchemaVersion = CurrentSchemaVersion,
            ByProfileId = tasksByProfile,
            HideoutByProfileId = SanitizeProfileMap(dto.HideoutByProfileId, NormalizeHideoutTargets),
            CraftsByProfileId = SanitizeProfileMap(dto.CraftsByProfileId, NormalizeCraftIds),
        };
    }

    private static void ReadTaskPinAlias(
        Dictionary<string, IReadOnlyList<string>> pinsByProfile,
        JsonElement alias,
        string? profileId)
    {
        if (alias.ValueKind == JsonValueKind.Array && !string.IsNullOrWhiteSpace(profileId))
        {
            MergeTaskPins(pinsByProfile, profileId, alias);
        }
        else if (alias.ValueKind == JsonValueKind.Object)
        {
            foreach (var profile in alias.EnumerateObject())
            {
                MergeTaskPins(pinsByProfile, profile.Name, profile.Value);
            }
        }
    }

    private static void MergeTaskPins(
        Dictionary<string, IReadOnlyList<string>> pinsByProfile,
        string profileId,
        JsonElement values)
    {
        var id = profileId.Trim();
        if (id.Length == 0 || values.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var aliases = values.EnumerateArray()
            .Where(static value => value.ValueKind == JsonValueKind.String)
            .Select(static value => value.GetString()!);
        var pins = NormalizeTaskIds(ReadProfileMapValue(pinsByProfile, id).Concat(aliases));
        pinsByProfile[id] = pins;
    }

    private static Dictionary<string, IReadOnlyList<string>> SanitizeProfileMap(
        Dictionary<string, IReadOnlyList<string>>? source,
        Func<IEnumerable<string>?, IReadOnlyList<string>> normalizer)
    {
        var normalizedMap = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
        {
            return normalizedMap;
        }

        foreach (var (rawProfileId, rawValues) in source)
        {
            if (string.IsNullOrWhiteSpace(rawProfileId))
            {
                continue;
            }

            normalizedMap[rawProfileId.Trim()] = normalizer(rawValues);
        }

        return normalizedMap;
    }

    private string ResolvePath()
    {
        if (_customFilePath is not null)
        {
            return _customFilePath;
        }

        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, FileName);
    }

    public sealed class PinnedTasksDocumentDto
    {
        internal JsonElement TaskIds { get; private set; }
        internal JsonElement LegacyTaskIds { get; private set; }
        internal string? ProfileId { get; private set; }

        [JsonPropertyName("pinnedTaskIds")]
        public JsonElement TaskPins { set => TaskIds = value; }

        [JsonPropertyName("pinnedQuestIds")]
        public JsonElement LegacyTaskPins { set => LegacyTaskIds = value; }

        [JsonPropertyName("profileId")]
        public string? PinsProfileId { set => ProfileId = value; }

        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        [JsonPropertyName("byProfileId")]
        public Dictionary<string, IReadOnlyList<string>> ByProfileId { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("hideoutByProfileId")]
        public Dictionary<string, IReadOnlyList<string>> HideoutByProfileId { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("craftsByProfileId")]
        public Dictionary<string, IReadOnlyList<string>> CraftsByProfileId { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
