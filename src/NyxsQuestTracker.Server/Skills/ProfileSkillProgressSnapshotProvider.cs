using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Skills;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileSkillProgressSnapshotProvider
{
    private const string ApiVersion = "1";
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly QuestIndexProvider _questIndexProvider;
    private readonly QuestSkillRequirementCatalog _skillRequirementCatalog;
    private readonly SkillDisplayNameResolver _skillDisplayNames;
    private readonly QuestBoardSnapshotCache _snapshotCache;

    public ProfileSkillProgressSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        QuestIndexProvider questIndexProvider,
        QuestSkillRequirementCatalog skillRequirementCatalog,
        SkillDisplayNameResolver skillDisplayNames,
        QuestBoardSnapshotCache snapshotCache)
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

    internal PreparedSkillProgressSnapshot PrepareSnapshot(string? requestedProfileId = null)
    {
        var (profileId, pmc, profile) = ResolveProfile(requestedProfileId);
        return _snapshotCache.GetOrCreate(
            "skills",
            profileId,
            SnapshotCacheLifetime,
            () => PrepareSnapshotCore(pmc, profile));
    }

    private PreparedSkillProgressSnapshot PrepareSnapshotCore(object? pmc, QuestStatusProfileDto profile)
    {
        var skillXpById = ExtractSkillXp(pmc);
        var tree = _questIndexProvider.GetOrBuildTree(false);
        var requirements = _skillRequirementCatalog.LoadAll();
        var version = ComputeSkillsVersion(profile, tree.IndexVersion, skillXpById, requirements);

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
                Level: ProfileValueReader.GetInt(info, "Level")));
    }

    private static string ComputeSkillsVersion(
        QuestStatusProfileDto profile,
        string indexVersion,
        IReadOnlyDictionary<string, int> skillXpById,
        IReadOnlyList<QuestSkillRequirementCatalogEntry> requirements)
    {
        using var sha = SHA256.Create();

        void Add(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }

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

        foreach (var requirement in requirements
            .OrderBy(x => x.SkillId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.QuestId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.ObjectiveId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.RequiredLevel)
            .ThenBy(x => x.ConditionSection, StringComparer.OrdinalIgnoreCase))
        {
            Add("R|");
            Add(requirement.SkillId ?? string.Empty);
            Add("|");
            Add(requirement.QuestId ?? string.Empty);
            Add("|");
            Add(requirement.ObjectiveId ?? string.Empty);
            Add("|");
            Add(requirement.RequiredLevel.ToString(CultureInfo.InvariantCulture));
            Add("|");
            Add(requirement.ConditionSection ?? string.Empty);
            Add(";");
        }

        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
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

    private static Dictionary<string, int> ExtractSkillXp(object? pmc)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var common = ProfileValueReader.GetObject(ProfileValueReader.GetObject(pmc, "Skills"), "Common");
        if (common is not IEnumerable enumerable)
        {
            return result;
        }

        foreach (var skill in enumerable)
        {
            var id = ProfileValueReader.GetString(skill, "Id", "Name");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var progress = ProfileValueReader.TryGetDouble(skill, "Progress") ?? 0d;
            result[id.Trim()] = (int)Math.Round(progress, MidpointRounding.AwayFromZero);
        }

        return result;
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
