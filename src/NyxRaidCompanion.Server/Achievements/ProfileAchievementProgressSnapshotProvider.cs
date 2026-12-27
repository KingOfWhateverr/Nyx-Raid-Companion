using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Achievements;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileAchievementProgressSnapshotProvider
{
    private const string ApiVersion = RaidBoardVersions.ApiVersion;
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly SptAchievementCatalog _achievementCatalog;
    private readonly AchievementIconResolver _iconResolver;
    private readonly SptDisplayNameResolver _displayNames;
    private readonly TemplateTable? _templates;
    private readonly RaidBoardSnapshotCache _snapshotCache;

    public ProfileAchievementProgressSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        SptAchievementCatalog achievementCatalog,
        AchievementIconResolver iconResolver,
        SptDisplayNameResolver displayNames,
        RaidBoardSnapshotCache snapshotCache, TemplateTable? templates = null)
    {
        _profileResolver = profileResolver;
        _achievementCatalog = achievementCatalog;
        _iconResolver = iconResolver;
        _displayNames = displayNames;
        _snapshotCache = snapshotCache;
        _templates = templates;
    }

    public AchievementProgressVersionResponseDto BuildVersion(string? requestedProfileId = null)
        => BuildVersion(PrepareSnapshot(requestedProfileId));

    internal AchievementProgressVersionResponseDto BuildVersion(
        SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto tree)
        => BuildVersion(PrepareSnapshot(resolved));

    internal PreparedAchievementProgressSnapshot PrepareSnapshot(string? requestedProfileId = null)
        => PrepareSnapshot(new SelectedPmcProfileResult(_profileResolver.Resolve(requestedProfileId)));

    private PreparedAchievementProgressSnapshot PrepareSnapshot(SelectedPmcProfileResult resolved)
    {
        var localeCode = _displayNames.ActiveLocaleCode;
        return _snapshotCache.GetOrCreate(
            $"achievements:{localeCode}",
            resolved.ProfileId,
            SnapshotCacheLifetime,
            () => Util.LiveProfileSnapshotRetry.Run(() => PrepareSnapshotCore(resolved, localeCode)));
    }

    private PreparedAchievementProgressSnapshot PrepareSnapshotCore(SelectedPmcProfileResult resolved, string localeCode)
    {
        var pmc = resolved.PmcData;
        var profile = resolved.Profile;
        var snapshot = _achievementCatalog.LoadSnapshot();
        var catalog = snapshot.Entries;
        var catalogVersion = snapshot.Version;
        var unlockedAtById = ExtractUnlockedAchievements(pmc);
        var countersByConditionId = PmcProfileReader.ExtractTaskConditionCounters(pmc, snapshot.RelevantConditionIds);
        var taskStatuses = new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var task in ProfileTaskStatusSnapshotProvider.ExtractPmcTasks(pmc))
        {
            taskStatuses[task.QId.ToString()] = (TaskStatus)(int)task.Status;
        }

        var liveState = new PmcLiveConditionState(resolved, PmcProfileReader.ExtractTraderInfos(pmc), taskStatuses, _templates);
        var liveProgress = new Dictionary<(string AchievementId, string ConditionId), TaskLiveProgress>();
        foreach (var entry in catalog)
        {
            foreach (var condition in entry.Conditions)
            {
                if (!countersByConditionId.ContainsKey(condition.ConditionId) && condition.LiveCondition is { } metadata
                    && liveState.Evaluate(condition.ConditionType, metadata) is { } progress)
                {
                    liveProgress.TryAdd((entry.AchievementId, condition.ConditionId), progress);
                }
            }
        }

        var version = ComputeAchievementsVersion(
            profile,
            catalogVersion,
            unlockedAtById,
            countersByConditionId,
            localeCode,
            liveProgress);

        var versionResponse = new AchievementProgressVersionResponseDto(
            ApiVersion: ApiVersion,
            AchievementsVersion: version,
            GeneratedAtUtc: DateTimeOffset.UtcNow.UtcDateTime.ToString("O"),
            Profile: profile);

        return new PreparedAchievementProgressSnapshot(
            catalog,
            unlockedAtById,
            countersByConditionId,
            versionResponse,
            liveProgress);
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

            var conditionDtos = BuildConditionDtos(item, prepared, isUnlocked);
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
                Rewards: item.Rewards,
                IsUnobtainable: item.IsArchivedEvent || item.Conditions.Any(static condition =>
                    condition.ConditionType.Equals("Block", StringComparison.OrdinalIgnoreCase))));

            var side = prepared.Version.Profile.Side;
            if (IsPmcFaction(side) && IsPmcFaction(item.Side)
                && !string.Equals(side, item.Side, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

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

    private static bool IsPmcFaction(string side)
        => side.Equals("Usec", StringComparison.OrdinalIgnoreCase) || side.Equals("Bear", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<AchievementConditionProgressDto> BuildConditionDtos(
        AchievementCatalogEntry entry,
        PreparedAchievementProgressSnapshot prepared,
        bool isUnlocked)
    {
        var conditions = entry.Conditions;
        if (conditions.Count == 0)
        {
            return Array.Empty<AchievementConditionProgressDto>();
        }

        var results = new AchievementConditionProgressDto[conditions.Count];
        for (var i = 0; i < conditions.Count; i++)
        {
            var cond = conditions[i];
            var target = cond.Target > 0d ? cond.Target : 1d;
            var hasLiveProgress = prepared.LiveProgress.TryGetValue((entry.AchievementId, cond.ConditionId), out var live);
            if (hasLiveProgress)
            {
                target = live.Target;
            }

            var raw = hasLiveProgress ? live.Current : prepared.CountersByConditionId.GetValueOrDefault(cond.ConditionId);
            var current = isUnlocked ? target : Math.Clamp(raw, 0d, target);
            var isComplete = isUnlocked || (hasLiveProgress ? live.IsComplete : current >= target);
            results[i] = new AchievementConditionProgressDto(
                ConditionId: cond.ConditionId,
                ConditionType: cond.ConditionType,
                Text: cond.ConditionType.Equals("Block", StringComparison.OrdinalIgnoreCase)
                    && cond.Text.Equals("Block", StringComparison.OrdinalIgnoreCase)
                    ? "Unavailable"
                    : cond.Text,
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
        return Math.Clamp((int)Math.Floor(averageRatio * 100d + 1e-9), 0, 99);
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

    private static string ComputeAchievementsVersion(
        TaskStatusProfileDto profile,
        string catalogVersion,
        IReadOnlyDictionary<string, long> unlockedAtById,
        IReadOnlyDictionary<string, double> countersByConditionId,
        string? localeCode,
        IReadOnlyDictionary<(string AchievementId, string ConditionId), TaskLiveProgress> liveProgress)
    {
        var hashInput = new StringBuilder(4 * 1024);

        hashInput
            .Append("L|").Append(localeCode ?? string.Empty).Append('|')
            .Append("CAT|").Append(catalogVersion ?? string.Empty).Append('|')
            .Append("P|").Append(profile.ProfileId ?? string.Empty).Append('|')
            .Append(profile.Nickname ?? string.Empty).Append('|')
            .Append(profile.Side ?? string.Empty).Append('|')
            .Append(profile.Level.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(profile.Experience.ToString(CultureInfo.InvariantCulture)).Append('|');

        foreach (var unlocked in unlockedAtById.OrderBy(static x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            hashInput
                .Append("U|").Append(unlocked.Key).Append('|')
                .Append(unlocked.Value.ToString(CultureInfo.InvariantCulture)).Append(';');
        }

        foreach (var counter in countersByConditionId.OrderBy(static x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            hashInput
                .Append("C|").Append(counter.Key).Append('|')
                .Append(counter.Value.ToString("R", CultureInfo.InvariantCulture)).Append(';');
        }

        foreach (var (key, live) in liveProgress.OrderBy(static entry => entry.Key.AchievementId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static entry => entry.Key.ConditionId, StringComparer.OrdinalIgnoreCase))
        {
            hashInput.Append(CultureInfo.InvariantCulture,
                $"LIVE|{key.AchievementId}|{key.ConditionId}|{live.Current:R}|{live.Target:R}|{live.IsComplete};");
        }

        return Sha256Hex.Compute(hashInput.ToString());
    }

    internal sealed class PreparedAchievementProgressSnapshot
    {
        internal PreparedAchievementProgressSnapshot(
            IReadOnlyList<AchievementCatalogEntry> catalog,
            IReadOnlyDictionary<string, long> unlockedAtById,
            IReadOnlyDictionary<string, double> countersByConditionId,
            AchievementProgressVersionResponseDto version,
            IReadOnlyDictionary<(string AchievementId, string ConditionId), TaskLiveProgress> liveProgress)
        {
            Catalog = catalog;
            UnlockedAtById = unlockedAtById;
            CountersByConditionId = countersByConditionId;
            Version = version;
            LiveProgress = liveProgress;
        }

        internal IReadOnlyList<AchievementCatalogEntry> Catalog { get; }

        internal IReadOnlyDictionary<string, long> UnlockedAtById { get; }

        internal IReadOnlyDictionary<string, double> CountersByConditionId { get; }

        internal AchievementProgressVersionResponseDto Version { get; }

        internal IReadOnlyDictionary<(string AchievementId, string ConditionId), TaskLiveProgress> LiveProgress { get; }
    }
}
