using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxsQuestTracker.Server.Skills;

[Injectable(InjectionType.Singleton)]
public sealed class QuestSkillRequirementCatalog
{
    private static readonly string[] ConditionSections = ["AvailableForStart", "AvailableForFinish", "Fail"];

    private readonly object _gate = new();
    private readonly TemplateTable _templates;
    private readonly JsonUtil _jsonUtil;
    private QuestSkillRequirementCatalogSnapshot _snapshot = QuestSkillRequirementCatalogSnapshot.Empty;

    public QuestSkillRequirementCatalog(TemplateTable templates, JsonUtil jsonUtil)
    {
        _templates = templates;
        _jsonUtil = jsonUtil;
    }

    public IReadOnlyList<QuestSkillRequirementCatalogEntry> LoadAll()
        => LoadAll(out _);

    internal IReadOnlyList<QuestSkillRequirementCatalogEntry> LoadAll(out string catalogVersion)
    {
        var quests = _templates.Quests;
        if (quests is null || quests.Count == 0)
        {
            catalogVersion = string.Empty;
            return Array.Empty<QuestSkillRequirementCatalogEntry>();
        }

        var requirements = ParseRequirements(quests
            .OrderBy(x => x.Key.ToString(), StringComparer.OrdinalIgnoreCase)
            .Select(x => (QuestId: x.Key.ToString(), Quest: x.Value)));
        var version = ComputeVersion(requirements);

        lock (_gate)
        {
            if (string.Equals(_snapshot.Version, version, StringComparison.Ordinal))
            {
                catalogVersion = _snapshot.Version;
                return _snapshot.Requirements;
            }

            _snapshot = new QuestSkillRequirementCatalogSnapshot(version, requirements);
            catalogVersion = _snapshot.Version;
            return _snapshot.Requirements;
        }
    }

    private IReadOnlyList<QuestSkillRequirementCatalogEntry> ParseRequirements(
        IEnumerable<(string QuestId, SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest Quest)> quests)
    {
        var list = new List<QuestSkillRequirementCatalogEntry>();

        foreach (var (questId, quest) in quests)
        {
            if (quest?.Conditions is null)
            {
                continue;
            }

            var conditionsJson = _jsonUtil.Serialize(quest.Conditions) ?? "{}";
            using var doc = JsonDocument.Parse(conditionsJson);
            var conditions = doc.RootElement;
            if (conditions.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var section in ConditionSections)
            {
                if (!TryGetProperty(conditions, section, out var nodes) || nodes.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var node in nodes.EnumerateArray())
                {
                    CollectSkillRequirements(node, section, questId, list);
                }
            }
        }

        return list
            .GroupBy(
                x => $"{x.SkillId}|{x.QuestId}|{x.ObjectiveId}|{x.RequiredLevel}|{x.ConditionSection}",
                StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(x => x.SkillId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.QuestId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.ObjectiveId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.RequiredLevel)
            .ThenBy(x => x.ConditionSection, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static void CollectSkillRequirements(
        JsonElement node,
        string section,
        string questId,
        List<QuestSkillRequirementCatalogEntry> list)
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
                list.Add(new QuestSkillRequirementCatalogEntry(skillId.Trim(), questId, objectiveId, requiredLevel, section));
            }
        }

        if (TryGetProperty(node, "counter", out var counter)
            && counter.ValueKind == JsonValueKind.Object
            && TryGetProperty(counter, "conditions", out var counterConditions)
            && counterConditions.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in counterConditions.EnumerateArray())
            {
                CollectSkillRequirements(child, section, questId, list);
            }
        }

        if (TryGetProperty(node, "children", out var children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in children.EnumerateArray())
            {
                CollectSkillRequirements(child, section, questId, list);
            }
        }
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !TryGetProperty(element, propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    private static int? TryGetInt(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !TryGetProperty(element, propertyName, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var floatingPoint)
            && floatingPoint >= int.MinValue
            && floatingPoint <= int.MaxValue
            && floatingPoint == Math.Truncate(floatingPoint))
        {
            return (int)floatingPoint;
        }

        return int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.TryGetProperty(propertyName, out value))
        {
            return true;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string ComputeVersion(IReadOnlyList<QuestSkillRequirementCatalogEntry> requirements)
    {
        var canonical = new StringBuilder(requirements.Count * 96);
        foreach (var requirement in requirements)
        {
            canonical
                .Append(requirement.SkillId).Append('\u001f')
                .Append(requirement.QuestId).Append('\u001f')
                .Append(requirement.ObjectiveId).Append('\u001f')
                .Append(requirement.RequiredLevel.ToString(CultureInfo.InvariantCulture)).Append('\u001f')
                .Append(requirement.ConditionSection).Append('\u001e');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())))
            .ToLowerInvariant();
    }
}

public sealed record QuestSkillRequirementCatalogEntry(
    string SkillId,
    string QuestId,
    string ObjectiveId,
    int RequiredLevel,
    string ConditionSection);

internal sealed record QuestSkillRequirementCatalogSnapshot(
    string Version,
    IReadOnlyList<QuestSkillRequirementCatalogEntry> Requirements)
{
    public static QuestSkillRequirementCatalogSnapshot Empty { get; } = new(
        string.Empty,
        Array.Empty<QuestSkillRequirementCatalogEntry>());
}
