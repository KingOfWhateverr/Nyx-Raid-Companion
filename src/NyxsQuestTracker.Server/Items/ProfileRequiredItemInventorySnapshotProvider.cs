using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Items;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileRequiredItemInventorySnapshotProvider
{
    private const string ApiVersion = "1";
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly QuestIndexProvider _questIndexProvider;
    private readonly ProfileInventoryCounter _inventoryCounter;
    private readonly HideoutCatalogFileService _hideoutCatalog;
    private readonly QuestBoardSnapshotCache _snapshotCache;

    public ProfileRequiredItemInventorySnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        QuestIndexProvider questIndexProvider,
        ProfileInventoryCounter inventoryCounter,
        HideoutCatalogFileService hideoutCatalog,
        QuestBoardSnapshotCache snapshotCache)
    {
        _profileResolver = profileResolver;
        _questIndexProvider = questIndexProvider;
        _inventoryCounter = inventoryCounter;
        _hideoutCatalog = hideoutCatalog;
        _snapshotCache = snapshotCache;
    }

    public RequiredItemInventoryVersionResponseDto BuildVersion(string? requestedProfileId = null)
        => BuildVersion(PrepareSnapshot(requestedProfileId));

    public RequiredItemInventoryResponseDto Build(string? requestedProfileId = null)
        => Build(PrepareSnapshot(requestedProfileId));

    internal PreparedRequiredItemInventorySnapshot PrepareSnapshot(string? requestedProfileId = null)
    {
        var (profileId, pmc) = _profileResolver.Resolve(requestedProfileId);
        return _snapshotCache.GetOrCreate(
            "required-items",
            profileId,
            SnapshotCacheLifetime,
            () => PrepareSnapshotCore(profileId, pmc));
    }

    private PreparedRequiredItemInventorySnapshot PrepareSnapshotCore(string profileId, object? pmc)
    {
        var tree = _questIndexProvider.GetOrBuildTree(forceRebuild: false);
        var relevantTemplateIds = new HashSet<string>(ExtractRelevantTemplateIds(tree), StringComparer.OrdinalIgnoreCase);
        AddHideoutTemplateIds(_hideoutCatalog.LoadAreas(out _), relevantTemplateIds);
        var stacks = _inventoryCounter.CountRelevantItems(GetInventoryItems(pmc), relevantTemplateIds);
        var profile = BuildProfile(profileId, pmc);
        var version = new RequiredItemInventoryVersionResponseDto(
            ApiVersion,
            tree.IndexVersion,
            ComputeItemsVersion(profile, tree.IndexVersion, relevantTemplateIds, stacks),
            DateTimeOffset.UtcNow.UtcDateTime.ToString("O"),
            profile,
            relevantTemplateIds.Count);

        return new PreparedRequiredItemInventorySnapshot(version, stacks);
    }

    internal static RequiredItemInventoryVersionResponseDto BuildVersion(
        PreparedRequiredItemInventorySnapshot prepared)
        => prepared.Version;

    internal static RequiredItemInventoryResponseDto Build(PreparedRequiredItemInventorySnapshot prepared)
        => new(
            prepared.Version.ApiVersion,
            prepared.Version.IndexVersion,
            prepared.Version.ItemsVersion,
            prepared.Version.GeneratedAtUtc,
            prepared.Version.Profile,
            prepared.Version.TrackedTemplateCount,
            prepared.Stacks);

    internal static RequiredItemInventoryUnchangedResponseDto BuildUnchanged(
        RequiredItemInventoryVersionResponseDto version)
        => new(
            version.ApiVersion,
            version.IndexVersion,
            version.ItemsVersion,
            version.GeneratedAtUtc,
            Unchanged: true,
            version.Profile,
            version.TrackedTemplateCount);

    internal static IReadOnlySet<string> ExtractRelevantTemplateIds(QuestTreeIndexResponseDto tree)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var quest in tree.Traders.SelectMany(static trader => trader.Quests))
        {
            AddRelevantTemplateIds(quest.Objectives, result);
        }

        return result;
    }

    internal static void AddRelevantTemplateIds(
        IReadOnlyList<QuestConditionNodeDto>? objectives,
        ISet<string> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (objectives is null || objectives.Count == 0)
        {
            return;
        }

        var stack = new Stack<QuestConditionNodeDto>(objectives);
        while (stack.Count > 0)
        {
            var objective = stack.Pop();
            if (objective.RequiredItems is { Count: > 0 })
            {
                foreach (var requirement in objective.RequiredItems)
                {
                    if (requirement.IsQuestItem == true)
                    {
                        continue;
                    }

                    foreach (var templateId in requirement.TargetItemTpls)
                    {
                        if (!string.IsNullOrWhiteSpace(templateId))
                        {
                            result.Add(templateId.Trim());
                        }
                    }
                }
            }

            if (objective.Children is not { Count: > 0 })
            {
                continue;
            }

            foreach (var child in objective.Children)
            {
                stack.Push(child);
            }
        }
    }

    internal static void AddHideoutTemplateIds(
        IReadOnlyList<HideoutAreaDefinition> definitions,
        ISet<string> result)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(result);

        foreach (var area in definitions.Where(static area => string.IsNullOrWhiteSpace(area.ParentAreaId)))
        {
            foreach (var stage in area.Stages.Values)
            {
                foreach (var requirement in stage.Requirements)
                {
                    if (!string.Equals(requirement.Kind, "Item", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var templateId = ProfileValueReader.GetString(requirement.Payload, "templateId")?.Trim();
                    if (!string.IsNullOrWhiteSpace(templateId))
                    {
                        result.Add(templateId);
                    }
                }
            }
        }
    }

    internal static string ComputeItemsVersion(
        QuestStatusProfileDto profile,
        string indexVersion,
        IEnumerable<string> relevantTemplateIds,
        IReadOnlyList<RequiredItemInventoryStackDto> stacks)
    {
        var canonical = new StringBuilder(8 * 1024);
        canonical.Append(ApiVersion).Append('|')
            .Append(indexVersion).Append('|')
            .Append(profile.ProfileId).Append('|')
            .Append(profile.Nickname).Append('|')
            .Append(profile.Side).Append('|')
            .Append(profile.Level).Append('\n');

        foreach (var templateId in relevantTemplateIds
                     .Where(static id => !string.IsNullOrWhiteSpace(id))
                     .Select(static id => id.Trim())
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(static id => id, StringComparer.OrdinalIgnoreCase))
        {
            canonical.Append("tracked|").Append(templateId).Append('\n');
        }

        foreach (var stack in stacks
                     .OrderBy(static item => item.TemplateId, StringComparer.OrdinalIgnoreCase)
                     .ThenByDescending(static item => item.FoundInRaid)
                     .ThenBy(static item => item.DogtagLevel)
                     .ThenBy(static item => item.DurabilityPercent)
                     .ThenBy(static item => item.IsEncoded))
        {
            canonical.Append("stack|").Append(stack.TemplateId).Append('|')
                .Append(stack.Count).Append('|')
                .Append(stack.FoundInRaid ? '1' : '0').Append('|')
                .Append(stack.DogtagLevel?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                .Append(stack.DurabilityPercent?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                .Append(stack.IsEncoded?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())))
            .ToLowerInvariant();
    }

    private static object? GetInventoryItems(object? pmc)
        => ProfileValueReader.GetObject(ProfileValueReader.GetObject(pmc, "Inventory"), "Items");

    private static QuestStatusProfileDto BuildProfile(string profileId, object? pmc)
    {
        var info = ProfileValueReader.GetObject(pmc, "Info");
        return new QuestStatusProfileDto(
            profileId ?? string.Empty,
            ProfileValueReader.GetString(info, "Nickname") ?? string.Empty,
            ProfileValueReader.GetString(info, "Side") ?? string.Empty,
            ProfileValueReader.GetInt(info, "Level"));
    }

    internal sealed class PreparedRequiredItemInventorySnapshot
    {
        internal PreparedRequiredItemInventorySnapshot(
            RequiredItemInventoryVersionResponseDto version,
            IReadOnlyList<RequiredItemInventoryStackDto> stacks)
        {
            Version = version;
            Stacks = stacks;
        }

        internal RequiredItemInventoryVersionResponseDto Version { get; }

        internal IReadOnlyList<RequiredItemInventoryStackDto> Stacks { get; }
    }
}
