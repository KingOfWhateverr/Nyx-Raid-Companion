using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using NyxRaidCompanion.Core.Hashing;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Skills;

[Injectable(InjectionType.Singleton)]
public sealed class TaskSkillRequirementCatalog
{
    private static readonly string[] ConditionSections = ["AvailableForStart", "AvailableForFinish", "Fail"];

    private readonly object _gate = new();
    private readonly TemplateTable _templates;
    private readonly JsonUtil _jsonUtil;
    private TaskSkillRequirementCatalogSnapshot _snapshot = TaskSkillRequirementCatalogSnapshot.Empty;

    public TaskSkillRequirementCatalog(TemplateTable templates, JsonUtil jsonUtil)
    {
        _templates = templates;
        _jsonUtil = jsonUtil;
    }

    public IReadOnlyList<TaskSkillRequirementCatalogEntry> LoadAll()
        => LoadAll(out _);

    internal IReadOnlyList<TaskSkillRequirementCatalogEntry> LoadAll(out string catalogVersion)
    {
        var tasks = _templates.Quests;
        if (tasks is null || tasks.Count == 0)
        {
            catalogVersion = string.Empty;
            return Array.Empty<TaskSkillRequirementCatalogEntry>();
        }

        var requirements = ParseRequirements(tasks
            .OrderBy(x => x.Key.ToString(), StringComparer.OrdinalIgnoreCase)
            .Select(x => (TaskId: x.Key.ToString(), Task: x.Value)));
        var version = ComputeVersion(requirements);

        lock (_gate)
        {
            if (string.Equals(_snapshot.Version, version, StringComparison.Ordinal))
            {
                catalogVersion = _snapshot.Version;
                return _snapshot.Requirements;
            }

            _snapshot = new TaskSkillRequirementCatalogSnapshot(version, requirements);
            catalogVersion = _snapshot.Version;
            return _snapshot.Requirements;
        }
    }

    private IReadOnlyList<TaskSkillRequirementCatalogEntry> ParseRequirements(
        IEnumerable<(string TaskId, SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest Task)> tasks)
    {
        var list = new List<TaskSkillRequirementCatalogEntry>();

        foreach (var (taskId, task) in tasks)
        {
            if (task?.Conditions is null)
            {
                continue;
            }

            var conditionsJson = _jsonUtil.Serialize(task.Conditions) ?? "{}";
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
                    CollectSkillRequirements(node, section, taskId, list);
                }
            }
        }

        return list
            .GroupBy(
                x => $"{x.SkillId}|{x.TaskId}|{x.ObjectiveId}|{x.RequiredLevel}|{x.ConditionSection}",
                StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(x => x.SkillId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.TaskId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.ObjectiveId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.RequiredLevel)
            .ThenBy(x => x.ConditionSection, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static void CollectSkillRequirements(
        JsonElement node,
        string section,
        string taskId,
        List<TaskSkillRequirementCatalogEntry> list)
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
                list.Add(new TaskSkillRequirementCatalogEntry(skillId.Trim(), taskId, objectiveId, requiredLevel, section));
            }
        }

        if (TryGetProperty(node, "counter", out var counter)
            && counter.ValueKind == JsonValueKind.Object
            && TryGetProperty(counter, "conditions", out var counterConditions)
            && counterConditions.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in counterConditions.EnumerateArray())
            {
                CollectSkillRequirements(child, section, taskId, list);
            }
        }

        if (TryGetProperty(node, "children", out var children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in children.EnumerateArray())
            {
                CollectSkillRequirements(child, section, taskId, list);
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

    private static string ComputeVersion(IReadOnlyList<TaskSkillRequirementCatalogEntry> requirements)
    {
        var canonical = new StringBuilder(requirements.Count * 96);
        foreach (var requirement in requirements)
        {
            canonical
                .Append(requirement.SkillId).Append('\u001f')
                .Append(requirement.TaskId).Append('\u001f')
                .Append(requirement.ObjectiveId).Append('\u001f')
                .Append(requirement.RequiredLevel.ToString(CultureInfo.InvariantCulture)).Append('\u001f')
                .Append(requirement.ConditionSection).Append('\u001e');
        }

        return Sha256Hex.Compute(canonical.ToString());
    }
}

public sealed record TaskSkillRequirementCatalogEntry(
    string SkillId,
    string TaskId,
    string ObjectiveId,
    int RequiredLevel,
    string ConditionSection);

internal sealed record TaskSkillRequirementCatalogSnapshot(
    string Version,
    IReadOnlyList<TaskSkillRequirementCatalogEntry> Requirements)
{
    public static TaskSkillRequirementCatalogSnapshot Empty { get; } = new(
        string.Empty,
        Array.Empty<TaskSkillRequirementCatalogEntry>());
}
