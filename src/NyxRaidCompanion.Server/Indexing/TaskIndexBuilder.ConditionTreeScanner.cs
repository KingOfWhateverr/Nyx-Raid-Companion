using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Models;
using SPTarkov.Server.Core.Models.Spt.Config;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed class TaskConditionTreeScanner
{
    private readonly TaskIndexBuilder _owner;

    public TaskConditionTreeScanner(TaskIndexBuilder owner)
    {
        _owner = owner;
    }

    public TaskPrerequisiteBuildModel ExtractPrerequisites(
            string taskId,
            IReadOnlyList<JsonElement>? preserializedStartRoots,
            IReadOnlyList<object?> startConditions,
            IReadOnlyList<object?> failConditions,
            Dictionary<string, int> unknownConditionTypes)
    {
        var startRoots = preserializedStartRoots
            ?? SafeSerializeConditionRoots(startConditions, unknownConditionTypes, taskId, "start").ToArray();
        var failRoots = SafeSerializeConditionRoots(failConditions, unknownConditionTypes, taskId, "fail").ToArray();

        var startRequirements = ExtractStartRequirementsFromRoots(startRoots);
        var links = ExtractTaskLinksFromRoots(startRoots, failRoots);
        var (acceptDelayMin, acceptDelayMax) = ExtractAcceptDelaySecondsRangeFromRoots(startRoots);

        return new TaskPrerequisiteBuildModel(startRequirements, links, acceptDelayMin, acceptDelayMax);
    }

    public IReadOnlyList<TaskLinkDto> ExtractTaskLinks(
            string taskId,
            IReadOnlyList<object?> startConditions,
            IReadOnlyList<object?> failConditions,
            Dictionary<string, int> unknownConditionTypes)
    {
        var startRoots = SafeSerializeConditionRoots(startConditions, unknownConditionTypes, taskId, "start");
        var failRoots = SafeSerializeConditionRoots(failConditions, unknownConditionTypes, taskId, "fail");
        return ExtractTaskLinksFromRoots(startRoots, failRoots);
    }

    private static IReadOnlyList<TaskLinkDto> ExtractTaskLinksFromRoots(
            IEnumerable<JsonElement> startRoots,
            IEnumerable<JsonElement> failRoots)
    {
        var links = new List<TaskLinkDto>();
        var dedupe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddLink(string kind, string targetTaskId, IReadOnlyList<int>? statuses)
        {
            if (string.IsNullOrWhiteSpace(targetTaskId))
            {
                return;
            }

            // Normalize status ordering for stable dedupe keys and stable client output.
            if (statuses is not null)
            {
                statuses = statuses.Order().ToArray();
            }

            var key = statuses is null
                ? $"{kind}:{targetTaskId}"
                : $"{kind}:{targetTaskId}:{string.Join(',', statuses)}";

            if (!dedupe.Add(key))
            {
                return;
            }

            links.Add(new TaskLinkDto(kind, targetTaskId.Trim(), statuses));
        }

        foreach (var root in startRoots)
        {
            TaskIndexBuilder.ScanForTaskLinks(root, kind: TaskLinkKinds.Prerequisite, AddLink);
        }

        foreach (var root in failRoots)
        {
            TaskIndexBuilder.ScanForTaskLinks(root, kind: TaskLinkKinds.FailsWhenTargetStatus, AddLink);
        }

        // Stable ordering for client diffing.
        return links
            .OrderBy(link => link.Kind, StringComparer.OrdinalIgnoreCase)
            .ThenBy(link => link.TargetTaskId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(link => link.TargetStatuses is null ? string.Empty : string.Join(',', link.TargetStatuses), StringComparer.Ordinal)
            .ToList();
    }

    public IReadOnlyList<TaskStartRequirementDto> ExtractStartRequirements(
            string taskId,
            IReadOnlyList<object?> startConditions,
            Dictionary<string, int> unknownConditionTypes)
    {
        var startRoots = SafeSerializeConditionRoots(startConditions, unknownConditionTypes, taskId, "start");
        return ExtractStartRequirementsFromRoots(startRoots);
    }

    private static IReadOnlyList<TaskStartRequirementDto> ExtractStartRequirementsFromRoots(
            IEnumerable<JsonElement> startRoots)
    {
        var requirements = new List<TaskStartRequirementDto>();
        var dedupe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRequirement(TaskStartRequirementDto requirement)
        {
            var key = string.Join(
                "|",
                requirement.Kind,
                requirement.CompareMethod ?? string.Empty,
                requirement.Value?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                requirement.TargetId ?? string.Empty,
                requirement.TaskId ?? string.Empty,
                requirement.TraderId ?? string.Empty,
                requirement.Statuses is null ? string.Empty : string.Join(',', requirement.Statuses.Order()),
                requirement.AvailableAfterSecondsMin?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                requirement.AvailableAfterSecondsMax?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);

            if (dedupe.Add(key))
            {
                requirements.Add(requirement);
            }
        }

        foreach (var root in startRoots)
        {
            TaskIndexBuilder.ScanForStartRequirements(root, AddRequirement);
        }

        return requirements;
    }

    public IEnumerable<JsonElement> SafeSerializeConditionRoots(
            IReadOnlyList<object?> conditions,
            Dictionary<string, int> unknownConditionTypes,
            string taskId,
            string category)
    {
        _ = unknownConditionTypes; // retained for signature compatibility; serialization is now fail-fast.

        if (conditions.Count == 0)
        {
            return Array.Empty<JsonElement>();
        }

        var results = new List<JsonElement>(conditions.Count);

        foreach (var cond in conditions)
        {
            if (cond is null)
            {
                throw new TaskDataBoundsException(
                    message: $"Task {taskId} has null {category} condition root.",
                    taskId: taskId,
                    category: category);
            }

            try
            {
                results.Add(_owner.SerializeToJsonElement(cond));
            }
            catch (Exception ex)
            {
                var typeName = cond.GetType().FullName ?? "<unknown>";
                throw new TaskDataBoundsException(
                    message: $"Failed to serialize {category} condition ({typeName}) for task {taskId}.",
                    taskId: taskId,
                    category: category,
                    innerException: ex);
            }
        }

        return results;
    }

    public (int? MinSeconds, int? MaxSeconds) ExtractAcceptDelaySecondsRange(
            string taskId,
            IReadOnlyList<object?> startConditions,
            Dictionary<string, int> unknownConditionTypes)
    {
        var startRoots = SafeSerializeConditionRoots(startConditions, unknownConditionTypes, taskId, "start");
        return ExtractAcceptDelaySecondsRangeFromRoots(startRoots);
    }

    private static (int? MinSeconds, int? MaxSeconds) ExtractAcceptDelaySecondsRangeFromRoots(
            IEnumerable<JsonElement> startRoots)
    {
        int? maxMin = null;
        int? maxMax = null;

        void Consider(int minSeconds, int maxSeconds)
        {
            if (minSeconds <= 0)
            {
                return;
            }

            maxMin = maxMin.HasValue ? Math.Max(maxMin.Value, minSeconds) : minSeconds;
            maxMax = maxMax.HasValue ? Math.Max(maxMax.Value, maxSeconds) : maxSeconds;
        }

        foreach (var root in startRoots)
        {
            TaskIndexBuilder.ScanForAcceptDelayRanges(root, Consider);
        }

        return (maxMin, maxMax);
    }

    public static void ScanForTaskLinks(JsonElement element, string kind, Action<string, string, IReadOnlyList<int>?> emit)
    {
        // Walk the JSON payload looking for condition objects where conditionType == "Quest".
        // Recurse over all properties/arrays to tolerate modded shapes.
        if (element.ValueKind == JsonValueKind.Object)
        {
            string? conditionType = null;
            if (element.TryGetProperty("conditionType", out var ct) && ct.ValueKind == JsonValueKind.String)
            {
                conditionType = ct.GetString();
            }

            if (conditionType is not null && conditionType.Equals("Quest", StringComparison.OrdinalIgnoreCase))
            {
                // SPT task conditions normally use a scalar "target" taskId, but some packs emit an array of taskIds.
                // Treat both shapes as strict/authoritative and emit one link per target taskId.
                var targetTaskIds = new List<string>(capacity: 1);
                if (element.TryGetProperty("target", out var target))
                {
                    if (target.ValueKind == JsonValueKind.String)
                    {
                        var s = target.GetString();
                        if (!string.IsNullOrWhiteSpace(s))
                        {
                            targetTaskIds.Add(s);
                        }
                    }
                    else if (target.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in target.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.String)
                            {
                                continue;
                            }

                            var s = item.GetString();
                            if (!string.IsNullOrWhiteSpace(s))
                            {
                                targetTaskIds.Add(s);
                            }
                        }
                    }
                }

                var statuses = ConditionFlattener.ReadTaskStatuses(element);
                var linkKind = kind == TaskLinkKinds.Prerequisite && TaskExclusion.IsExclusion(statuses)
                    ? TaskExclusion.Kind
                    : kind;

                if (targetTaskIds.Count > 0)
                {
                    foreach (var t in targetTaskIds)
                    {
                        emit(linkKind, t, statuses);
                    }
                }
            }

            foreach (var prop in element.EnumerateObject())
            {
                TaskIndexBuilder.ScanForTaskLinks(prop.Value, kind, emit);
            }

            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                TaskIndexBuilder.ScanForTaskLinks(item, kind, emit);
            }
        }
    }

    public static IReadOnlyList<IReadOnlyList<string>> ExtractPrerequisiteGroups(
        IEnumerable<JsonElement> startRoots)
    {
        var groups = new List<List<string>>();
        var groupIndexByConditionId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        void Scan(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                var conditionType = TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "conditionType");
                if (!string.IsNullOrWhiteSpace(conditionType)
                    && conditionType.Equals("Quest", StringComparison.OrdinalIgnoreCase))
                {
                    var statuses = ConditionFlattener.ReadTaskStatuses(element);
                    if (!TaskExclusion.IsExclusion(statuses))
                    {
                        var targets = ReadTargetStrings(element)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToArray();
                        if (targets.Length > 0)
                        {
                            var condId = (TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "id")
                                ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "_id"))?.Trim();
                            if (!string.IsNullOrWhiteSpace(condId)
                                && groupIndexByConditionId.TryGetValue(condId, out var existingIndex))
                            {
                                var existing = groups[existingIndex];
                                foreach (var target in targets)
                                {
                                    if (!existing.Contains(target, StringComparer.OrdinalIgnoreCase))
                                    {
                                        existing.Add(target);
                                    }
                                }
                            }
                            else
                            {
                                var group = new List<string>(targets);
                                if (!string.IsNullOrWhiteSpace(condId))
                                {
                                    groupIndexByConditionId[condId] = groups.Count;
                                }

                                groups.Add(group);
                            }
                        }
                    }
                }

                foreach (var prop in element.EnumerateObject())
                {
                    Scan(prop.Value);
                }

                return;
            }

            if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    Scan(item);
                }
            }
        }

        foreach (var root in startRoots)
        {
            Scan(root);
        }

        return groups.Count == 0
            ? Array.Empty<IReadOnlyList<string>>()
            : groups.Select(static g => (IReadOnlyList<string>)g).ToArray();
    }

    public static void ScanForPositiveQuestPrerequisites(JsonElement element, Action<IReadOnlyList<string>> emit)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var conditionType = TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "conditionType");
            if (!string.IsNullOrWhiteSpace(conditionType)
                && conditionType.Equals("Quest", StringComparison.OrdinalIgnoreCase))
            {
                var statuses = ConditionFlattener.ReadTaskStatuses(element);
                if (statuses is { Count: > 0 }
                    && !TaskExclusion.IsExclusion(statuses)
                    && statuses.All(status => status is (int)TaskStatus.Started or (int)TaskStatus.AvailableForFinish or (int)TaskStatus.Success or (int)TaskStatus.Fail))
                {
                    var targets = ReadTargetStrings(element)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    if (targets.Length > 0)
                    {
                        emit(targets);
                    }
                }
            }

            foreach (var prop in element.EnumerateObject())
            {
                ScanForPositiveQuestPrerequisites(prop.Value, emit);
            }

            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                ScanForPositiveQuestPrerequisites(item, emit);
            }
        }
    }

    // Project side-specific unlock rules that are absent from the quest condition tree.
    internal static IEnumerable<TaskStartRequirementDto> HiddenRequirements(
        HiddenVariableGate rule, string? side, Func<string, string> taskName, Func<string, string> traderName)
    {
        if (rule.Level is { } level)
            yield return new("Level", ">=", level, Label: $"Level {level}");
        if (rule.Trader is { } trader)
        {
            var id = trader.ToString();
            var name = traderName(id);
            if (rule.Loyalty is { } loyalty)
                yield return new("TraderLoyalty", ">=", loyalty, TraderId: id, Label: $"{name} loyalty level {loyalty}");
            if (rule.Standing is { } standing)
                yield return new("TraderStanding", ">=", standing, TraderId: id, Label: $"{name} standing at least {standing}");
            if (rule.MaxStanding is { } maximum)
                yield return new("TraderStanding", "<=", maximum, TraderId: id, Label: $"{name} standing at most {maximum}");
        }

        if (rule.Target.HasValue)
            yield return new("UnlockRequirement", Label: "Further story progress required");
        if (rule.NotBuiltArea is { } area)
            yield return new("UnlockRequirement", Label: $"{TaskIndexBuilder.SplitCamelCaseToken(area.ToString())} must remain unbuilt");
        if (rule.Delay is > 0 and <= int.MaxValue)
            yield return new("UnlockRequirement", AvailableAfterSecondsMin: (int)rule.Delay.Value,
                Label: $"Wait {TimeSpan.FromSeconds(rule.Delay.Value):c}");

        foreach (var id in rule.Quests ?? [])
            yield return new("Task", TaskId: id.ToString(), Statuses: [(int)TaskStatus.Success], Label: $"Complete {taskName(id.ToString())}");
        foreach (var id in rule.Started ?? [])
            yield return new("Task", TaskId: id.ToString(), Statuses: [(int)TaskStatus.Started, (int)TaskStatus.AvailableForFinish], Label: $"Start {taskName(id.ToString())}");
        foreach (var id in rule.Accepted ?? [])
            yield return new("Task", TaskId: id.ToString(), Statuses: [(int)TaskStatus.Started, (int)TaskStatus.AvailableForFinish, (int)TaskStatus.Success], Label: $"Accept {taskName(id.ToString())}");
        foreach (var id in rule.Failed ?? [])
            yield return new("Task", TaskId: id.ToString(), Statuses: [(int)TaskStatus.Fail], Label: $"Fail {taskName(id.ToString())}");
        foreach (var id in rule.NotFailed ?? [])
            yield return new("UnlockRequirement", TaskId: id.ToString(), Label: $"Do not fail {taskName(id.ToString())}");
        if (rule.AnyQuests is { Count: > 0 } tasks)
            yield return new("UnlockRequirement",
                TargetId: string.Join(",", tasks.Select(static id => id.ToString())),
                Label: "Complete " + string.Join(" or ", tasks.Select(id => taskName(id.ToString()))));

        // Keep alternatives together so the flat list does not imply all branches are required.
        var choices = rule.AnyOf?.Where(option => string.IsNullOrEmpty(side) || string.IsNullOrEmpty(option.Side)
            || option.Side.Equals(side, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (choices is { Length: 1 })
        {
            foreach (var requirement in HiddenRequirements(choices[0], side, taskName, traderName))
                yield return requirement;
        }
        else if (choices is { Length: > 1 })
        {
            var labels = choices.Select(option => string.Join(" and ",
                HiddenRequirements(option, side, taskName, traderName).Select(requirement => requirement.Label))).Distinct();
            yield return new("UnlockRequirement", Label: string.Join(" or ", labels));
        }
    }

    public static void ScanForStartRequirements(JsonElement element, Action<TaskStartRequirementDto> emit)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var conditionType = TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "conditionType");
            if (!string.IsNullOrWhiteSpace(conditionType))
            {
                if (conditionType.Equals("Quest", StringComparison.OrdinalIgnoreCase))
                {
                    var statuses = ConditionFlattener.ReadTaskStatuses(element);
                    var rawAvailableAfter = TaskIndexJsonElementReader.TryGetIntIgnoreCase(element, "availableAfter");
                    int? availableAfterMin = null;
                    int? availableAfterMax = null;
                    if (rawAvailableAfter is > 0)
                    {
                        var dispersion = TaskIndexJsonElementReader.TryGetIntIgnoreCase(element, "dispersion") ?? 0;
                        availableAfterMin = rawAvailableAfter.Value;
                        availableAfterMax = rawAvailableAfter.Value + Math.Max(0, dispersion);
                    }

                    foreach (var taskId in ReadTargetStrings(element))
                    {
                        emit(new TaskStartRequirementDto(
                            Kind: TaskExclusion.IsExclusion(statuses) ? TaskExclusion.Kind : "Task",
                            TaskId: taskId,
                            Statuses: statuses,
                            AvailableAfterSecondsMin: availableAfterMin,
                            AvailableAfterSecondsMax: availableAfterMax));
                    }
                }
                else if (conditionType.Equals("HasItem", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var target in ReadTargetStrings(element))
                    {
                        emit(new TaskStartRequirementDto("HasItem", TargetId: target,
                            Value: TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(element, "value") ?? 1));
                    }
                }
                else if (conditionType.Equals("Level", StringComparison.OrdinalIgnoreCase)
                    || conditionType.Equals("PrestigeLevel", StringComparison.OrdinalIgnoreCase))
                {
                    var value = TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(element, "value");
                    if (value.HasValue)
                    {
                        emit(new TaskStartRequirementDto(
                            Kind: conditionType.Equals("Level", StringComparison.OrdinalIgnoreCase) ? "Level" : "PrestigeLevel",
                            CompareMethod: TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "compareMethod"),
                            Value: value.Value));
                    }
                }
                else if (conditionType.Equals("TraderStanding", StringComparison.OrdinalIgnoreCase))
                {
                    var traderId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "target");
                    var value = TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(element, "value");
                    if (!string.IsNullOrWhiteSpace(traderId) && value.HasValue)
                    {
                        emit(new TaskStartRequirementDto(
                            Kind: "TraderStanding",
                            CompareMethod: TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "compareMethod"),
                            Value: value.Value,
                            TraderId: traderId));
                    }
                }
                else if (conditionType.Equals("TraderLoyalty", StringComparison.OrdinalIgnoreCase))
                {
                    var traderId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "target");
                    var value = TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(element, "value");
                    if (!string.IsNullOrWhiteSpace(traderId) && value.HasValue)
                    {
                        emit(new TaskStartRequirementDto(
                            Kind: "TraderLoyalty",
                            CompareMethod: TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "compareMethod"),
                            Value: value.Value,
                            TraderId: traderId));
                    }
                }
            }

            foreach (var prop in element.EnumerateObject())
            {
                TaskIndexBuilder.ScanForStartRequirements(prop.Value, emit);
            }

            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                TaskIndexBuilder.ScanForStartRequirements(item, emit);
            }
        }
    }

    public static void ScanForAcceptDelayRanges(JsonElement element, Action<int, int> emit)
    {
        static bool TryGetInt(JsonElement e, out int value)
        {
            value = 0;
            if (e.ValueKind == JsonValueKind.Number)
            {
                if (e.TryGetInt32(out value))
                {
                    return true;
                }

                // Some packs may emit floats; coerce deterministically.
                if (e.TryGetDouble(out var d))
                {
                    value = (int)Math.Round(d);
                    return true;
                }

                return false;
            }

            if (e.ValueKind == JsonValueKind.String)
            {
                var s = e.GetString();
                return int.TryParse(s, out value);
            }

            return false;
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            string? conditionType = null;
            if (element.TryGetProperty("conditionType", out var ct) && ct.ValueKind == JsonValueKind.String)
            {
                conditionType = ct.GetString();
            }

            if (conditionType is not null && conditionType.Equals("Quest", StringComparison.OrdinalIgnoreCase)
                && !TaskExclusion.IsExclusion(ConditionFlattener.ReadTaskStatuses(element)))
            {
                if (element.TryGetProperty("availableAfter", out var aa)
                    && TryGetInt(aa, out var availableAfterSeconds)
                    && availableAfterSeconds > 0)
                {
                    var dispersionSeconds = 0;
                    if (element.TryGetProperty("dispersion", out var ds) && TryGetInt(ds, out var d))
                    {
                        dispersionSeconds = d;
                    }

                    var minSeconds = availableAfterSeconds;
                    var maxSeconds = availableAfterSeconds + Math.Max(0, dispersionSeconds);
                    emit(minSeconds, maxSeconds);
                }
            }

            // Recurse into all properties to tolerate modded shapes.
            foreach (var prop in element.EnumerateObject())
            {
                TaskIndexBuilder.ScanForAcceptDelayRanges(prop.Value, emit);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                TaskIndexBuilder.ScanForAcceptDelayRanges(item, emit);
            }
        }
    }

    private static IEnumerable<string> ReadTargetStrings(JsonElement element)
    {
        if (!TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(element, "target", out var targetElement))
        {
            yield break;
        }

        if (targetElement.ValueKind == JsonValueKind.String)
        {
            var value = targetElement.GetString();
            if (!string.IsNullOrWhiteSpace(value))
            {
                yield return value.Trim();
            }

            yield break;
        }

        if (targetElement.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var item in targetElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var value = item.GetString();
            if (!string.IsNullOrWhiteSpace(value))
            {
                yield return value.Trim();
            }
        }
    }
}
