using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Achievements;

[Injectable(InjectionType.Singleton)]
public sealed class SptAchievementCatalog
{
    private static readonly string[] ConditionLocaleSuffixes =
    [
        string.Empty,
        "description",
        "name",
        "title",
    ];

    private readonly object _gate = new();
    private readonly TemplateTable _templates;
    private readonly JsonUtil _jsonUtil;
    private readonly SptDisplayNameResolver _displayNames;
    private readonly TaskIndexRewardExtractor _rewardExtractor;
    private readonly MapLocaleResolver _mapLocale;
    private SptAchievementCatalogSnapshot _snapshot = SptAchievementCatalogSnapshot.Empty;
    private AchievementSourceKey _cachedSourceKey;
    private bool _hasSnapshot;
    private bool _invalidated = true;

    public SptAchievementCatalog(
        TemplateTable templates,
        JsonUtil jsonUtil,
        SptDisplayNameResolver displayNames,
        TaskIndexRewardExtractor rewardExtractor,
        MapLocaleResolver mapLocale)
    {
        _templates = templates;
        _jsonUtil = jsonUtil;
        _displayNames = displayNames;
        _rewardExtractor = rewardExtractor;
        _mapLocale = mapLocale;
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _snapshot = SptAchievementCatalogSnapshot.Empty;
            _cachedSourceKey = default;
            _hasSnapshot = false;
            _invalidated = true;
        }
    }

    public IReadOnlyList<AchievementCatalogEntry> LoadAll()
        => LoadAll(out _);

    internal IReadOnlyList<AchievementCatalogEntry> LoadAll(out string catalogVersion)
    {
        lock (_gate)
        {
            return LoadAllUnsafe(out catalogVersion);
        }
    }

    internal SptAchievementCatalogSnapshot LoadSnapshot()
    {
        lock (_gate)
        {
            LoadAllUnsafe(out _);
            return _snapshot;
        }
    }

    public bool TryGetById(string? achievementId, out AchievementCatalogEntry? entry)
    {
        entry = null;
        if (string.IsNullOrWhiteSpace(achievementId))
        {
            return false;
        }

        lock (_gate)
        {
            LoadAllUnsafe(out _);
            return _snapshot.EntriesById.TryGetValue(achievementId.Trim(), out entry);
        }
    }

    private IReadOnlyList<AchievementCatalogEntry> LoadAllUnsafe(out string catalogVersion)
    {
        var localeCode = _displayNames.ActiveLocaleCode ?? string.Empty;
        var achievements = _templates.Achievements;
        var customAchievements = _templates.CustomAchievements;
        var currentKey = new AchievementSourceKey(
            localeCode,
            achievements,
            achievements?.Count ?? -1,
            customAchievements,
            customAchievements?.Count ?? -1);

        if (!_invalidated && _hasSnapshot && _cachedSourceKey.Matches(currentKey))
        {
            catalogVersion = _snapshot.Version;
            return _snapshot.Entries;
        }

        var entriesById = new Dictionary<string, AchievementCatalogEntry>(StringComparer.OrdinalIgnoreCase);

        AddEntries(achievements, isCustom: false, entriesById);
        AddEntries(customAchievements, isCustom: true, entriesById);

        var entries = entriesById.Count == 0
            ? Array.Empty<AchievementCatalogEntry>()
            : entriesById.Values
                .OrderBy(static e => e.Index)
                .ThenBy(static e => e.AchievementId, StringComparer.OrdinalIgnoreCase)
                .ToArray();

        var version = ComputeVersion(localeCode, entries);
        _snapshot = new SptAchievementCatalogSnapshot(version, entries, entriesById);
        _cachedSourceKey = currentKey;
        _hasSnapshot = true;
        _invalidated = false;
        catalogVersion = _snapshot.Version;
        return _snapshot.Entries;
    }

    private void AddEntries(
        IEnumerable<Achievement>? source,
        bool isCustom,
        IDictionary<string, AchievementCatalogEntry> targetById)
    {
        if (source is null)
        {
            return;
        }

        foreach (var achievement in source)
        {
            if (achievement is null)
            {
                continue;
            }

            var achievementId = achievement.Id.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(achievementId))
            {
                continue;
            }

            var entry = ParseAchievement(achievement, achievementId, isCustom);
            targetById[achievementId] = entry;
        }
    }

    private AchievementCatalogEntry ParseAchievement(Achievement achievement, string achievementId, bool isCustom)
    {
        var name = _displayNames.AchievementNameOrId(achievementId);
        var description = _displayNames.AchievementDescriptionOrEmpty(achievementId);
        var rarity = string.IsNullOrWhiteSpace(achievement.Rarity) ? "Common" : achievement.Rarity.Trim();
        var side = string.IsNullOrWhiteSpace(achievement.Side) ? "All" : achievement.Side.Trim();
        var rawImageUrl = string.IsNullOrWhiteSpace(achievement.ImageUrl) ? null : achievement.ImageUrl.Trim();
        var conditions = ParseConditions(achievement.Conditions);
        var rewards = ParseRewards(achievement.Rewards);

        return new AchievementCatalogEntry(
            AchievementId: achievementId,
            Name: name,
            Description: description,
            Rarity: rarity,
            Side: side,
            Hidden: achievement.Hidden,
            IsCustom: isCustom,
            Index: achievement.Index,
            RawImageUrl: rawImageUrl,
            ShowConditions: achievement.ShowConditions,
            ShowProgress: achievement.ShowProgress == true,
            ProgressBarEnabled: achievement.ProgressBarEnabled,
            Conditions: conditions,
            Rewards: rewards);
    }

    private IReadOnlyList<AchievementCatalogConditionEntry> ParseConditions(AchievementQuestConditionTypes? conditions)
    {
        var finishConditions = conditions?.AvailableForFinish;
        if (finishConditions is null || finishConditions.Count == 0)
        {
            return Array.Empty<AchievementCatalogConditionEntry>();
        }

        var conditionsJson = _jsonUtil.Serialize(finishConditions) ?? "[]";
        using var doc = JsonDocument.Parse(conditionsJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<AchievementCatalogConditionEntry>();
        }

        var parsed = new List<AchievementCatalogConditionEntry>(doc.RootElement.GetArrayLength());
        foreach (var node in doc.RootElement.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var conditionId = (TaskIndexJsonElementReader.TryGetStringIgnoreCase(node, "id")
                ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(node, "_id"))?.Trim();
            var conditionType = TaskIndexJsonElementReader.TryGetStringIgnoreCase(node, "conditionType")?.Trim();
            if (string.IsNullOrWhiteSpace(conditionType))
            {
                conditionType = "Unknown";
            }

            if (string.IsNullOrWhiteSpace(conditionId))
            {
                if (!conditionType.Equals("Block", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                conditionId = $"block-{parsed.Count.ToString(CultureInfo.InvariantCulture)}";
            }

            var rawValue = TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(node, "value");
            var target = rawValue.HasValue
                && !double.IsNaN(rawValue.Value)
                && !double.IsInfinity(rawValue.Value)
                && rawValue.Value > 0d
                ? rawValue.Value
                : 1d;

            var innerConditions = ReadInnerCounterConditions(node);
            var (mapId, mapName) = ResolveConditionMap(node, conditionType, innerConditions);
            var text = ResolveConditionText(conditionId, conditionType, target, mapName, innerConditions);

            parsed.Add(new AchievementCatalogConditionEntry(
                ConditionId: conditionId,
                ConditionType: conditionType,
                Text: text,
                Target: target,
                MapId: mapId,
                MapName: mapName,
                LiveCondition: ConditionFlattener.ReadLiveCondition(node, conditionType)));
        }

        return parsed;
    }

    private IReadOnlyList<TaskRewardDto> ParseRewards(IEnumerable<Reward>? rewards)
    {
        if (rewards is null)
        {
            return Array.Empty<TaskRewardDto>();
        }

        var rewardsJson = _jsonUtil.Serialize(rewards) ?? "[]";
        using var doc = JsonDocument.Parse(rewardsJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<TaskRewardDto>();
        }

        return _rewardExtractor.ExtractRewardArray(doc.RootElement);
    }

    private static IReadOnlyList<JsonElement> ReadInnerCounterConditions(JsonElement node)
    {
        if (!TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(node, "counter", out var counter)
            || counter.ValueKind != JsonValueKind.Object
            || !TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(counter, "conditions", out var innerArr)
            || innerArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<JsonElement>();
        }

        var list = new List<JsonElement>(innerArr.GetArrayLength());
        foreach (var child in innerArr.EnumerateArray())
        {
            if (child.ValueKind == JsonValueKind.Object)
            {
                list.Add(child);
            }
        }

        return list;
    }

    private (string? MapId, string? MapName) ResolveConditionMap(
        JsonElement outerCondition,
        string conditionType,
        IReadOnlyList<JsonElement> innerConditions)
    {
        foreach (var inner in innerConditions)
        {
            var innerType = TaskIndexJsonElementReader.TryGetStringIgnoreCase(inner, "conditionType");
            if (!string.Equals(innerType, "Location", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(inner, "target", out var targetElement))
            {
                var resolved = ResolveLocationTarget(targetElement);
                if (resolved.MapId is not null)
                {
                    return resolved;
                }
            }
        }

        if (string.Equals(conditionType, "Location", StringComparison.OrdinalIgnoreCase)
            && TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(outerCondition, "target", out var outerTarget))
        {
            return ResolveLocationTarget(outerTarget);
        }

        return (null, null);
    }

    private (string? MapId, string? MapName) ResolveLocationTarget(JsonElement targetElement)
    {
        var tokens = ReadStringOrArrayTokens(targetElement);
        if (tokens.Count == 0)
        {
            return (null, null);
        }

        var normalizedMapIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in tokens)
        {
            if (string.Equals(token, "any", StringComparison.OrdinalIgnoreCase)
                || string.Equals(token, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase))
            {
                return (null, null);
            }

            if (SptLocationMapSignalCatalog.NonPlayableLocationIds.Contains(token)
                || string.Equals(token, "various", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var canonical = MapIdentityRegistry.TryResolveCanonicalId(token);
            var normalized = RaidBoardUiMetadataHelper.NormalizeMapBucketId(canonical ?? token);
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                normalizedMapIds.Add(normalized);
            }
        }

        if (normalizedMapIds.Count != 1)
        {
            return (null, null);
        }

        var mapId = normalizedMapIds.First();
        var mapName = _mapLocale.GetDisplayName(mapId);
        return (mapId, string.IsNullOrWhiteSpace(mapName) ? mapId : mapName);
    }

    private string ResolveConditionText(
        string conditionId,
        string conditionType,
        double target,
        string? mapName,
        IReadOnlyList<JsonElement> innerConditions)
    {
        foreach (var suffix in ConditionLocaleSuffixes)
        {
            var key = string.IsNullOrWhiteSpace(suffix) ? conditionId : $"{conditionId} {suffix}";
            if (_displayNames.TryGetGlobalLocaleValue(key, out var localized) && !string.IsNullOrWhiteSpace(localized))
            {
                return localized.Trim();
            }
        }

        if (innerConditions.Count > 0)
        {
            var fallback = BuildCounterFallbackText(innerConditions, target, mapName);
            if (!string.IsNullOrWhiteSpace(fallback))
            {
                return fallback;
            }
        }

        return !string.IsNullOrWhiteSpace(conditionType) ? conditionType : conditionId;
    }

    private string? BuildCounterFallbackText(
        IReadOnlyList<JsonElement> innerConditions,
        double target,
        string? mapName)
    {
        JsonElement? kills = null;
        JsonElement? exitStatus = null;
        JsonElement? exitName = null;
        JsonElement? visitPlace = null;
        string? firstOtherType = null;
        var statusQualifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var inner in innerConditions)
        {
            var type = TaskIndexJsonElementReader.TryGetStringIgnoreCase(inner, "conditionType")?.Trim();
            if (string.IsNullOrWhiteSpace(type))
            {
                continue;
            }

            if (type.Equals("Kills", StringComparison.OrdinalIgnoreCase) && kills is null)
            {
                kills = inner;
            }
            else if (type.Equals("ExitStatus", StringComparison.OrdinalIgnoreCase) && exitStatus is null)
            {
                exitStatus = inner;
            }
            else if (type.Equals("ExitName", StringComparison.OrdinalIgnoreCase) && exitName is null)
            {
                exitName = inner;
            }
            else if (type.Equals("VisitPlace", StringComparison.OrdinalIgnoreCase) && visitPlace is null)
            {
                visitPlace = inner;
            }
            else if (!type.Equals("Location", StringComparison.OrdinalIgnoreCase))
            {
                firstOtherType ??= type;
                CollectStatusQualifiers(inner, type, statusQualifiers);
            }
        }

        var countText = target.ToString(target % 1d == 0d ? "0" : "0.##", CultureInfo.InvariantCulture);

        if (kills is { } killCond)
        {
            var killTarget = FormatKillTarget(killCond);
            var targetText = target > 1d ? $"{countText} {killTarget}" : killTarget;
            var baseText = target <= 1d && killTarget == "targets"
                ? FormatAchievementPhrase("achievement.eliminateTargets", "Eliminate targets")
                : FormatAchievementPhrase("achievement.eliminateTargetNamed", "Eliminate {0}", targetText);
            if (statusQualifiers.Remove("flash"))
            {
                baseText = FormatAchievementPhrase("achievement.whileFlashed", "{0} while affected by flashbang", baseText);
            }

            if (statusQualifiers.Count > 0)
            {
                baseText = $"{baseText} while affected by {string.Join(", ", statusQualifiers)}";
            }

            return string.IsNullOrWhiteSpace(mapName) ? baseText : $"{baseText} on {mapName}";
        }

        if (exitStatus is not null || exitName is not null)
        {
            var statuses = exitStatus is { } exitStatusCond
                && TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(exitStatusCond, "status", out var statusEl)
                ? ReadStringOrArrayTokens(statusEl)
                : Array.Empty<string>();
            var exfilName = exitName is { } exitNameCond
                ? TaskIndexJsonElementReader.TryGetStringIgnoreCase(exitNameCond, "exitName")?.Trim()
                : null;

            string action;
            if (statuses.Any(static s => s.Equals("Transit", StringComparison.OrdinalIgnoreCase)))
            {
                action = string.IsNullOrWhiteSpace(mapName) ? "Transit" : $"Transit from {mapName}";
            }
            else if (statuses.Any(static s => s.Equals("Killed", StringComparison.OrdinalIgnoreCase)))
            {
                action = string.IsNullOrWhiteSpace(mapName) ? "Die in raid" : $"Die in raid on {mapName}";
            }
            else if (statuses.Any(static s => s.Equals("Survived", StringComparison.OrdinalIgnoreCase)))
            {
                action = "Survive and extract";
                if (!string.IsNullOrWhiteSpace(exfilName))
                {
                    action = $"{action} via {exfilName}";
                }

                if (!string.IsNullOrWhiteSpace(mapName))
                {
                    action = $"{action} on {mapName}";
                }
            }
            else if (statuses.Count > 0)
            {
                action = $"Extract ({string.Join("/", statuses)})";
                if (!string.IsNullOrWhiteSpace(exfilName))
                {
                    action = $"{action} via {exfilName}";
                }

                if (!string.IsNullOrWhiteSpace(mapName))
                {
                    action = $"{action} on {mapName}";
                }
            }
            else if (!string.IsNullOrWhiteSpace(exfilName))
            {
                action = string.IsNullOrWhiteSpace(mapName)
                    ? $"Extract via {exfilName}"
                    : $"Extract via {exfilName} on {mapName}";
            }
            else
            {
                action = string.IsNullOrWhiteSpace(mapName) ? "Extract from raid" : $"Extract on {mapName}";
            }

            return target > 1d ? $"{action} ({countText}x)" : action;
        }

        if (visitPlace is { } visitCond)
        {
            var zoneTarget = TaskIndexJsonElementReader.TryGetStringIgnoreCase(visitCond, "target")?.Trim();
            var label = !string.IsNullOrWhiteSpace(zoneTarget)
                && _displayNames.TryGetGlobalLocaleValue(zoneTarget, out var localizedZone)
                && !string.IsNullOrWhiteSpace(localizedZone)
                ? localizedZone.Trim()
                : zoneTarget;
            var baseText = string.IsNullOrWhiteSpace(label) ? "Visit location" : $"Visit {label}";
            return string.IsNullOrWhiteSpace(mapName) ? baseText : $"{baseText} on {mapName}";
        }

        if (!string.IsNullOrWhiteSpace(mapName))
        {
            return !string.IsNullOrWhiteSpace(firstOtherType)
                ? $"{firstOtherType} on {mapName}"
                : mapName;
        }

        return firstOtherType;
    }

    private string FormatAchievementPhrase(string key, string fallback, params object?[] args)
    {
        var template = ServerPhraseCatalog.Get(_displayNames.ActiveLocaleCode, key);
        return string.Format(CultureInfo.InvariantCulture, template == key ? fallback : template, args);
    }

    private static void CollectStatusQualifiers(JsonElement condition, string type, HashSet<string> qualifiers)
    {
        if (IsFlashQualifier(type))
        {
            qualifiers.Add("flash");
            return;
        }

        if (type.ToLowerInvariant() is "healtheffect" or "healtheffects" or "playerhealtheffect"
            or "healthbuff" or "status" or "statuseffect" or "playerstatus")
        {
            ReadStatusQualifiers(condition, qualifiers);
        }
    }

    private static void ReadStatusQualifiers(JsonElement element, HashSet<string> qualifiers)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String when element.GetString()?.Trim() is { Length: > 0 } value:
                qualifiers.Add(IsFlashQualifier(value) ? "flash" : value);
                break;
            case JsonValueKind.Array:
                foreach (var child in element.EnumerateArray())
                {
                    ReadStatusQualifiers(child, qualifiers);
                }

                break;
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Name.ToLowerInvariant() is "effect" or "effects" or "effectname"
                        or "status" or "statuses" or "target" or "bodypartswitheffects")
                    {
                        ReadStatusQualifiers(property.Value, qualifiers);
                    }
                }

                break;
        }
    }

    private static bool IsFlashQualifier(string value)
        => value.ToLowerInvariant() is "flash" or "flashed" or "flashbang" or "flasheffect" or "flashbangeffect"
            or "blind" or "blinded" or "blindness";

    private static string FormatKillTarget(JsonElement killCond)
    {
        if (TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(killCond, "savageRole", out var roleEl))
        {
            var roles = ReadStringOrArrayTokens(roleEl);
            if (roles.Count > 0)
            {
                var formatted = roles
                    .Select(FormatBotRole)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (formatted.Length > 0)
                {
                    return string.Join(", ", formatted);
                }
            }
        }

        var target = TaskIndexJsonElementReader.TryGetStringIgnoreCase(killCond, "target")?.Trim() ?? string.Empty;
        return target switch
        {
            "Savage" => "Scavs",
            "Pmc" or "AnyPmc" => "PMCs",
            "Usec" => "USEC PMCs",
            "Bear" => "BEAR PMCs",
            "Any" or "" => "targets",
            _ => target,
        };
    }

    private static string FormatBotRole(string role)
        => role.Trim() switch
        {
            "shooterBTR" => "BTR",
            "sectantPriest" => "Cultist Priest",
            "sectantWarrior" => "Cultist Warrior",
            var other => TaskIndexBuilder.FormatBotRoleLabel(other),
        };

    private static IReadOnlyList<string> ReadStringOrArrayTokens(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var value = element.GetString()?.Trim();
            return string.IsNullOrWhiteSpace(value) ? Array.Empty<string>() : [value];
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            var list = new List<string>(element.GetArrayLength());
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var value = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        list.Add(value);
                    }
                }
            }

            return list;
        }

        return Array.Empty<string>();
    }

    private static string ComputeVersion(string localeCode, IReadOnlyList<AchievementCatalogEntry> entries)
    {
        var canonical = new StringBuilder(entries.Count * 160 + 64);
        canonical.Append("L|").Append(localeCode ?? string.Empty).Append('\u001e');

        foreach (var entry in entries)
        {
            canonical
                .Append(entry.AchievementId).Append('\u001f')
                .Append(entry.Name).Append('\u001f')
                .Append(entry.Description).Append('\u001f')
                .Append(entry.Rarity).Append('\u001f')
                .Append(entry.Side).Append('\u001f')
                .Append(entry.Hidden ? '1' : '0').Append('\u001f')
                .Append(entry.IsCustom ? '1' : '0').Append('\u001f')
                .Append(entry.Index.ToString(CultureInfo.InvariantCulture)).Append('\u001f')
                .Append(entry.RawImageUrl ?? string.Empty).Append('\u001f')
                .Append(entry.ShowConditions ? '1' : '0').Append('\u001f')
                .Append(entry.ShowProgress ? '1' : '0').Append('\u001f')
                .Append(entry.ProgressBarEnabled ? '1' : '0').Append('\u001f');

            foreach (var cond in entry.Conditions)
            {
                canonical
                    .Append(cond.ConditionId).Append(':')
                    .Append(cond.ConditionType).Append(':')
                    .Append(cond.Text).Append(':')
                    .Append(cond.Target.ToString("R", CultureInfo.InvariantCulture)).Append(':')
                    .Append(cond.MapId ?? string.Empty).Append(':')
                    .Append(cond.MapName ?? string.Empty).Append(':')
                    .Append(cond.LiveCondition?.TargetId).Append(':')
                    .Append(cond.LiveCondition?.Value?.ToString("R", CultureInfo.InvariantCulture)).Append(':')
                    .Append(cond.LiveCondition?.CompareMethod).Append(':')
                    .Append(string.Join(',', cond.LiveCondition?.TaskStatuses ?? [])).Append(';');
            }

            canonical.Append('\u001f');

            foreach (var reward in entry.Rewards)
            {
                canonical
                    .Append(reward.Type).Append(':')
                    .Append(reward.Label ?? string.Empty).Append(':')
                    .Append(reward.Amount?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append(':')
                    .Append(reward.SourceItemTpl ?? string.Empty).Append(':')
                    .Append(reward.TargetTraderId ?? string.Empty).Append(':')
                    .Append(reward.TargetTaskId).Append(':')
                    .Append(reward.StandingValue?.ToString("R", CultureInfo.InvariantCulture)).Append(':')
                    .Append(reward.FindInRaid).Append(';');
            }

            canonical.Append('\u001e');
        }

        return Sha256Hex.Compute(canonical.ToString());
    }

    private readonly struct AchievementSourceKey
    {
        private readonly string _localeCode;
        private readonly object? _achievementsRef;
        private readonly int _achievementsCount;
        private readonly object? _customAchievementsRef;
        private readonly int _customAchievementsCount;

        public AchievementSourceKey(
            string localeCode,
            object? achievementsRef,
            int achievementsCount,
            object? customAchievementsRef,
            int customAchievementsCount)
        {
            _localeCode = localeCode;
            _achievementsRef = achievementsRef;
            _achievementsCount = achievementsCount;
            _customAchievementsRef = customAchievementsRef;
            _customAchievementsCount = customAchievementsCount;
        }

        public bool Matches(in AchievementSourceKey other)
            => string.Equals(_localeCode, other._localeCode, StringComparison.OrdinalIgnoreCase)
                && ReferenceEquals(_achievementsRef, other._achievementsRef)
                && _achievementsCount == other._achievementsCount
                && ReferenceEquals(_customAchievementsRef, other._customAchievementsRef)
                && _customAchievementsCount == other._customAchievementsCount;
    }
}

public sealed record AchievementCatalogEntry(
    string AchievementId,
    string Name,
    string Description,
    string Rarity,
    string Side,
    bool Hidden,
    bool IsCustom,
    int Index,
    string? RawImageUrl,
    bool ShowConditions,
    bool ShowProgress,
    bool ProgressBarEnabled,
    IReadOnlyList<AchievementCatalogConditionEntry> Conditions,
    IReadOnlyList<TaskRewardDto> Rewards);

public sealed record AchievementCatalogConditionEntry(
    string ConditionId,
    string ConditionType,
    string Text,
    double Target,
    string? MapId,
    string? MapName,
    TaskLiveConditionDto? LiveCondition = null);

internal sealed record SptAchievementCatalogSnapshot(
    string Version,
    IReadOnlyList<AchievementCatalogEntry> Entries,
    IReadOnlyDictionary<string, AchievementCatalogEntry> EntriesById)
{
    internal FrozenSet<string> RelevantConditionIds { get; } = Entries
        .SelectMany(static entry => entry.Conditions)
        .Select(static condition => condition.ConditionId)
        .Where(static id => !string.IsNullOrWhiteSpace(id))
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static SptAchievementCatalogSnapshot Empty { get; } = new(
        string.Empty,
        Array.Empty<AchievementCatalogEntry>(),
        new Dictionary<string, AchievementCatalogEntry>(StringComparer.OrdinalIgnoreCase));
}
