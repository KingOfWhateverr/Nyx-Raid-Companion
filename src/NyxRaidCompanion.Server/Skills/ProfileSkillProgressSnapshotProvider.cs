using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Skills;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileSkillProgressSnapshotProvider
{
    private const string ApiVersion = RaidBoardVersions.ApiVersion;
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly QuestIndexProvider _questIndexProvider;
    private readonly QuestSkillRequirementCatalog _skillRequirementCatalog;
    private readonly SkillDisplayNameResolver _skillDisplayNames;
    private readonly RaidBoardSnapshotCache _snapshotCache;

    public ProfileSkillProgressSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        QuestIndexProvider questIndexProvider,
        QuestSkillRequirementCatalog skillRequirementCatalog,
        SkillDisplayNameResolver skillDisplayNames,
        RaidBoardSnapshotCache snapshotCache)
    {
        _profileResolver = profileResolver;
        _questIndexProvider = questIndexProvider;
        _skillRequirementCatalog = skillRequirementCatalog;
        _skillDisplayNames = skillDisplayNames;
        _snapshotCache = snapshotCache;
    }

    public SkillProgressVersionResponseDto BuildVersion(string? requestedProfileId = null)
    {
        return BuildVersion(PrepareSnapshot(requestedProfileId));
    }

    internal SkillProgressVersionResponseDto BuildVersion(
        SelectedPmcProfileResult resolved, QuestTreeIndexResponseDto tree)
        => BuildVersion(PrepareSnapshot(resolved, tree));

    internal PreparedSkillProgressSnapshot PrepareSnapshot(string? requestedProfileId = null)
        => PrepareSnapshot(new SelectedPmcProfileResult(_profileResolver.Resolve(requestedProfileId)), tree: null);

    private PreparedSkillProgressSnapshot PrepareSnapshot(SelectedPmcProfileResult resolved, QuestTreeIndexResponseDto? tree)
    {
        var localeCode = _skillDisplayNames.ActiveLocaleCode;
        return _snapshotCache.GetOrCreate(
            $"skills:{localeCode}",
            resolved.ProfileId,
            SnapshotCacheLifetime,
            () => PrepareSnapshotCore(resolved, tree ?? _questIndexProvider.GetOrBuildTree(), localeCode),
            cached => tree is null || cached.Version.IndexVersion == tree.IndexVersion);
    }

    private PreparedSkillProgressSnapshot PrepareSnapshotCore(SelectedPmcProfileResult resolved, QuestTreeIndexResponseDto tree, string localeCode)
    {
        var profile = resolved.ProfileWithoutExperience;
        var skillXpById = resolved.SkillXp;
        var requirements = _skillRequirementCatalog.LoadAll(out var catalogVersion);
        var version = ComputeSkillsVersion(profile, tree.IndexVersion, skillXpById, catalogVersion, localeCode);

        var versionResponse = new SkillProgressVersionResponseDto(
            ApiVersion: ApiVersion,
            IndexVersion: tree.IndexVersion,
            SkillsVersion: version,
            GeneratedAtUtc: DateTimeOffset.UtcNow.UtcDateTime.ToString("O"),
            Profile: profile);

        return new PreparedSkillProgressSnapshot(tree, skillXpById, requirements, versionResponse);
    }

    internal static SkillProgressVersionResponseDto BuildVersion(PreparedSkillProgressSnapshot prepared)
        => prepared.Version;

    public SkillProgressUnchangedResponseDto BuildUnchanged(SkillProgressVersionResponseDto version)
        => new(
            ApiVersion: version.ApiVersion,
            IndexVersion: version.IndexVersion,
            SkillsVersion: version.SkillsVersion,
            GeneratedAtUtc: version.GeneratedAtUtc,
            Unchanged: true,
            Profile: version.Profile);

    public SkillProgressResponseDto Build(string? requestedProfileId = null)
    {
        return Build(PrepareSnapshot(requestedProfileId));
    }

    internal SkillProgressResponseDto Build(PreparedSkillProgressSnapshot prepared)
    {
        var questLookup = BuildQuestLookup(prepared.Tree);

        var requirementKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var requirements = new List<SkillRequirement>();
        foreach (var requirement in prepared.Requirements)
        {
            if (!questLookup.TryGetValue(requirement.QuestId, out var questInfo))
            {
                continue;
            }

            var dedupeKey = string.Concat(
                requirement.SkillId,
                "|",
                requirement.QuestId,
                "|",
                requirement.ObjectiveId,
                "|",
                requirement.RequiredLevel,
                "|",
                requirement.ConditionSection);
            if (!requirementKeys.Add(dedupeKey))
            {
                continue;
            }

            var quest = questInfo.Quest;
            requirements.Add(new SkillRequirement(
                SkillId: requirement.SkillId,
                QuestId: requirement.QuestId,
                QuestTitle: quest.Title ?? quest.QuestId,
                TraderName: questInfo.TraderName ?? string.Empty,
                ObjectiveId: requirement.ObjectiveId,
                RequiredLevel: requirement.RequiredLevel,
                ConditionSection: requirement.ConditionSection));
        }

        var groups = requirements
            .GroupBy(r => r.SkillId, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var skillId = g.Key;
                var currentXp = prepared.SkillXpById.TryGetValue(skillId, out var xp) ? xp : 0;
                var currentLevel = SkillProgressMath.LevelFromTotalXp(currentXp);
                var currentLevelStartXp = SkillProgressMath.TotalXpForLevel(currentLevel);
                var nextLevelXp = currentLevel >= SkillProgressMath.MaxLevel
                    ? currentLevelStartXp
                    : SkillProgressMath.TotalXpForLevel(currentLevel + 1);

                var orderedRequirements = g
                    .OrderBy(r => r.RequiredLevel)
                    .ThenBy(r => r.QuestTitle, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return new SkillProgressGroupDto(
                    SkillId: skillId,
                    SkillName: _skillDisplayNames.Resolve(skillId),
                    CurrentXp: currentXp,
                    CurrentLevel: currentLevel,
                    CurrentLevelStartXp: currentLevelStartXp,
                    NextLevelXp: nextLevelXp,
                    IsElite: currentLevel >= SkillProgressMath.MaxLevel,
                    Requirements: orderedRequirements.Select(r => new SkillRequirementProgressDto(
                        QuestId: r.QuestId,
                        QuestTitle: r.QuestTitle,
                        TraderName: r.TraderName,
                        ObjectiveId: r.ObjectiveId,
                        RequiredLevel: r.RequiredLevel,
                        RequiredTotalXp: SkillProgressMath.TotalXpForLevel(r.RequiredLevel),
                        ConditionSection: r.ConditionSection)).ToList());
            })
            .OrderBy(g => g.SkillName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new SkillProgressResponseDto(
            ApiVersion: prepared.Version.ApiVersion,
            IndexVersion: prepared.Version.IndexVersion,
            SkillsVersion: prepared.Version.SkillsVersion,
            GeneratedAtUtc: prepared.Version.GeneratedAtUtc,
            Profile: prepared.Version.Profile,
            Groups: groups);
    }

    private static string ComputeSkillsVersion(
        QuestStatusProfileDto profile,
        string indexVersion,
        IReadOnlyDictionary<string, int> skillXpById,
        string catalogVersion,
        string? localeCode = null)
    {
        var canonical = new StringBuilder(4 * 1024);

        void Add(string value)
        {
            canonical.Append(value);
        }

        Add("L|");
        Add(localeCode ?? string.Empty);
        Add("|");
        Add("IDX|");
        Add(indexVersion ?? string.Empty);
        Add("|");
        Add("P|");
        Add(profile.ProfileId ?? string.Empty);
        Add("|");
        Add(profile.Nickname ?? string.Empty);
        Add("|");
        Add(profile.Side ?? string.Empty);
        Add("|");
        Add(profile.Level.ToString(CultureInfo.InvariantCulture));
        Add("|");

        foreach (var skill in skillXpById.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            Add("S|");
            Add(skill.Key ?? string.Empty);
            Add("|");
            Add(skill.Value.ToString(CultureInfo.InvariantCulture));
            Add(";");
        }

        Add("R|");
        Add(catalogVersion ?? string.Empty);
        Add(";");

        return Sha256Hex.Compute(canonical.ToString());
    }

    private static Dictionary<string, QuestLookupEntry> BuildQuestLookup(QuestTreeIndexResponseDto tree)
    {
        var questLookup = new Dictionary<string, QuestLookupEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var trader in tree.Traders)
        {
            var traderName = trader.Name ?? string.Empty;
            foreach (var quest in trader.Quests)
            {
                var questId = quest.QuestId;
                if (string.IsNullOrWhiteSpace(questId) || questLookup.TryGetValue(questId, out _))
                {
                    continue;
                }

                questLookup[questId] = new QuestLookupEntry(traderName, quest);
            }
        }

        return questLookup;
    }

    private sealed record QuestLookupEntry(string TraderName, QuestBranchDto Quest);

    private sealed record SkillRequirement(
        string SkillId,
        string QuestId,
        string QuestTitle,
        string TraderName,
        string ObjectiveId,
        int RequiredLevel,
        string ConditionSection);

    internal sealed class PreparedSkillProgressSnapshot
    {
        internal PreparedSkillProgressSnapshot(
            QuestTreeIndexResponseDto tree,
            IReadOnlyDictionary<string, int> skillXpById,
            IReadOnlyList<QuestSkillRequirementCatalogEntry> requirements,
            SkillProgressVersionResponseDto version)
        {
            Tree = tree;
            SkillXpById = skillXpById;
            Requirements = requirements;
            Version = version;
        }

        internal QuestTreeIndexResponseDto Tree { get; }

        internal IReadOnlyDictionary<string, int> SkillXpById { get; }

        internal IReadOnlyList<QuestSkillRequirementCatalogEntry> Requirements { get; }

        internal SkillProgressVersionResponseDto Version { get; }
    }
}
