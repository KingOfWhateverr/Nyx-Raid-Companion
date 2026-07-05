using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Skills;

/// <summary>
/// Builds grouped skill progress data for the Progress -> Skills tab.
/// </summary>
[Injectable(InjectionType.Scoped)]
public sealed class ProfileSkillProgressSnapshotProvider
{
    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly QuestIndexProvider _questIndexProvider;
    private readonly QuestSkillRequirementCatalog _skillRequirementCatalog;
    private readonly SkillDisplayNameResolver _skillDisplayNames;

    public ProfileSkillProgressSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        QuestIndexProvider questIndexProvider,
        QuestSkillRequirementCatalog skillRequirementCatalog,
        SkillDisplayNameResolver skillDisplayNames)
    {
        _profileResolver = profileResolver;
        _questIndexProvider = questIndexProvider;
        _skillRequirementCatalog = skillRequirementCatalog;
        _skillDisplayNames = skillDisplayNames;
    }

    /// <summary>
    /// Builds the grouped skill progress payload for the selected PMC profile.
    /// </summary>
    public SkillProgressResponseDto Build(string? requestedProfileId = null)
    {
        var (_, pmc) = _profileResolver.Resolve(requestedProfileId);
        var skillXpById = ExtractSkillXp(pmc);
        var tree = _questIndexProvider.GetOrBuildTree(false);
        var questLookup = BuildQuestLookup(tree);

        var requirementKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var requirements = new List<SkillRequirement>();
        foreach (var requirement in _skillRequirementCatalog.LoadAll())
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
                var currentXp = skillXpById.TryGetValue(skillId, out var xp) ? xp : 0;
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

        return new SkillProgressResponseDto(groups);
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
}
