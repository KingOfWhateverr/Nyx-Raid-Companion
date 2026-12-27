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
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Achievements;

// Build the localized achievement catalog from SPT templates. Some vanilla achievements
// use custom server triggers, so the trigger source alone cannot identify modded entries.
[Injectable(InjectionType.Singleton)]
public sealed class SptAchievementCatalog
{
    // BSG achievements SPT ships in customAchievements.json to implement server-side triggers.
    private static readonly FrozenSet<string> VanillaCustomTriggerIds = new[]
    {
        "6512f16bde333c33d5127cbc", "6513f28cb49e3253755f47f3", "651413e9c31fcb0e163577c9",
        "6514174fb1c08b0feb216d73", "651417d6ec10ff011f17cc31", "6514184ec31fcb0e163577d2",
        "65141ab70dc723592b0f9482", "65141c30ec10ff011f17cc3b", "65141c80ec10ff011f17cc3e",
        "65141e37cf2f1c285e606361", "65141eb5c31fcb0e163577dd", "6527ee4a647c29201011defe",
        "6634c8886e083a141f4aa3f4", "6634ca69ee506a5c3e61be56", "6634cae870af846d2868dada",
        "676091c0f457869a94017a23", "676094451fec2f7426093be6", "67fce0c2f18dc20eae02240b",
        "6842c25bd02bc07d70054019", "6842c27a38482d35ac0bd847", "68d3fe84757f8967ec09099b",
        "68d3ff840531ed76e808866c", "691212088e10a4e1fb0f48c4", "691213563d597b2ef80a21cf",
        "69121515e329984a340f00b4", "6912153f761a11e52408fbd2", "6912156f3d597b2ef80a2209",
        "6912159adf87c6a94a0b9f34", "691216216cd39d8e1d09173b", "6912163e680e04c5da057e5b",
        "6912168c52ddd29bf002d37a",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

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

            var isPrestige = achievementId.ToLowerInvariant() is
                "676091c0f457869a94017a23" or "676094451fec2f7426093be6" // Prestige 1 and 2
                or "6842c25bd02bc07d70054019" or "6842c27a38482d35ac0bd847" // Prestige 3 and 4
                or "68d3fe84757f8967ec09099b" or "68d3ff840531ed76e808866c"; // Prestige 5 and 6
            var entry = ParseAchievement(
                achievement,
                achievementId,
                isCustom && (!targetById.TryGetValue(achievementId, out var existing) || existing.IsCustom) && !isPrestige
                    && !VanillaCustomTriggerIds.Contains(achievementId),
                isPrestige);
            targetById[achievementId] = entry;
        }
    }

    private AchievementCatalogEntry ParseAchievement(Achievement achievement, string achievementId, bool isCustom, bool isPrestige)
    {
        var name = _displayNames.AchievementNameOrId(achievementId);
        var description = _displayNames.AchievementDescriptionOrEmpty(achievementId);
        var rarity = string.IsNullOrWhiteSpace(achievement.Rarity) ? "Common" : achievement.Rarity.Trim();
        var side = string.IsNullOrWhiteSpace(achievement.Side) ? "All" : achievement.Side.Trim();
        var rawImageUrl = string.IsNullOrWhiteSpace(achievement.ImageUrl) ? null : achievement.ImageUrl.Trim();
        var archivedId = achievementId.ToLowerInvariant() is
            "660fe21454670811e304c045" or "66742c003a67b164a300fcbf" // Maslenitsa and Key to Salvation
            or "6634c8886e083a141f4aa3f4" or "6634ca69ee506a5c3e61be56" or "6634cae870af846d2868dada" // The Tarkov Mystery 2024
            or "668bf47c781d446fdc083711" or "66e2a7e5919bad697104f4b3" // Arms Race and Mortar Strike
            or "675998a894008342eb04e47f" // Khorovod
            or "670febed5ee0fc738a0965a4" or "670feb95a4e71050310cc14b" // Halloween 2024
            or "67a0e57b972c11a3f50773b2" or "67a0e57117e34930e50075f3" // Labyrinth 2025
            or "693a83434cb1cf587c0a63f9" or "6984ab58ee0ae2c0d5075f33" // Kolotun and Duck Hunt
            or "69de1be5d378f8aef8008409" or "69de1c2be33584b09a098e93" // Casus Belli
            or "6a04f93d7a6a2b325906bb5c" or "6a399cb92c8999ddbd01268b" // Full Speed Ahead and Wild Wild Woods
            or "6a4fbdaf39f54f9c000f1575"; // Blackout
        var conditions = ParseConditions(achievement.Conditions, isPrestige, archivedId, out var isArchivedEvent);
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
            ShowProgress: achievement.ShowProgress,
            ProgressBarEnabled: achievement.ProgressBarEnabled && !isPrestige && !isArchivedEvent,
            Conditions: conditions,
            Rewards: rewards)
        {
            IsArchivedEvent = isArchivedEvent,
        };
    }

    private IReadOnlyList<AchievementCatalogConditionEntry> ParseConditions(
        AchievementQuestConditionTypes? conditions,
        bool isPrestige, bool archivedId,
        out bool isArchivedEvent)
    {
        isArchivedEvent = false;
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

            if ((isPrestige || archivedId) && conditionType.Equals("Block", StringComparison.OrdinalIgnoreCase))
            {
                isArchivedEvent |= archivedId;
                continue;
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
            var hasImpossibleBtrDistance = HasImpossibleDistance(node) || innerConditions.Any(HasImpossibleDistance);
            if ((archivedId || target >= 10_000 || hasImpossibleBtrDistance) && (IsBtrKill(node) || innerConditions.Any(IsBtrKill)))
            {
                isArchivedEvent |= archivedId || hasImpossibleBtrDistance;
                continue;
            }

            var (mapId, mapName) = ResolveConditionMap(node, conditionType, innerConditions);
            var text = ResolveConditionText(conditionId, conditionType, target, mapName, node, innerConditions);
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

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

    private static bool IsBtrKill(JsonElement condition)
        => string.Equals(TaskIndexJsonElementReader.TryGetStringIgnoreCase(condition, "conditionType"), "Kills", StringComparison.OrdinalIgnoreCase)
            && (HasBtrToken(condition, "savageRole") || HasBtrToken(condition, "target"));

    private static bool HasImpossibleDistance(JsonElement condition)
        => TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(condition, "distance", out var distance)
            && distance.ValueKind == JsonValueKind.Object
            && TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(distance, "value") is >= 10_000;

    private static bool HasBtrToken(JsonElement condition, string property)
        => TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(condition, property, out var value)
            && ReadStringOrArrayTokens(value).Contains("shooterBTR", StringComparer.OrdinalIgnoreCase);

    private const string HideoutCustomizationRootId = "67373ef90eca6e03ab0d538c";

    private static readonly FrozenSet<string> KnownHideoutCustomizationCategoryIds = new[]
    {
        HideoutCustomizationRootId,
        "67373f170eca6e03ab0d5391", // Floor
        "675ff48ce8d2356707079617", // MannequinPose
        "67373f4b5a5ee73f2a081bb3", // PosterSlot
        "67373f286cadad262309e862", // Light
        "673b3f595bf6b605c90fcdc2", // Ceiling
        "67373f330eca6e03ab0d5394", // ShootingRangeMark
        "67373f520eca6e03ab0d5397", // ItemSlot
        "67373f1e5a5ee73f2a081baf", // Wall
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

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

        var hideoutCustomizationLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawReward in doc.RootElement.EnumerateArray())
        {
            if (rawReward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var rawType = TaskIndexJsonElementReader.TryGetStringIgnoreCase(rawReward, "type");
            if (!string.Equals(rawType, "CustomizationDirect", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var targetId = (TaskIndexJsonElementReader.TryGetStringIgnoreCase(rawReward, "target")
                ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(rawReward, "id")
                ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(rawReward, "customizationId"))?.Trim();
            if (!string.IsNullOrWhiteSpace(targetId) && IsHideoutCustomizationTarget(targetId))
            {
                var resolved = _displayNames.CustomizationNameOrId(targetId);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    hideoutCustomizationLabels.Add(resolved.Trim());
                }
            }
        }

        var customizationLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parsed = new List<TaskRewardDto>();
        foreach (var reward in _rewardExtractor.ExtractRewardArray(doc.RootElement))
        {
            if (reward.Type is "CustomizationOffer" or "CustomizationDirect")
            {
                var label = CleanClothingRewardLabel(reward.Label);
                var isHideoutCustomization = reward.Type == "CustomizationDirect"
                    && !string.IsNullOrWhiteSpace(label)
                    && hideoutCustomizationLabels.Contains(label.Trim());
                var type = isHideoutCustomization ? "CustomizationDirect" : "CustomizationUnlock";

                if (!string.IsNullOrWhiteSpace(label) && !customizationLabels.Add(label))
                {
                    continue;
                }

                parsed.Add(reward with { Type = type, Label = label });
                continue;
            }

            parsed.Add(reward);
        }

        return parsed;
    }

    private bool IsHideoutCustomizationTarget(string targetId)
    {
        if (KnownHideoutCustomizationCategoryIds.Contains(targetId))
        {
            return true;
        }

        var customizations = _templates.Customization;
        if (customizations is null || customizations.Count == 0)
        {
            return false;
        }

        var current = targetId.Trim();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var depth = 0; depth < 8; depth++)
        {
            if (string.IsNullOrWhiteSpace(current)
                || !MongoId.IsValidMongoId(current)
                || !visited.Add(current))
            {
                break;
            }

            if (KnownHideoutCustomizationCategoryIds.Contains(current))
            {
                return true;
            }

            if (!customizations.TryGetValue(new MongoId(current), out var item) || item is null)
            {
                break;
            }

            var parent = item.Parent.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(parent))
            {
                break;
            }

            if (KnownHideoutCustomizationCategoryIds.Contains(parent))
            {
                return true;
            }

            current = parent;
        }

        return false;
    }

    private string? CleanClothingRewardLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return label;
        }

        var template = ServerPhraseCatalog.Get(_displayNames.ActiveLocaleCode, "reward.customization_named");
        var placeholder = template.IndexOf("{0}", StringComparison.Ordinal);
        if (placeholder >= 0)
        {
            var prefix = template[..placeholder];
            var suffix = template[(placeholder + 3)..];
            if (label.Length >= prefix.Length + suffix.Length
                && label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && label.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                label = label[prefix.Length..(label.Length - suffix.Length)].Trim();
            }
        }

        foreach (var prefix in new[] { "CustomizationOffer:", "Hideout Customization:" })
        {
            if (label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                label = label[prefix.Length..].Trim();
            }
        }

        return label;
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

            var resolvedMapId = MapIdentityRegistry.TryResolveCanonicalId(token);
            var normalized = RaidBoardUiMetadataHelper.NormalizeMapBucketId(resolvedMapId ?? token);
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
        JsonElement outerCondition,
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
            if (fallback is not null)
            {
                return fallback;
            }
        }

        if (conditionType.Equals("VisitPlace", StringComparison.OrdinalIgnoreCase))
        {
            return BuildVisitFallbackText(outerCondition, mapName);
        }

        if (conditionType.Equals("LeagueRank", StringComparison.OrdinalIgnoreCase))
        {
            return BuildLeagueRankFallbackText(target);
        }

        if (conditionType.Equals("SelectModifiers", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return !string.IsNullOrWhiteSpace(conditionType) ? conditionType : string.Empty;
    }

    private string BuildLeagueRankFallbackText(double target)
    {
        var rankIndex = (int)Math.Round(target) - 1;
        var ranks = _templates.LeagueRanks;
        if (ranks is not null && rankIndex >= 0 && rankIndex < ranks.Count)
        {
            var rawName = ranks[rankIndex]?.Name?.Trim();
            if (!string.IsNullOrWhiteSpace(rawName)
                && (_displayNames.TryGetGlobalLocaleValue($"{rawName} name", out var localized)
                    || _displayNames.TryGetGlobalLocaleValue(rawName, out localized))
                && !string.IsNullOrWhiteSpace(localized))
            {
                return $"Reach League rank {localized.Trim()}";
            }
        }

        var countText = target.ToString(target % 1d == 0d ? "0" : "0.##", CultureInfo.InvariantCulture);
        return $"Reach League rank {countText}";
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
                CollectStatusQualifiers(inner, type, statusQualifiers);
            }
        }

        var countText = target.ToString(target % 1d == 0d ? "0" : "0.##", CultureInfo.InvariantCulture);

        if (kills is { } killCond)
        {
            var (killTarget, isGenericTarget) = FormatKillTarget(killCond);
            var targetText = target > 1d ? $"{countText} {killTarget}" : killTarget;
            var baseText = target <= 1d && isGenericTarget
                ? FormatAchievementPhrase("achievement.eliminateTargets", "Eliminate targets")
                : FormatAchievementPhrase("achievement.eliminateTargetNamed", "Eliminate {0}", targetText);
            if (statusQualifiers.Remove("flash"))
            {
                baseText = FormatAchievementPhrase("achievement.whileFlashed", "{0} while affected by flashbang", baseText);
            }

            if (statusQualifiers.Count > 0)
            {
                baseText = FormatAchievementPhrase(
                    "achievement.while_affected_by",
                    "{0} while affected by {1}",
                    baseText,
                    string.Join(", ", statusQualifiers));
            }

            return string.IsNullOrWhiteSpace(mapName)
                ? baseText
                : FormatAchievementPhrase("achievement.on_map", "{0} on {1}", baseText, mapName);
        }

        if (exitStatus is not null || exitName is not null)
        {
            var statuses = exitStatus is { } exitStatusCond
                && TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(exitStatusCond, "status", out var statusEl)
                ? ReadStringOrArrayTokens(statusEl)
                : Array.Empty<string>();
            var rawExfilName = exitName is { } exitNameCond
                ? TaskIndexJsonElementReader.TryGetStringIgnoreCase(exitNameCond, "exitName")
                : null;
            var exfilName = _displayNames.TryResolveExitDisplayName(rawExfilName);

            string action;
            if (statuses.Any(static s => s.Equals("Transit", StringComparison.OrdinalIgnoreCase)))
            {
                action = string.IsNullOrWhiteSpace(mapName)
                    ? FormatAchievementPhrase("achievement.transit", "Transit")
                    : FormatAchievementPhrase("achievement.transit_from", "Transit from {0}", mapName);
            }
            else if (statuses.Any(static s => s.Equals("Killed", StringComparison.OrdinalIgnoreCase)))
            {
                action = string.IsNullOrWhiteSpace(mapName)
                    ? FormatAchievementPhrase("achievement.die_in_raid", "Die in raid")
                    : FormatAchievementPhrase("achievement.die_in_raid_on", "Die in raid on {0}", mapName);
            }
            else if (statuses.Any(static s => s.Equals("Survived", StringComparison.OrdinalIgnoreCase)))
            {
                action = FormatAchievementPhrase("achievement.survive_and_extract", "Survive and extract");
                if (!string.IsNullOrWhiteSpace(exfilName))
                {
                    action = FormatAchievementPhrase("achievement.via_exit", "{0} via {1}", action, exfilName);
                }

                if (!string.IsNullOrWhiteSpace(mapName))
                {
                    action = FormatAchievementPhrase("achievement.on_map", "{0} on {1}", action, mapName);
                }
            }
            else if (statuses.Count > 0)
            {
                action = FormatAchievementPhrase("achievement.extract_status", "Extract ({0})", string.Join("/", statuses));
                if (!string.IsNullOrWhiteSpace(exfilName))
                {
                    action = FormatAchievementPhrase("achievement.via_exit", "{0} via {1}", action, exfilName);
                }

                if (!string.IsNullOrWhiteSpace(mapName))
                {
                    action = FormatAchievementPhrase("achievement.on_map", "{0} on {1}", action, mapName);
                }
            }
            else if (!string.IsNullOrWhiteSpace(exfilName))
            {
                action = string.IsNullOrWhiteSpace(mapName)
                    ? FormatAchievementPhrase("achievement.extract_via", "Extract via {0}", exfilName)
                    : FormatAchievementPhrase("achievement.extract_via_on", "Extract via {0} on {1}", exfilName, mapName);
            }
            else
            {
                action = string.IsNullOrWhiteSpace(mapName)
                    ? FormatAchievementPhrase("achievement.extract_from_raid", "Extract from raid")
                    : FormatAchievementPhrase("achievement.extract_on", "Extract on {0}", mapName);
            }

            return target > 1d
                ? FormatAchievementPhrase("achievement.count_times", "{0} ({1}x)", action, countText)
                : action;
        }

        if (visitPlace is { } visitCond)
        {
            return BuildVisitFallbackText(visitCond, mapName);
        }

        return string.Empty;
    }

    private string BuildVisitFallbackText(JsonElement visitCondition, string? mapName)
    {
        var zones = TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(visitCondition, "target", out var target)
            ? ReadStringOrArrayTokens(target)
            : Array.Empty<string>();
        var labels = new List<string>(zones.Count);
        foreach (var zone in zones)
        {
            if (_displayNames.TryGetGlobalLocaleValue(zone, out var localizedZone)
                && !string.IsNullOrWhiteSpace(localizedZone)
                && !string.Equals(zone, localizedZone.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                labels.Add(localizedZone.Trim());
            }
            else if (!zone.Contains('_') || zone.Any(char.IsWhiteSpace))
            {
                labels.Add(zone);
            }
        }

        if (zones.Count > 0 && labels.Count == 0)
        {
            return string.Empty;
        }

        var text = labels.Count == 0
            ? FormatAchievementPhrase("achievement.visit_location", "Visit location")
            : FormatAchievementPhrase("achievement.visit_named", "Visit {0}", string.Join(", ", labels));
        return string.IsNullOrWhiteSpace(mapName)
            ? text
            : FormatAchievementPhrase("achievement.on_map", "{0} on {1}", text, mapName);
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
                qualifiers.Add(FormatStatusQualifier(value));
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

    private static string FormatStatusQualifier(string value)
    {
        if (IsFlashQualifier(value))
        {
            return "flash";
        }

        if (value.Equals("Buffs_drink_vodka", StringComparison.OrdinalIgnoreCase))
        {
            return "Alcohol";
        }

        if (value.Equals("Buffs_KultistsToxin", StringComparison.OrdinalIgnoreCase))
        {
            return "Cultist Toxin";
        }

        return value.StartsWith("Buffs_", StringComparison.OrdinalIgnoreCase) && value.Length > "Buffs_".Length
            ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value["Buffs_".Length..].Replace('_', ' ').ToLowerInvariant())
            : value;
    }

    private static bool IsFlashQualifier(string value)
        => value.ToLowerInvariant() is "flash" or "flashed" or "flashbang" or "flasheffect" or "flashbangeffect"
            or "blind" or "blinded" or "blindness";

    private (string Label, bool IsGenericTarget) FormatKillTarget(JsonElement killCond)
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
                    return (string.Join(", ", formatted), false);
                }
            }
        }

        var target = TaskIndexJsonElementReader.TryGetStringIgnoreCase(killCond, "target")?.Trim() ?? string.Empty;
        return target switch
        {
            "Savage" => (FormatAchievementPhrase("achievement.target_scavs", "Scavs"), false),
            "Pmc" or "AnyPmc" => (FormatAchievementPhrase("achievement.target_pmcs", "PMCs"), false),
            "Usec" => (FormatAchievementPhrase("achievement.target_usec", "USEC PMCs"), false),
            "Bear" => (FormatAchievementPhrase("achievement.target_bear", "BEAR PMCs"), false),
            "Any" or "" => (FormatAchievementPhrase("achievement.target_any", "targets"), true),
            _ => (target, false),
        };
    }

    private static string FormatBotRole(string role)
        => role.Trim() switch
        {
            "shooterBTR" => "BTR",
            "blackDivision" => "Black Division",
            "bossBullyBlackDiv" => "Black Division",
            "pmcBotBlackDiv" => "Black Division Raider",
            "bossWedge" => "Wedge",
            "bossWedgeLab" => "Wedge (The Lab)",
            "followerWedgeLab" => "Wedge Guard (The Lab)",
            "bossTagillaAgro" => "Tagilla (aggressive)",
            "bossKillaAgro" => "Killa (aggressive)",
            "followerTagilla" => "Tagilla Guard",
            "vsRF" => "Russian Armed Forces",
            "vsRFSniper" => "Russian Armed Forces Sniper",
            "exUsecFree" => "Rogue",
            "infectedTagilla" => "Infected Tagilla",
            "infectedPmc" => "Infected PMC",
            "infectedAssault" => "Infected Scav",
            "infectedCivil" => "Infected Civilian",
            "infectedLaborant" => "Infected Scientist",
            "infectedScreamer" => "Infected Screamer",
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
        var hashInput = new StringBuilder(entries.Count * 160 + 64);
        hashInput.Append("L|").Append(localeCode ?? string.Empty).Append('\u001e');

        foreach (var entry in entries)
        {
            hashInput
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
            hashInput.Append(entry.IsArchivedEvent ? '1' : '0').Append('\u001f');

            foreach (var cond in entry.Conditions)
            {
                hashInput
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

            hashInput.Append('\u001f');

            foreach (var reward in entry.Rewards)
            {
                hashInput
                    .Append(reward.Type).Append(':')
                    .Append(reward.Label ?? string.Empty).Append(':')
                    .Append(reward.Amount?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append(':')
                    .Append(reward.SourceItemTpl ?? string.Empty).Append(':')
                    .Append(reward.TargetTraderId ?? string.Empty).Append(':')
                    .Append(reward.TargetTaskId).Append(':')
                    .Append(reward.StandingValue?.ToString("R", CultureInfo.InvariantCulture)).Append(':')
                    .Append(reward.FindInRaid).Append(';');
            }

            hashInput.Append('\u001e');
        }

        return Sha256Hex.Compute(hashInput.ToString());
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
    IReadOnlyList<TaskRewardDto> Rewards)
{
    internal bool IsArchivedEvent { get; init; }
}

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
