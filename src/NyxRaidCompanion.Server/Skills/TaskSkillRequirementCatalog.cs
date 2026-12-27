using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Server.Story;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Skills;

[Injectable(InjectionType.Singleton)]
public sealed class TaskSkillRequirementCatalog
{
    private static readonly string[] ConditionSections = ["AvailableForStart", "AvailableForFinish", "Fail"];
    private static readonly string[] ChildProperties = ["children", "conditions"];

    private readonly object _gate = new();
    private readonly TemplateTable _templates;
    private readonly JsonUtil _jsonUtil;
    private long _epoch;
    private TaskSkillRequirementCatalogSnapshot? _snapshot;

    public TaskSkillRequirementCatalog(TemplateTable templates, JsonUtil jsonUtil)
    {
        _templates = templates;
        _jsonUtil = jsonUtil;
    }

    public IReadOnlyList<TaskSkillRequirementCatalogEntry> LoadAll()
        => LoadAll(out _);

    public void Invalidate()
    {
        lock (_gate)
        {
            _epoch++;
            _snapshot = null;
        }
    }

    internal IReadOnlyList<TaskSkillRequirementCatalogEntry> LoadAll(out string catalogVersion)
    {
        lock (_gate)
        {
            var tasks = _templates.Quests;
            if (tasks is null || tasks.Count == 0)
            {
                _snapshot = null;
                catalogVersion = string.Empty;
                return Array.Empty<TaskSkillRequirementCatalogEntry>();
            }

            var count = tasks.Count;
            var structuralStamp = ComputeStructuralStamp(tasks);
            if (_snapshot is { } cached && ReferenceEquals(cached.Quests, tasks)
                && cached.QuestCount == count && cached.StructuralStamp == structuralStamp && cached.Epoch == _epoch)
            {
                catalogVersion = cached.Version;
                return cached.Requirements;
            }

            var requirements = ParseRequirements(tasks
                .OrderBy(x => x.Key.ToString(), StringComparer.OrdinalIgnoreCase)
                .Select(x => (TaskId: x.Key.ToString(), Task: x.Value)));
            catalogVersion = ComputeVersion(requirements);
            _snapshot = new TaskSkillRequirementCatalogSnapshot(tasks, count, structuralStamp, _epoch, catalogVersion, requirements);
            return requirements;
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
            var skillId = node.FirstTarget();
            if (string.IsNullOrWhiteSpace(skillId)) skillId = TryGetString(node, "skillName") ?? string.Empty;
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

        foreach (var property in ChildProperties)
        {
            if (TryGetProperty(node, property, out var children) && children.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in children.EnumerateArray())
                {
                    CollectSkillRequirements(child, section, taskId, list);
                }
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

    private static int ComputeStructuralStamp(
        IDictionary<SPTarkov.Server.Core.Models.Common.MongoId, SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest> tasks)
    {
        var hash = new HashCode();
        hash.Add(tasks.Count);
        foreach (var (key, task) in tasks)
        {
            hash.Add(key);
            var conds = task?.Conditions;
            if (conds is null)
            {
                continue;
            }

            HashConditionsList(ref hash, conds.AvailableForStart);
            HashConditionsList(ref hash, conds.AvailableForFinish);
            HashConditionsList(ref hash, conds.Fail);
            if (conds.ExtensionData is { Count: > 0 } ext)
            {
                hash.Add(ext.Count);
            }
        }

        return hash.ToHashCode();
    }

    private static void HashConditionsList(
        ref HashCode hash,
        IReadOnlyList<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestCondition>? list)
    {
        if (list is null)
        {
            hash.Add(-1);
            return;
        }

        hash.Add(list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            var c = list[i];
            if (c is null)
            {
                continue;
            }

            hash.Add(c.Id);
            hash.Add(c.ConditionType, StringComparer.OrdinalIgnoreCase);
            hash.Add(c.Value);
            hash.Add(c.Counter?.Conditions?.Count ?? 0);
            if (c.ExtensionData is { Count: > 0 } ext)
            {
                hash.Add(ext.Count);
            }
        }
    }

    private static string ComputeVersion(IReadOnlyList<TaskSkillRequirementCatalogEntry> requirements)
    {
        var hashInput = new StringBuilder(requirements.Count * 96);
        foreach (var requirement in requirements)
        {
            hashInput
                .Append(requirement.SkillId).Append('\u001f')
                .Append(requirement.TaskId).Append('\u001f')
                .Append(requirement.ObjectiveId).Append('\u001f')
                .Append(requirement.RequiredLevel.ToString(CultureInfo.InvariantCulture)).Append('\u001f')
                .Append(requirement.ConditionSection).Append('\u001e');
        }

        return Sha256Hex.Compute(hashInput.ToString());
    }
}

public sealed record TaskSkillRequirementCatalogEntry(
    string SkillId,
    string TaskId,
    string ObjectiveId,
    int RequiredLevel,
    string ConditionSection);

internal sealed record TaskSkillRequirementCatalogSnapshot(
    object Quests,
    int QuestCount,
    int StructuralStamp,
    long Epoch,
    string Version,
    IReadOnlyList<TaskSkillRequirementCatalogEntry> Requirements);
