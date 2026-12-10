using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Achievements;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileAchievementProgressSnapshotProvider
{
    private const string ApiVersion = "1";
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly SptAchievementCatalog _achievementCatalog;
    private readonly AchievementIconResolver _iconResolver;
    private readonly SptDisplayNameResolver _displayNames;
    private readonly QuestBoardSnapshotCache _snapshotCache;

    public ProfileAchievementProgressSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        SptAchievementCatalog achievementCatalog,
        AchievementIconResolver iconResolver,
        SptDisplayNameResolver displayNames,
        QuestBoardSnapshotCache snapshotCache)
    {
        _profileResolver = profileResolver;
        _achievementCatalog = achievementCatalog;
        _iconResolver = iconResolver;
        _displayNames = displayNames;
        _snapshotCache = snapshotCache;
    }

    public AchievementProgressVersionResponseDto BuildVersion(string? requestedProfileId = null)
        => BuildVersion(PrepareSnapshot(requestedProfileId));

    internal PreparedAchievementProgressSnapshot PrepareSnapshot(string? requestedProfileId = null)
    {
        var (profileId, pmc, profile) = ResolveProfile(requestedProfileId);
        var localeCode = _displayNames.ActiveLocaleCode;
        return _snapshotCache.GetOrCreate(
            $"achievements:{localeCode}",
            profileId,
            SnapshotCacheLifetime,
            () => PrepareSnapshotCore(pmc, profile, localeCode));
    }

    private PreparedAchievementProgressSnapshot PrepareSnapshotCore(
        object? pmc,
        QuestStatusProfileDto profile,
        string localeCode)
    {
        var catalog = _achievementCatalog.LoadAll(out var catalogVersion);
        var unlockedAtById = ExtractUnlockedAchievements(pmc);
        var countersByConditionId = ExtractTaskConditionCounters(pmc);
        var relevantConditionIds = CollectRelevantConditionIds(catalog);
        var version = ComputeAchievementsVersion(
            profile,
            catalogVersion,
            unlockedAtById,
            countersByConditionId,
            relevantConditionIds,
            localeCode);

        var versionResponse = new AchievementProgressVersionResponseDto(
            ApiVersion: ApiVersion,
            AchievementsVersion: version,
            GeneratedAtUtc: DateTimeOffset.UtcNow.UtcDateTime.ToString("O"),
            Profile: profile);

        return new PreparedAchievementProgressSnapshot(
            catalog,
            unlockedAtById,
            countersByConditionId,
            versionResponse);
    }

    internal static AchievementProgressVersionResponseDto BuildVersion(PreparedAchievementProgressSnapshot prepared)
        => prepared.Version;

    public AchievementProgressUnchangedResponseDto BuildUnchanged(AchievementProgressVersionResponseDto version)
        => new(
            ApiVersion: version.ApiVersion,
            AchievementsVersion: version.AchievementsVersion,
            GeneratedAtUtc: version.GeneratedAtUtc,
            Unchanged: true,
            Profile: version.Profile);

    public AchievementProgressResponseDto Build(string? requestedProfileId = null)
        => Build(PrepareSnapshot(requestedProfileId));

    internal AchievementProgressResponseDto Build(PreparedAchievementProgressSnapshot prepared)
    {
        var entries = new List<AchievementEntryDto>(prepared.Catalog.Count);
        var total = 0;
        var unlocked = 0;
        var commonTotal = 0;
        var commonUnlocked = 0;
        var rareTotal = 0;
        var rareUnlocked = 0;
        var legendaryTotal = 0;
        var legendaryUnlocked = 0;

        foreach (var item in prepared.Catalog)
        {
            var isUnlocked = prepared.UnlockedAtById.TryGetValue(item.AchievementId, out var rawUnlockUnix);
            long? unlockedAtUnix = isUnlocked && rawUnlockUnix > 0L ? rawUnlockUnix : null;

            var conditionDtos = BuildConditionDtos(item.Conditions, prepared.CountersByConditionId, isUnlocked);
            var progressPercent = ComputeProgressPercent(isUnlocked, conditionDtos);
            var imageUrl = _iconResolver.GetIconAssetUrl(item.AchievementId, item.RawImageUrl);

            entries.Add(new AchievementEntryDto(
                AchievementId: item.AchievementId,
                Name: item.Name,
                Description: item.Description,
                Rarity: item.Rarity,
                Side: item.Side,
                Hidden: item.Hidden,
                IsCustom: item.IsCustom,
                Index: item.Index,
                ImageUrl: imageUrl,
                IsUnlocked: isUnlocked,
                UnlockedAtUnix: unlockedAtUnix,
                ProgressPercent: progressPercent,
                ShowConditions: item.ShowConditions,
                ShowProgress: item.ShowProgress,
                ProgressBarEnabled: item.ProgressBarEnabled,
                Conditions: conditionDtos,
                Rewards: item.Rewards));

            total++;
            if (isUnlocked)
            {
                unlocked++;
            }

            if (string.Equals(item.Rarity, "Common", StringComparison.OrdinalIgnoreCase))
            {
                commonTotal++;
                if (isUnlocked)
                {
                    commonUnlocked++;
                }
            }
            else if (string.Equals(item.Rarity, "Rare", StringComparison.OrdinalIgnoreCase))
            {
                rareTotal++;
                if (isUnlocked)
                {
                    rareUnlocked++;
                }
            }
            else if (string.Equals(item.Rarity, "Legendary", StringComparison.OrdinalIgnoreCase))
            {
                legendaryTotal++;
                if (isUnlocked)
                {
                    legendaryUnlocked++;
                }
            }
        }

        var sortedEntries = entries
            .OrderBy(static a => a.Index)
            .ThenBy(static a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static a => a.AchievementId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var summary = new AchievementProgressSummaryDto(
            Total: total,
            Unlocked: unlocked,
            CommonTotal: commonTotal,
            CommonUnlocked: commonUnlocked,
            RareTotal: rareTotal,
            RareUnlocked: rareUnlocked,
            LegendaryTotal: legendaryTotal,
            LegendaryUnlocked: legendaryUnlocked);

        return new AchievementProgressResponseDto(
            ApiVersion: prepared.Version.ApiVersion,
            AchievementsVersion: prepared.Version.AchievementsVersion,
            GeneratedAtUtc: prepared.Version.GeneratedAtUtc,
            Profile: prepared.Version.Profile,
            Summary: summary,
            Achievements: sortedEntries);
    }

    private (string ProfileId, object? Pmc, QuestStatusProfileDto Profile) ResolveProfile(string? requestedProfileId)
    {
        var (profileId, pmc) = _profileResolver.Resolve(requestedProfileId);
        var info = ProfileValueReader.GetObject(pmc, "Info");
        return (
            ProfileId: profileId ?? string.Empty,
            Pmc: pmc,
            Profile: new QuestStatusProfileDto(
                ProfileId: profileId ?? string.Empty,
                Nickname: ProfileValueReader.GetString(info, "Nickname") ?? string.Empty,
                Side: ProfileValueReader.GetString(info, "Side") ?? string.Empty,
                Level: ProfileValueReader.GetInt(info, "Level"),
                Experience: Math.Max(0L, ProfileValueReader.GetLong(info, "Experience"))));
    }

    private static IReadOnlyList<AchievementConditionProgressDto> BuildConditionDtos(
        IReadOnlyList<AchievementCatalogConditionEntry> conditions,
        IReadOnlyDictionary<string, double> countersByConditionId,
        bool isUnlocked)
    {
        if (conditions.Count == 0)
        {
            return Array.Empty<AchievementConditionProgressDto>();
        }

        var results = new AchievementConditionProgressDto[conditions.Count];
        for (var i = 0; i < conditions.Count; i++)
        {
            var cond = conditions[i];
            var target = cond.Target > 0d ? cond.Target : 1d;
            double current;
            if (isUnlocked)
            {
                current = target;
            }
            else
            {
                var raw = countersByConditionId.TryGetValue(cond.ConditionId, out var counterVal) ? counterVal : 0d;
                current = Math.Clamp(raw, 0d, target);
            }

            var isComplete = isUnlocked || current >= target;
            results[i] = new AchievementConditionProgressDto(
                ConditionId: cond.ConditionId,
                ConditionType: cond.ConditionType,
                Text: cond.Text,
                Current: current,
                Target: target,
                IsComplete: isComplete,
                MapId: cond.MapId,
                MapName: cond.MapName);
        }

        return results;
    }

    private static int ComputeProgressPercent(
        bool isUnlocked,
        IReadOnlyList<AchievementConditionProgressDto> conditions)
    {
        if (isUnlocked)
        {
            return 100;
        }

        var ratioSum = 0d;
        var countableCount = 0;
        var allComplete = true;

        for (var i = 0; i < conditions.Count; i++)
        {
            var cond = conditions[i];
            if (string.Equals(cond.ConditionType, "Block", StringComparison.OrdinalIgnoreCase) || cond.Target <= 0d)
            {
                continue;
            }

            countableCount++;
            var ratio = Math.Clamp(cond.Current / cond.Target, 0d, 1d);
            ratioSum += ratio;
            if (!cond.IsComplete)
            {
                allComplete = false;
            }
        }

        if (countableCount == 0)
        {
            return 0;
        }

        if (allComplete)
        {
            return 100;
        }

        var averageRatio = ratioSum / countableCount;
        return Math.Clamp((int)Math.Floor(averageRatio * 100d + 1e-9), 0, 100);
    }

    private static Dictionary<string, long> ExtractUnlockedAchievements(object? pmc)
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var achievementsObj = ProfileValueReader.GetObject(pmc, "Achievements");
        if (achievementsObj is null)
        {
            return result;
        }

        foreach (var (key, value) in ProfileValueReader.EnumerateKeyValuePairs(achievementsObj))
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            var unix = TryConvertToLong(value) ?? 0L;
            result[key.Trim()] = unix;
        }

        return result;
    }

    private static Dictionary<string, double> ExtractTaskConditionCounters(object? pmc)
    {
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var countersObj = ProfileValueReader.GetObject(pmc, "TaskConditionCounters");
        if (countersObj is null)
        {
            return result;
        }

        foreach (var (key, value) in ProfileValueReader.EnumerateKeyValuePairs(countersObj))
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            var numericValue = ExtractCounterDouble(value);
            if (double.IsNaN(numericValue) || double.IsInfinity(numericValue) || numericValue < 0d)
            {
                numericValue = 0d;
            }

            result[key.Trim()] = numericValue;
        }

        return result;
    }

    private static double ExtractCounterDouble(object? value)
    {
        if (value is null)
        {
            return 0d;
        }

        return value switch
        {
            double d => d,
            float f => f,
            int i => i,
            long l => l,
            decimal m => (double)m,
            _ => ProfileValueReader.TryGetDouble(value, "value", "Value", "count", "Count") ?? 0d,
        };
    }

    private static long? TryConvertToLong(object? value)
    {
        if (value is null)
        {
            return null;
        }

        return value switch
        {
            long l => l,
            int i => i,
            short s => s,
            byte b => b,
            double d => (long)Math.Floor(d),
            float f => (long)Math.Floor(f),
            decimal m => (long)m,
            _ => long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null,
        };
    }

    private static HashSet<string> CollectRelevantConditionIds(IReadOnlyList<AchievementCatalogEntry> catalog)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in catalog)
        {
            foreach (var cond in entry.Conditions)
            {
                if (!string.IsNullOrWhiteSpace(cond.ConditionId))
                {
                    set.Add(cond.ConditionId);
                }
            }
        }

        return set;
    }

    private static string ComputeAchievementsVersion(
        QuestStatusProfileDto profile,
        string catalogVersion,
        IReadOnlyDictionary<string, long> unlockedAtById,
        IReadOnlyDictionary<string, double> countersByConditionId,
        IReadOnlySet<string> relevantConditionIds,
        string? localeCode)
    {
        var canonical = new StringBuilder(4 * 1024);

        canonical
            .Append("L|").Append(localeCode ?? string.Empty).Append('|')
            .Append("CAT|").Append(catalogVersion ?? string.Empty).Append('|')
            .Append("P|").Append(profile.ProfileId ?? string.Empty).Append('|')
            .Append(profile.Nickname ?? string.Empty).Append('|')
            .Append(profile.Side ?? string.Empty).Append('|')
            .Append(profile.Level.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(profile.Experience.ToString(CultureInfo.InvariantCulture)).Append('|');

        foreach (var unlocked in unlockedAtById.OrderBy(static x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            canonical
                .Append("U|").Append(unlocked.Key).Append('|')
                .Append(unlocked.Value.ToString(CultureInfo.InvariantCulture)).Append(';');
        }

        foreach (var counter in countersByConditionId.OrderBy(static x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!relevantConditionIds.Contains(counter.Key))
            {
                continue;
            }

            canonical
                .Append("C|").Append(counter.Key).Append('|')
                .Append(counter.Value.ToString("R", CultureInfo.InvariantCulture)).Append(';');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())))
            .ToLowerInvariant();
    }

    internal sealed class PreparedAchievementProgressSnapshot
    {
        internal PreparedAchievementProgressSnapshot(
            IReadOnlyList<AchievementCatalogEntry> catalog,
            IReadOnlyDictionary<string, long> unlockedAtById,
            IReadOnlyDictionary<string, double> countersByConditionId,
            AchievementProgressVersionResponseDto version)
        {
            Catalog = catalog;
            UnlockedAtById = unlockedAtById;
            CountersByConditionId = countersByConditionId;
            Version = version;
        }

        internal IReadOnlyList<AchievementCatalogEntry> Catalog { get; }

        internal IReadOnlyDictionary<string, long> UnlockedAtById { get; }

        internal IReadOnlyDictionary<string, double> CountersByConditionId { get; }

        internal AchievementProgressVersionResponseDto Version { get; }
    }
}
