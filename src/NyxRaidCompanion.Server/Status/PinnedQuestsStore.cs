using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class PinnedQuestsStore
{
    internal const int CurrentSchemaVersion = RaidBoardVersions.Schemas.Pins;
    internal const int MaxPinsPerProfile = 500;
    private const string FileName = "pins.json";

    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly string? _customFilePath;

    private bool _loaded;
    private PinnedQuestsDocumentDto _document = new();

    public PinnedQuestsStore(ISptLogger<NyxRaidCompanionMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal PinnedQuestsStore(ISptLogger<NyxRaidCompanionMod> logger, string? filePath)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    public IReadOnlyList<string> GetPinnedQuestIds(string? profileId)
        => GetProfilePins(profileId, static doc => doc.ByProfileId);

    public IReadOnlyList<string> GetPinnedHideoutTargets(string? profileId)
        => GetProfilePins(profileId, static doc => doc.HideoutByProfileId);

    public IReadOnlyList<string> GetPinnedCraftIds(string? profileId)
        => GetProfilePins(profileId, static doc => doc.CraftsByProfileId);

    public IReadOnlyList<string> SetPinnedQuestIds(string? profileId, IEnumerable<string>? questIds)
        => UpdateProfilePins(
            profileId,
            updateQuests: true,
            questIds: questIds,
            updateHideout: false,
            hideoutTargets: null,
            updateCrafts: false,
            craftIds: null).PinnedQuestIds;

    public IReadOnlyList<string> SetPinnedHideoutTargets(string? profileId, IEnumerable<string>? targets)
        => UpdateProfilePins(
            profileId,
            updateQuests: false,
            questIds: null,
            updateHideout: true,
            hideoutTargets: targets,
            updateCrafts: false,
            craftIds: null).PinnedHideoutTargets;

    public IReadOnlyList<string> SetPinnedCraftIds(string? profileId, IEnumerable<string>? craftIds)
        => UpdateProfilePins(
            profileId,
            updateQuests: false,
            questIds: null,
            updateHideout: false,
            hideoutTargets: null,
            updateCrafts: true,
            craftIds: craftIds).PinnedCraftIds;

    public (IReadOnlyList<string> PinnedQuestIds, IReadOnlyList<string> PinnedHideoutTargets) SetAllPins(
        string? profileId,
        IEnumerable<string>? questIds,
        IEnumerable<string>? hideoutTargets)
    {
        var updated = UpdateProfilePins(
            profileId,
            updateQuests: true,
            questIds: questIds,
            updateHideout: true,
            hideoutTargets: hideoutTargets,
            updateCrafts: false,
            craftIds: null);
        return (updated.PinnedQuestIds, updated.PinnedHideoutTargets);
    }

    public (IReadOnlyList<string> PinnedQuestIds, IReadOnlyList<string> PinnedHideoutTargets, IReadOnlyList<string> PinnedCraftIds) SetAllPins(
        string? profileId,
        IEnumerable<string>? questIds,
        IEnumerable<string>? hideoutTargets,
        IEnumerable<string>? craftIds)
        => UpdateProfilePins(
            profileId,
            updateQuests: true,
            questIds: questIds,
            updateHideout: true,
            hideoutTargets: hideoutTargets,
            updateCrafts: true,
            craftIds: craftIds);

    public (IReadOnlyList<string> PinnedQuestIds, IReadOnlyList<string> PinnedHideoutTargets, IReadOnlyList<string> PinnedCraftIds) SetPins(
        string? profileId,
        bool updateQuests = false,
        IEnumerable<string>? questIds = null,
        bool updateHideout = false,
        IEnumerable<string>? hideoutTargets = null,
        bool updateCrafts = false,
        IEnumerable<string>? craftIds = null)
        => UpdateProfilePins(
            profileId,
            updateQuests,
            questIds,
            updateHideout,
            hideoutTargets,
            updateCrafts,
            craftIds);

    private IReadOnlyList<string> GetProfilePins(
        string? profileId,
        Func<PinnedQuestsDocumentDto, Dictionary<string, IReadOnlyList<string>>> mapSelector)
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

    private (IReadOnlyList<string> PinnedQuestIds, IReadOnlyList<string> PinnedHideoutTargets, IReadOnlyList<string> PinnedCraftIds) UpdateProfilePins(
        string? profileId,
        bool updateQuests,
        IEnumerable<string>? questIds,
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
        var normalizedQuests = updateQuests ? NormalizeQuestIds(questIds) : null;
        var normalizedHideout = updateHideout ? NormalizeHideoutTargets(hideoutTargets) : null;
        var normalizedCrafts = updateCrafts ? NormalizeCraftIds(craftIds) : null;

        lock (_gate)
        {
            EnsureLoaded();

            var updatedQuestsMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.ByProfileId,
                StringComparer.OrdinalIgnoreCase);
            var updatedHideoutMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.HideoutByProfileId,
                StringComparer.OrdinalIgnoreCase);
            var updatedCraftsMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.CraftsByProfileId,
                StringComparer.OrdinalIgnoreCase);

            ApplyProfileUpdate(updatedQuestsMap, normalizedProfileId, normalizedQuests);
            ApplyProfileUpdate(updatedHideoutMap, normalizedProfileId, normalizedHideout);
            ApplyProfileUpdate(updatedCraftsMap, normalizedProfileId, normalizedCrafts);

            var updatedDoc = new PinnedQuestsDocumentDto
            {
                SchemaVersion = CurrentSchemaVersion,
                ByProfileId = updatedQuestsMap,
                HideoutByProfileId = updatedHideoutMap,
                CraftsByProfileId = updatedCraftsMap,
            };

            var path = ResolvePath();
            JsonFileBackedStore.Save(path, updatedDoc, Sanitize);
            _document = updatedDoc;

            return (
                ReadProfileMapValue(updatedQuestsMap, normalizedProfileId),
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

        if (normalizedValues.Count == 0)
        {
            map.Remove(normalizedProfileId);
        }
        else
        {
            map[normalizedProfileId] = normalizedValues;
        }
    }

    private static IReadOnlyList<string> ReadProfileMapValue(
        Dictionary<string, IReadOnlyList<string>> map,
        string normalizedProfileId)
        => map.TryGetValue(normalizedProfileId, out var values) ? values : Array.Empty<string>();

    internal static IReadOnlyList<string> NormalizeQuestIds(IEnumerable<string>? questIds)
        => NormalizeDistinctIds(questIds);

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

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        var path = ResolvePath();
        _document = JsonFileBackedStore.LoadOrDefault(
            path,
            new PinnedQuestsDocumentDto(),
            Sanitize,
            LogLoadFailure);
        _loaded = true;
    }

    private void LogLoadFailure(string message)
        => _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Pinned quests: {message}");

    private static PinnedQuestsDocumentDto? Sanitize(PinnedQuestsDocumentDto? dto)
    {
        if (dto is null)
        {
            return null;
        }

        return new PinnedQuestsDocumentDto
        {
            SchemaVersion = CurrentSchemaVersion,
            ByProfileId = SanitizeProfileMap(dto.ByProfileId, NormalizeQuestIds),
            HideoutByProfileId = SanitizeProfileMap(dto.HideoutByProfileId, NormalizeHideoutTargets),
            CraftsByProfileId = SanitizeProfileMap(dto.CraftsByProfileId, NormalizeCraftIds),
        };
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

            var pins = normalizer(rawValues);
            if (pins.Count > 0)
            {
                normalizedMap[rawProfileId.Trim()] = pins;
            }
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

    public sealed class PinnedQuestsDocumentDto
    {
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
