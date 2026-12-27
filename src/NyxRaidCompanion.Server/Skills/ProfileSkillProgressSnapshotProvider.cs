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
    private readonly TaskIndexProvider _taskIndexProvider;
    private readonly TaskSkillRequirementCatalog _skillRequirementCatalog;
    private readonly SkillDisplayNameResolver _skillDisplayNames;
    private readonly RaidBoardSnapshotCache _snapshotCache;

    public ProfileSkillProgressSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        TaskIndexProvider taskIndexProvider,
        TaskSkillRequirementCatalog skillRequirementCatalog,
        SkillDisplayNameResolver skillDisplayNames,
        RaidBoardSnapshotCache snapshotCache)
    {
        _profileResolver = profileResolver;
        _taskIndexProvider = taskIndexProvider;
        _skillRequirementCatalog = skillRequirementCatalog;
        _skillDisplayNames = skillDisplayNames;
        _snapshotCache = snapshotCache;
    }

    public SkillProgressVersionResponseDto BuildVersion(string? requestedProfileId = null)
    {
        return BuildVersion(PrepareSnapshot(requestedProfileId));
    }

    internal SkillProgressVersionResponseDto BuildVersion(
        SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto tree)
        => BuildVersion(PrepareSnapshot(resolved, tree));

    internal PreparedSkillProgressSnapshot PrepareSnapshot(string? requestedProfileId = null)
        => PrepareSnapshot(new SelectedPmcProfileResult(_profileResolver.Resolve(requestedProfileId)), tree: null);

    internal PreparedSkillProgressSnapshot PrepareSnapshot(SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto? tree)
    {
        var localeCode = _skillDisplayNames.ActiveLocaleCode;
        var effectiveTree = tree ?? _taskIndexProvider.GetOrBuildTree(resolved);
        return _snapshotCache.GetOrCreate(
            $"skills:{localeCode}",
            resolved.ProfileId,
            SnapshotCacheLifetime,
            () => Util.LiveProfileSnapshotRetry.Run(() => PrepareSnapshotCore(resolved, effectiveTree, localeCode)),
            cached => cached.Version.IndexVersion == effectiveTree.IndexVersion);
    }

    private PreparedSkillProgressSnapshot PrepareSnapshotCore(SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto tree, string localeCode)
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
        var taskLookup = BuildTaskLookup(prepared.Tree);

        var requirementKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var requirements = new List<SkillRequirement>();
        foreach (var requirement in prepared.Requirements)
        {
            if (!taskLookup.TryGetValue(requirement.TaskId, out var taskInfo))
            {
                continue;
            }

            var dedupeKey = string.Concat(
                requirement.SkillId,
                "|",
                requirement.TaskId,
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

            var task = taskInfo.Task;
            requirements.Add(new SkillRequirement(
                SkillId: requirement.SkillId,
                TaskId: requirement.TaskId,
                TaskTitle: task.Title ?? task.TaskId,
                TraderName: taskInfo.TraderName ?? string.Empty,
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
                    .ThenBy(r => r.TaskTitle, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return new SkillProgressGroupDto(
                    SkillId: skillId,
                    SkillName: _skillDisplayNames.Resolve(skillId),
                    CurrentXp: currentXp,
                    CurrentLevel: currentLevel,
                    CurrentLevelStartXp: currentLevelStartXp,
                    NextLevelXp: nextLevelXp,
                    IsElite: currentLevel >= SkillProgressMath.MaxLevel,
                    Requirements: orderedRequirements.Select(r => new SkillProgressTaskRequirementDto(
                        TaskId: r.TaskId,
                        TaskTitle: r.TaskTitle,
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
        TaskStatusProfileDto profile,
        string indexVersion,
        IReadOnlyDictionary<string, int> skillXpById,
        string catalogVersion,
        string? localeCode = null)
    {
        var hashInput = new StringBuilder(4 * 1024);

        void Add(string value)
        {
            hashInput.Append(value);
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

        return Sha256Hex.Compute(hashInput.ToString());
    }

    private static Dictionary<string, TaskLookupEntry> BuildTaskLookup(TaskTreeIndexResponseDto tree)
    {
        var taskLookup = new Dictionary<string, TaskLookupEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var trader in tree.Traders)
        {
            var traderName = trader.Name ?? string.Empty;
            foreach (var task in trader.Tasks)
            {
                var taskId = task.TaskId;
                if (string.IsNullOrWhiteSpace(taskId) || taskLookup.TryGetValue(taskId, out _))
                {
                    continue;
                }

                taskLookup[taskId] = new TaskLookupEntry(traderName, task);
            }
        }

        return taskLookup;
    }

    private sealed record TaskLookupEntry(string TraderName, TaskBranchDto Task);

    private sealed record SkillRequirement(
        string SkillId,
        string TaskId,
        string TaskTitle,
        string TraderName,
        string ObjectiveId,
        int RequiredLevel,
        string ConditionSection);

    internal sealed class PreparedSkillProgressSnapshot
    {
        internal PreparedSkillProgressSnapshot(
            TaskTreeIndexResponseDto tree,
            IReadOnlyDictionary<string, int> skillXpById,
            IReadOnlyList<TaskSkillRequirementCatalogEntry> requirements,
            SkillProgressVersionResponseDto version)
        {
            Tree = tree;
            SkillXpById = skillXpById;
            Requirements = requirements;
            Version = version;
        }

        internal TaskTreeIndexResponseDto Tree { get; }

        internal IReadOnlyDictionary<string, int> SkillXpById { get; }

        internal IReadOnlyList<TaskSkillRequirementCatalogEntry> Requirements { get; }

        internal SkillProgressVersionResponseDto Version { get; }
    }
}
