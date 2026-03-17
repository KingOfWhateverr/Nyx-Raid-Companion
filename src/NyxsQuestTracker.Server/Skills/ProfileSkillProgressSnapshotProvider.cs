using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;

namespace NyxsQuestTracker.Server.Skills;

/// <summary>
/// Builds grouped skill progress data for the Progress -> Skills tab.
/// </summary>
/// <remarks>
/// This currently reads skill-gated quest requirements directly from the live SPT
/// <c>quests.json</c> database so the progress view can stay aligned with the raw quest
/// condition model. Long-term, this could be folded into the indexed quest model to avoid
/// maintaining a second condition-walk path.
/// </remarks>
[Injectable]
public sealed class ProfileSkillProgressSnapshotProvider
{
    private static readonly string[] ConditionSections = ["AvailableForStart", "AvailableForFinish", "Fail"];

    private readonly ProfileHelper _profileHelper;
    private readonly SelectedProfileStore _selection;
    private readonly QuestIndexProvider _questIndexProvider;
    private readonly SptQuestDatabasePathResolver _questPathResolver;
    private readonly SkillDisplayNameResolver _skillDisplayNames;

    public ProfileSkillProgressSnapshotProvider(
        ProfileHelper profileHelper,
        SelectedProfileStore selection,
        QuestIndexProvider questIndexProvider,
        SptQuestDatabasePathResolver questPathResolver,
        SkillDisplayNameResolver skillDisplayNames)
    {
        _profileHelper = profileHelper;
        _selection = selection;
        _questIndexProvider = questIndexProvider;
        _questPathResolver = questPathResolver;
        _skillDisplayNames = skillDisplayNames;
    }

    /// <summary>
    /// Builds the grouped skill progress payload for the selected PMC profile.
    /// </summary>
    public SkillProgressResponseDto Build(string? requestedProfileId = null)
    {
        var (_, pmc) = SelectProfile(requestedProfileId);
        var skillXpById = ExtractSkillXp(pmc);
        var tree = _questIndexProvider.GetOrBuildTree(false);
        var questLookup = tree.Traders
            .SelectMany(t => t.Quests.Select(q => new QuestLookupEntry(t.Name ?? string.Empty, q)))
            .GroupBy(x => x.Quest.QuestId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var requirements = LoadSkillRequirements(questLookup);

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

    private IReadOnlyList<SkillRequirement> LoadSkillRequirements(
        IReadOnlyDictionary<string, QuestLookupEntry> questLookup)
    {
        var path = _questPathResolver.FindQuestDatabasePath(out _);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return Array.Empty<SkillRequirement>();
        }

        using var stream = File.OpenRead(path);
        using var doc = JsonDocument.Parse(stream);
        var list = new List<SkillRequirement>();

        foreach (var questProperty in doc.RootElement.EnumerateObject())
        {
            var questId = questProperty.Name;
            if (!questLookup.TryGetValue(questId, out var questInfo))
            {
                continue;
            }

            var quest = questInfo.Quest;
            var traderName = questInfo.TraderName ?? string.Empty;
            var title = quest.Title ?? questId;
            var conditions = questProperty.Value.TryGetProperty("conditions", out var conds) ? conds : default;
            if (conditions.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var section in ConditionSections)
            {
                if (!conditions.TryGetProperty(section, out var nodes) || nodes.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var node in nodes.EnumerateArray())
                {
                    CollectSkillRequirements(node, section, questId, title, traderName, list);
                }
            }
        }

        return list
            .GroupBy(x => $"{x.SkillId}|{x.QuestId}|{x.ObjectiveId}|{x.RequiredLevel}|{x.ConditionSection}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private static void CollectSkillRequirements(
        JsonElement node,
        string section,
        string questId,
        string questTitle,
        string traderName,
        List<SkillRequirement> list)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var conditionType = TryGetString(node, "conditionType") ?? string.Empty;
        if (conditionType.Equals("Skill", StringComparison.OrdinalIgnoreCase))
        {
            var skillId = TryGetString(node, "target") ?? TryGetString(node, "skillName") ?? string.Empty;
            var requiredLevel = TryGetInt(node, "value") ?? TryGetInt(node, "skillLevel") ?? 0;
            var objectiveId = TryGetString(node, "id") ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(skillId) && requiredLevel > 0)
            {
                list.Add(new SkillRequirement(skillId.Trim(), questId, questTitle, traderName, objectiveId, requiredLevel, section));
            }
        }

        if (node.TryGetProperty("counter", out var counter)
            && counter.ValueKind == JsonValueKind.Object
            && counter.TryGetProperty("conditions", out var counterConditions)
            && counterConditions.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in counterConditions.EnumerateArray())
            {
                CollectSkillRequirements(child, section, questId, questTitle, traderName, list);
            }
        }

        if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in children.EnumerateArray())
            {
                CollectSkillRequirements(child, section, questId, questTitle, traderName, list);
            }
        }
    }

    private static Dictionary<string, int> ExtractSkillXp(object? pmc)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var skills = GetObject(pmc, "Skills");
        var common = GetObject(skills, "Common");
        if (common is not IEnumerable enumerable)
        {
            return result;
        }

        foreach (var skill in enumerable)
        {
            var id = GetString(skill, "Id") ?? GetString(skill, "Name");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var progress = GetDouble(skill, "Progress") ?? 0d;
            result[id.Trim()] = (int)Math.Round(progress, MidpointRounding.AwayFromZero);
        }

        return result;
    }

    private (string ProfileId, object? Pmc) SelectProfile(string? requestedProfileId)
    {
        var profiles = _profileHelper.GetProfiles()!;
        if (profiles.Count == 0)
        {
            return (string.Empty, null);
        }

        var preferredId = !string.IsNullOrWhiteSpace(requestedProfileId) ? requestedProfileId : _selection.TryGetSelectedProfileId();
        if (!string.IsNullOrWhiteSpace(preferredId))
        {
            var match = profiles.FirstOrDefault(p => string.Equals(p.Key!.ToString(), preferredId, StringComparison.OrdinalIgnoreCase));
            if (match.Value is not null)
            {
                if (!string.IsNullOrWhiteSpace(requestedProfileId))
                {
                    _selection.SaveSelectedProfileId(match.Key!.ToString());
                }

                return (match.Key!.ToString(), match.Value!.CharacterData?.PmcData);
            }
        }

        var selected = profiles.OrderBy(p => p.Key!.ToString(), StringComparer.OrdinalIgnoreCase).First();
        return (selected.Key!.ToString(), selected.Value!.CharacterData?.PmcData);
    }

    private static object? GetObject(object? obj, string propName)
    {
        if (obj is null)
        {
            return null;
        }

        var p = obj.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        return p?.GetValue(obj);
    }

    private static string? GetString(object? obj, string propName)
    {
        var value = GetObject(obj, propName);
        return value?.ToString();
    }

    private static double? GetDouble(object? obj, string propName)
    {
        var value = GetObject(obj, propName);
        if (value is null)
        {
            return null;
        }

        if (value is double d)
        {
            return d;
        }

        if (value is float f)
        {
            return f;
        }

        if (value is int i)
        {
            return i;
        }

        return double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    private static int? TryGetInt(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        return int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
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
