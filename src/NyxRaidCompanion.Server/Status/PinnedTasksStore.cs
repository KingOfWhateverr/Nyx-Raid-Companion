using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class PinnedTasksStore
{
    internal const int CurrentSchemaVersion = RaidBoardVersions.Schemas.Pins;
    internal const int MaxPinIdLength = 128;
    internal const int MaxPinsPerProfile = 500;
    internal const int MaxProfiles = 64;
    private const int RetryBackoffMs = 5_000;
    private const string FileName = "pins.json";

    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly string? _customFilePath;
    private readonly Dictionary<string, string> _revisionCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly Func<long> _tickCountProvider;
    private long _retryAfter;
    private bool _loaded;
    private JsonStoreLoadStatus _lastLoadStatus = JsonStoreLoadStatus.Missing;
    private PinnedTasksDocumentDto _document = new();

    public PinnedTasksStore(ISptLogger<NyxRaidCompanionMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal PinnedTasksStore(ISptLogger<NyxRaidCompanionMod> logger, string? filePath, Func<long>? tickCountProvider = null)
    {
        _logger = logger;
        _tickCountProvider = tickCountProvider ?? (static () => Environment.TickCount64);
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    public bool HasProfileEntry(string? profileId) => GetPinsSnapshot(profileId).Initialized;

    public (IReadOnlyList<string> TaskIds, IReadOnlyList<string> HideoutTargets, IReadOnlyList<string> CraftIds, bool Initialized)
        GetPinsSnapshot(string? profileId)
    {
        var pins = GetPinsSnapshotWithItems(profileId);
        return (pins.TaskIds, pins.HideoutTargets, pins.CraftIds, pins.Initialized);
    }

    internal (IReadOnlyList<string> TaskIds, IReadOnlyList<string> HideoutTargets, IReadOnlyList<string> CraftIds,
        IReadOnlyList<string> PinnedItemTpls, bool Initialized) GetPinsSnapshotWithItems(string? profileId)
    {
        var full = GetFullPinsSnapshot(profileId);
        return (full.TaskIds, full.HideoutTargets, full.CraftIds, full.PinnedItemTpls, full.Initialized);
    }

    internal (IReadOnlyList<string> TaskIds, IReadOnlyList<string> HideoutTargets, IReadOnlyList<string> CraftIds,
        IReadOnlyList<string> PinnedItemTpls, IReadOnlyList<string> PinnedAchievementIds, bool Initialized) GetFullPinsSnapshot(string? profileId)
    {
        var full = GetFullPinsSnapshotWithEnding(profileId);
        return (full.TaskIds, full.HideoutTargets, full.CraftIds, full.PinnedItemTpls, full.PinnedAchievementIds, full.Initialized);
    }

    internal (IReadOnlyList<string> TaskIds, IReadOnlyList<string> HideoutTargets, IReadOnlyList<string> CraftIds,
        IReadOnlyList<string> PinnedItemTpls, IReadOnlyList<string> PinnedAchievementIds, string? PinnedEndingId, bool Initialized) GetFullPinsSnapshotWithEnding(string? profileId)
    {
        var full = GetFullPinsSnapshotComplete(profileId);
        return (full.TaskIds, full.HideoutTargets, full.CraftIds, full.PinnedItemTpls, full.PinnedAchievementIds, full.PinnedEndingId, full.Initialized);
    }

    internal (IReadOnlyList<string> TaskIds, IReadOnlyList<string> HideoutTargets, IReadOnlyList<string> CraftIds,
        IReadOnlyList<string> CraftUnlockIds, IReadOnlyList<string> PinnedItemTpls, IReadOnlyList<string> PinnedAchievementIds,
        string? PinnedEndingId, bool Initialized) GetFullPinsSnapshotComplete(string? profileId)
    {
        lock (_gate)
        {
            EnsureLoaded();
            ThrowIfUnavailableLocked();
            if (string.IsNullOrWhiteSpace(profileId))
            {
                return (Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), null, false);
            }

            var id = profileId.Trim();
            _document.PinnedEndingByProfileId.TryGetValue(id, out var pinnedEndingId);
            return (
                ReadProfileMapValue(_document.ByProfileId, id),
                ReadProfileMapValue(_document.HideoutByProfileId, id),
                ReadProfileMapValue(_document.CraftsByProfileId, id),
                ReadProfileMapValue(_document.CraftUnlocksByProfileId, id),
                ReadProfileMapValue(_document.PinnedItemTpls, id),
                ReadProfileMapValue(_document.PinnedAchievementIds, id),
                string.IsNullOrWhiteSpace(pinnedEndingId) ? null : pinnedEndingId,
                _document.ByProfileId.ContainsKey(id)
                    || _document.HideoutByProfileId.ContainsKey(id)
                    || _document.CraftsByProfileId.ContainsKey(id)
                    || _document.CraftUnlocksByProfileId.ContainsKey(id)
                    || _document.PinnedItemTpls.ContainsKey(id)
                    || _document.PinnedAchievementIds.ContainsKey(id)
                    || _document.PinnedEndingByProfileId.ContainsKey(id));
        }
    }

    public string GetProfileRevision(string? profileId)
    {
        var normalized = string.IsNullOrWhiteSpace(profileId) ? string.Empty : profileId.Trim();
        lock (_gate)
        {
            EnsureLoaded();
            if (!_loaded)
            {
                return $"unavailable:{_lastLoadStatus}";
            }

            if (_revisionCache.TryGetValue(normalized, out var cached))
            {
                return cached;
            }

            string revision;
            if (normalized.Length == 0)
            {
                revision = "empty";
            }
            else
            {
                var tasks = ReadProfileMapValue(_document.ByProfileId, normalized);
                var hideout = ReadProfileMapValue(_document.HideoutByProfileId, normalized);
                var crafts = ReadProfileMapValue(_document.CraftsByProfileId, normalized);
                var craftUnlocks = ReadProfileMapValue(_document.CraftUnlocksByProfileId, normalized);
                var initialized = _document.ByProfileId.ContainsKey(normalized)
                    || _document.HideoutByProfileId.ContainsKey(normalized)
                    || _document.CraftsByProfileId.ContainsKey(normalized)
                    || _document.CraftUnlocksByProfileId.ContainsKey(normalized)
                    || _document.PinnedItemTpls.ContainsKey(normalized)
                    || _document.PinnedAchievementIds.ContainsKey(normalized)
                    || _document.PinnedEndingByProfileId.ContainsKey(normalized);
                var sb = new StringBuilder();
                sb.Append(initialized ? '1' : '0').Append('|')
                    .AppendJoin(',', tasks).Append('|')
                    .AppendJoin(',', hideout).Append('|')
                    .AppendJoin(',', crafts).Append('|')
                    .AppendJoin(',', ReadProfileMapValue(_document.PinnedItemTpls, normalized));
                if (craftUnlocks.Count > 0)
                {
                    sb.Append("|cu:").AppendJoin(',', craftUnlocks);
                }
                var achievements = ReadProfileMapValue(_document.PinnedAchievementIds, normalized);
                if (achievements.Count > 0)
                {
                    sb.Append('|').AppendJoin(',', achievements);
                }

                if (_document.PinnedEndingByProfileId.TryGetValue(normalized, out var endingId)
                    && !string.IsNullOrWhiteSpace(endingId))
                {
                    sb.Append("|ending:").Append(endingId);
                }

                revision = Sha256Hex.Compute(sb.ToString())[..16];
            }

            if (_revisionCache.Count >= MaxProfiles * 2)
            {
                _revisionCache.Clear();
            }

            _revisionCache[normalized] = revision;
            return revision;
        }
    }

    public IReadOnlyList<string> GetPinnedTaskIds(string? profileId)
        => GetProfilePins(profileId, static doc => doc.ByProfileId);

    public IReadOnlyList<string> GetPinnedHideoutTargets(string? profileId)
        => GetProfilePins(profileId, static doc => doc.HideoutByProfileId);

    public IReadOnlyList<string> GetPinnedCraftIds(string? profileId)
        => GetProfilePins(profileId, static doc => doc.CraftsByProfileId);

    public IReadOnlyList<string> GetPinnedItemTpls(string? profileId)
        => GetProfilePins(profileId, static doc => doc.PinnedItemTpls);

    public IReadOnlyList<string> SetPinnedItemTpls(string? profileId, IEnumerable<string>? itemTpls)
        => UpdateProfilePins(profileId, false, null, false, null, false, null, itemTpls ?? []).PinnedItemTpls;

    public IReadOnlyList<string> GetPinnedAchievementIds(string? profileId)
        => GetProfilePins(profileId, static doc => doc.PinnedAchievementIds);

    public IReadOnlyList<string> SetPinnedAchievementIds(string? profileId, IEnumerable<string>? achievementIds)
        => UpdateProfilePins(profileId, false, null, false, null, false, null, null, achievementIds ?? []).PinnedAchievementIds;

    public string? GetPinnedEndingId(string? profileId) => GetFullPinsSnapshotWithEnding(profileId).PinnedEndingId;

    public string? SetPinnedEndingId(string? profileId, string? endingId)
        => UpdateProfilePinsWithEnding(profileId, false, null, false, null, false, null, null, null, updateEnding: true, endingId: endingId).PinnedEndingId;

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
    {
        var pins = SetAllPins(profileId, taskIds, hideoutTargets, craftIds, null);
        return (pins.PinnedTaskIds, pins.PinnedHideoutTargets, pins.PinnedCraftIds);
    }

    public (IReadOnlyList<string> PinnedTaskIds, IReadOnlyList<string> PinnedHideoutTargets, IReadOnlyList<string> PinnedCraftIds,
        IReadOnlyList<string> PinnedItemTpls) SetAllPins(
        string? profileId,
        IEnumerable<string>? taskIds,
        IEnumerable<string>? hideoutTargets,
        IEnumerable<string>? craftIds,
        IEnumerable<string>? itemTpls)
    {
        var saved = UpdateProfilePins(
            profileId,
            updateTasks: true,
            taskIds: taskIds,
            updateHideout: true,
            hideoutTargets: hideoutTargets,
            updateCrafts: true,
            craftIds: craftIds,
            itemTpls: itemTpls);
        return (saved.PinnedTaskIds, saved.PinnedHideoutTargets, saved.PinnedCraftIds, saved.PinnedItemTpls);
    }

    public (IReadOnlyList<string> PinnedTaskIds, IReadOnlyList<string> PinnedHideoutTargets, IReadOnlyList<string> PinnedCraftIds) SetPins(
        string? profileId,
        bool updateTasks = false,
        IEnumerable<string>? taskIds = null,
        bool updateHideout = false,
        IEnumerable<string>? hideoutTargets = null,
        bool updateCrafts = false,
        IEnumerable<string>? craftIds = null)
    {
        var pins = UpdateProfilePins(profileId, updateTasks, taskIds, updateHideout, hideoutTargets, updateCrafts, craftIds);
        return (pins.PinnedTaskIds, pins.PinnedHideoutTargets, pins.PinnedCraftIds);
    }

    private IReadOnlyList<string> GetProfilePins(
        string? profileId,
        Func<PinnedTasksDocumentDto, Dictionary<string, IReadOnlyList<string>>> mapSelector)
    {
        lock (_gate)
        {
            EnsureLoaded();
            ThrowIfUnavailableLocked();
            if (string.IsNullOrWhiteSpace(profileId))
            {
                return Array.Empty<string>();
            }

            var normalizedProfileId = profileId.Trim();
            return mapSelector(_document).TryGetValue(normalizedProfileId, out var pins)
                ? pins
                : Array.Empty<string>();
        }
    }

    internal (IReadOnlyList<string> PinnedTaskIds, IReadOnlyList<string> PinnedHideoutTargets, IReadOnlyList<string> PinnedCraftIds,
        IReadOnlyList<string> PinnedItemTpls, IReadOnlyList<string> PinnedAchievementIds) UpdateProfilePins(
        string? profileId,
        bool updateTasks,
        IEnumerable<string>? taskIds,
        bool updateHideout,
        IEnumerable<string>? hideoutTargets,
        bool updateCrafts,
        IEnumerable<string>? craftIds,
        IEnumerable<string>? itemTpls = null,
        IEnumerable<string>? achievementIds = null)
    {
        var updated = UpdateProfilePinsWithEnding(
            profileId,
            updateTasks,
            taskIds,
            updateHideout,
            hideoutTargets,
            updateCrafts,
            craftIds,
            itemTpls,
            achievementIds,
            updateEnding: false,
            endingId: null);
        return (updated.PinnedTaskIds, updated.PinnedHideoutTargets, updated.PinnedCraftIds, updated.PinnedItemTpls, updated.PinnedAchievementIds);
    }

    internal (IReadOnlyList<string> PinnedTaskIds, IReadOnlyList<string> PinnedHideoutTargets, IReadOnlyList<string> PinnedCraftIds,
        IReadOnlyList<string> PinnedItemTpls, IReadOnlyList<string> PinnedAchievementIds, string? PinnedEndingId) UpdateProfilePinsWithEnding(
        string? profileId,
        bool updateTasks,
        IEnumerable<string>? taskIds,
        bool updateHideout,
        IEnumerable<string>? hideoutTargets,
        bool updateCrafts,
        IEnumerable<string>? craftIds,
        IEnumerable<string>? itemTpls = null,
        IEnumerable<string>? achievementIds = null,
        bool updateEnding = false,
        string? endingId = null)
    {
        var res = UpdateProfilePinsComplete(
            profileId, updateTasks, taskIds, updateHideout, hideoutTargets,
            updateCrafts, craftIds, updateCraftUnlocks: false, craftUnlockIds: null,
            itemTpls: itemTpls, achievementIds: achievementIds, updateEnding: updateEnding, endingId: endingId);
        return (res.PinnedTaskIds, res.PinnedHideoutTargets, res.PinnedCraftIds, res.PinnedItemTpls, res.PinnedAchievementIds, res.PinnedEndingId);
    }

    internal (IReadOnlyList<string> PinnedTaskIds, IReadOnlyList<string> PinnedHideoutTargets, IReadOnlyList<string> PinnedCraftIds,
        IReadOnlyList<string> PinnedCraftUnlockIds, IReadOnlyList<string> PinnedItemTpls, IReadOnlyList<string> PinnedAchievementIds,
        string? PinnedEndingId) UpdateProfilePinsComplete(
        string? profileId,
        bool updateTasks,
        IEnumerable<string>? taskIds,
        bool updateHideout,
        IEnumerable<string>? hideoutTargets,
        bool updateCrafts,
        IEnumerable<string>? craftIds,
        bool updateCraftUnlocks = false,
        IEnumerable<string>? craftUnlockIds = null,
        IEnumerable<string>? itemTpls = null,
        IEnumerable<string>? achievementIds = null,
        bool updateEnding = false,
        string? endingId = null)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return ([], [], [], [], [], [], null);
        }

        var normalizedProfileId = profileId.Trim();
        var normalizedTasks = updateTasks ? NormalizeTaskIds(taskIds) : null;
        var normalizedHideout = updateHideout ? NormalizeHideoutTargets(hideoutTargets) : null;
        var normalizedCrafts = updateCrafts ? NormalizeCraftIds(craftIds) : null;
        var normalizedCraftUnlocks = updateCraftUnlocks ? NormalizeCraftIds(craftUnlockIds) : null;
        var normalizedItems = itemTpls is null ? null : NormalizeDistinctIds(itemTpls);
        var normalizedAchievements = achievementIds is null ? null : NormalizeDistinctIds(achievementIds);
        var normalizedEnding = updateEnding ? NormalizeSinglePinId(endingId) : null;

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
            var updatedCraftUnlocksMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.CraftUnlocksByProfileId,
                StringComparer.OrdinalIgnoreCase);

            var updatedItemsMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.PinnedItemTpls,
                StringComparer.OrdinalIgnoreCase);
            var updatedAchievementsMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.PinnedAchievementIds,
                StringComparer.OrdinalIgnoreCase);
            var updatedEndingMap = new Dictionary<string, string>(
                _document.PinnedEndingByProfileId,
                StringComparer.OrdinalIgnoreCase);

            ApplyProfileUpdate(updatedTasksMap, normalizedProfileId, normalizedTasks);
            ApplyProfileUpdate(updatedHideoutMap, normalizedProfileId, normalizedHideout);
            ApplyProfileUpdate(updatedCraftsMap, normalizedProfileId, normalizedCrafts);
            ApplyProfileUpdate(updatedCraftUnlocksMap, normalizedProfileId, normalizedCraftUnlocks);
            ApplyProfileUpdate(updatedItemsMap, normalizedProfileId, normalizedItems);
            ApplyProfileUpdate(updatedAchievementsMap, normalizedProfileId, normalizedAchievements);
            if (updateEnding)
            {
                if (normalizedEnding is null)
                {
                    updatedEndingMap.Remove(normalizedProfileId);
                }
                else
                {
                    updatedEndingMap[normalizedProfileId] = normalizedEnding;
                }
            }
            updatedTasksMap.TryAdd(normalizedProfileId, Array.Empty<string>());
            EnforceProfileLimit(
                updatedTasksMap,
                updatedHideoutMap,
                updatedCraftsMap,
                updatedCraftUnlocksMap,
                updatedItemsMap,
                updatedAchievementsMap,
                updatedEndingMap,
                normalizedProfileId);

            var updatedDoc = new PinnedTasksDocumentDto
            {
                SchemaVersion = CurrentSchemaVersion,
                ByProfileId = updatedTasksMap,
                HideoutByProfileId = updatedHideoutMap,
                CraftsByProfileId = updatedCraftsMap,
                CraftUnlocksByProfileId = updatedCraftUnlocksMap,
                PinnedItemTpls = updatedItemsMap,
                PinnedAchievementIds = updatedAchievementsMap,
                PinnedEndingByProfileId = updatedEndingMap,
            };

            var path = ResolvePath();
            JsonFileBackedStore.Save(path, updatedDoc, Sanitize);
            _document = updatedDoc;
            _retryAfter = 0;
            _loaded = true;
            _lastLoadStatus = JsonStoreLoadStatus.Loaded;
            _revisionCache.Clear();

            updatedEndingMap.TryGetValue(normalizedProfileId, out var savedEnding);
            return (
                ReadProfileMapValue(updatedTasksMap, normalizedProfileId),
                ReadProfileMapValue(updatedHideoutMap, normalizedProfileId),
                ReadProfileMapValue(updatedCraftsMap, normalizedProfileId),
                ReadProfileMapValue(updatedCraftUnlocksMap, normalizedProfileId),
                ReadProfileMapValue(updatedItemsMap, normalizedProfileId),
                ReadProfileMapValue(updatedAchievementsMap, normalizedProfileId),
                string.IsNullOrWhiteSpace(savedEnding) ? null : savedEnding);
        }
    }

    internal static string? NormalizeSinglePinId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var trimmed = id.Trim();
        return trimmed.Length <= MaxPinIdLength ? trimmed : null;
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
            .Where(static id => id.Length <= MaxPinIdLength)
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
        if (!forWrite && (_loaded || _tickCountProvider() < _retryAfter))
        {
            return;
        }

        var path = ResolvePath();
        var result = JsonFileBackedStore.Load<PinnedTasksDocumentDto>(path, CurrentSchemaVersion, Sanitize, LogLoadFailure);
        _lastLoadStatus = result.Status;
        _retryAfter = result.CanCache ? 0 : _tickCountProvider() + RetryBackoffMs;
        _loaded = result.CanCache;
        if (forWrite)
        {
            JsonFileBackedStore.PrepareWrite(path, result);
        }

        if (result.Status != JsonStoreLoadStatus.TransientError)
        {
            _document = result.Value ?? new PinnedTasksDocumentDto();
            _revisionCache.Clear();
        }
    }

    private void ThrowIfUnavailableLocked()
    {
        if (!_loaded && _lastLoadStatus is JsonStoreLoadStatus.TransientError
            or JsonStoreLoadStatus.CorruptJson
            or JsonStoreLoadStatus.UnsupportedSchema)
        {
            throw new IOException("Settings store is temporarily unavailable.");
        }
    }

    private static void EnforceProfileLimit(
        Dictionary<string, IReadOnlyList<string>> tasksMap,
        Dictionary<string, IReadOnlyList<string>> hideoutMap,
        Dictionary<string, IReadOnlyList<string>> craftsMap,
        Dictionary<string, IReadOnlyList<string>> craftUnlocksMap,
        Dictionary<string, IReadOnlyList<string>> itemsMap,
        Dictionary<string, IReadOnlyList<string>> achievementsMap,
        Dictionary<string, string> endingMap,
        string? protectedProfileId = null)
    {
        var distinctKeys = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var map in new[] { tasksMap, hideoutMap, craftsMap, craftUnlocksMap, itemsMap, achievementsMap })
        {
            foreach (var key in map.Keys)
            {
                if (seen.Add(key))
                {
                    distinctKeys.Add(key);
                }
            }
        }

        foreach (var key in endingMap.Keys)
        {
            if (seen.Add(key))
            {
                distinctKeys.Add(key);
            }
        }

        while (distinctKeys.Count > MaxProfiles)
        {
            var victimIndex = -1;
            for (var i = 0; i < distinctKeys.Count; i++)
            {
                var candidate = distinctKeys[i];
                if (protectedProfileId is not null
                    && string.Equals(candidate, protectedProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (victimIndex < 0)
                {
                    victimIndex = i;
                }

                if (ReadProfileMapValue(tasksMap, candidate).Count == 0
                    && ReadProfileMapValue(hideoutMap, candidate).Count == 0
                    && ReadProfileMapValue(craftsMap, candidate).Count == 0
                    && ReadProfileMapValue(craftUnlocksMap, candidate).Count == 0
                    && ReadProfileMapValue(itemsMap, candidate).Count == 0
                    && ReadProfileMapValue(achievementsMap, candidate).Count == 0
                    && !endingMap.ContainsKey(candidate))
                {
                    victimIndex = i;
                    break;
                }
            }

            if (victimIndex < 0)
            {
                break;
            }

            var victim = distinctKeys[victimIndex];
            distinctKeys.RemoveAt(victimIndex);
            tasksMap.Remove(victim);
            hideoutMap.Remove(victim);
            craftsMap.Remove(victim);
            craftUnlocksMap.Remove(victim);
            itemsMap.Remove(victim);
            achievementsMap.Remove(victim);
            endingMap.Remove(victim);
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
        var hideoutByProfile = SanitizeProfileMap(dto.HideoutByProfileId, NormalizeHideoutTargets);
        var craftsByProfile = SanitizeProfileMap(dto.CraftsByProfileId, NormalizeCraftIds);
        var craftUnlocksByProfile = SanitizeProfileMap(dto.CraftUnlocksByProfileId, NormalizeCraftIds);
        var itemsByProfile = SanitizeProfileMap(dto.PinnedItemTpls, NormalizeDistinctIds);
        var achievementsByProfile = SanitizeProfileMap(dto.PinnedAchievementIds, NormalizeDistinctIds);
        var endingsByProfile = SanitizeSinglePinProfileMap(dto.PinnedEndingByProfileId);
        EnforceProfileLimit(tasksByProfile, hideoutByProfile, craftsByProfile, craftUnlocksByProfile, itemsByProfile, achievementsByProfile, endingsByProfile);

        return new PinnedTasksDocumentDto
        {
            SchemaVersion = CurrentSchemaVersion,
            ByProfileId = tasksByProfile,
            HideoutByProfileId = hideoutByProfile,
            CraftsByProfileId = craftsByProfile,
            CraftUnlocksByProfileId = craftUnlocksByProfile,
            PinnedItemTpls = itemsByProfile,
            PinnedAchievementIds = achievementsByProfile,
            PinnedEndingByProfileId = endingsByProfile,
        };
    }

    private static Dictionary<string, string> SanitizeSinglePinProfileMap(Dictionary<string, string>? source)
    {
        var normalizedMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
        {
            return normalizedMap;
        }

        foreach (var (rawProfileId, rawValue) in source)
        {
            if (string.IsNullOrWhiteSpace(rawProfileId))
            {
                continue;
            }

            var normalizedValue = NormalizeSinglePinId(rawValue);
            if (normalizedValue is not null)
            {
                normalizedMap[rawProfileId.Trim()] = normalizedValue;
            }
        }

        return normalizedMap;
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

        [JsonPropertyName("pinnedItemTpls")]
        public Dictionary<string, IReadOnlyList<string>> PinnedItemTpls { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("pinnedAchievementIds")]
        public Dictionary<string, IReadOnlyList<string>> PinnedAchievementIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("pinnedEndingByProfileId")]
        public Dictionary<string, string> PinnedEndingByProfileId { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("craftsByProfileId")]
        public Dictionary<string, IReadOnlyList<string>> CraftsByProfileId { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("craftUnlocksByProfileId")]
        public Dictionary<string, IReadOnlyList<string>> CraftUnlocksByProfileId { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
