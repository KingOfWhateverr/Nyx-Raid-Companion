using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Indexing;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

internal sealed class QuestConditionTreeScanner
{
    private readonly QuestIndexBuilder _owner;

    public QuestConditionTreeScanner(QuestIndexBuilder owner)
    {
        _owner = owner;
    }

    public QuestPrerequisiteBuildModel ExtractPrerequisites(
            string questId,
            IReadOnlyList<JsonElement>? preserializedStartRoots,
            IReadOnlyList<object?> startConditions,
            IReadOnlyList<object?> failConditions,
            Dictionary<string, int> unknownConditionTypes)
    {
        var startRoots = preserializedStartRoots
            ?? SafeSerializeConditionRoots(startConditions, unknownConditionTypes, questId, "start").ToArray();
        var failRoots = SafeSerializeConditionRoots(failConditions, unknownConditionTypes, questId, "fail").ToArray();

        var startRequirements = ExtractStartRequirementsFromRoots(startRoots);
        var links = ExtractQuestLinksFromRoots(startRoots, failRoots);
        var (acceptDelayMin, acceptDelayMax) = ExtractAcceptDelaySecondsRangeFromRoots(startRoots);

        return new QuestPrerequisiteBuildModel(startRequirements, links, acceptDelayMin, acceptDelayMax);
    }

    public IReadOnlyList<QuestLinkDto> ExtractQuestLinks(
            string questId,
            IReadOnlyList<object?> startConditions,
            IReadOnlyList<object?> failConditions,
            Dictionary<string, int> unknownConditionTypes)
    {
        var startRoots = SafeSerializeConditionRoots(startConditions, unknownConditionTypes, questId, "start");
        var failRoots = SafeSerializeConditionRoots(failConditions, unknownConditionTypes, questId, "fail");
        return ExtractQuestLinksFromRoots(startRoots, failRoots);
    }

    private static IReadOnlyList<QuestLinkDto> ExtractQuestLinksFromRoots(
            IEnumerable<JsonElement> startRoots,
            IEnumerable<JsonElement> failRoots)
    {
        var links = new List<QuestLinkDto>();
        var dedupe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddLink(string kind, string targetQuestId, IReadOnlyList<int>? statuses)
        {
            if (string.IsNullOrWhiteSpace(targetQuestId))
            {
                return;
            }

            // Normalize status ordering for stable dedupe keys and stable client output.
            if (statuses is not null)
            {
                statuses = statuses.OrderBy(s => s).ToArray();
            }

            var key = statuses is null
                ? $"{kind}:{targetQuestId}"
                : $"{kind}:{targetQuestId}:{string.Join(',', statuses)}";

            if (!dedupe.Add(key))
            {
                return;
            }

            links.Add(new QuestLinkDto(kind, targetQuestId.Trim(), statuses));
        }

        foreach (var root in startRoots)
        {
            QuestIndexBuilder.ScanForQuestLinks(root, kind: QuestLinkKinds.Prerequisite, AddLink);
        }

        foreach (var root in failRoots)
        {
            QuestIndexBuilder.ScanForQuestLinks(root, kind: QuestLinkKinds.FailsWhenTargetStatus, AddLink);
        }

        // Stable ordering for client diffing.
        return links
            .OrderBy(l => l.Kind, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.TargetQuestId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.TargetStatuses is null ? string.Empty : string.Join(',', l.TargetStatuses), StringComparer.Ordinal)
            .ToList();
    }

    public IReadOnlyList<QuestStartRequirementDto> ExtractStartRequirements(
            string questId,
            IReadOnlyList<object?> startConditions,
            Dictionary<string, int> unknownConditionTypes)
    {
        var startRoots = SafeSerializeConditionRoots(startConditions, unknownConditionTypes, questId, "start");
        return ExtractStartRequirementsFromRoots(startRoots);
    }

    private static IReadOnlyList<QuestStartRequirementDto> ExtractStartRequirementsFromRoots(
            IEnumerable<JsonElement> startRoots)
    {
        var requirements = new List<QuestStartRequirementDto>();
        var dedupe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRequirement(QuestStartRequirementDto requirement)
        {
            var key = string.Join(
                "|",
                requirement.Kind,
                requirement.CompareMethod ?? string.Empty,
                requirement.Value?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                requirement.QuestId ?? string.Empty,
                requirement.TraderId ?? string.Empty,
                requirement.Statuses is null ? string.Empty : string.Join(',', requirement.Statuses.OrderBy(x => x)),
                requirement.AvailableAfterSecondsMin?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                requirement.AvailableAfterSecondsMax?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);

            if (dedupe.Add(key))
            {
                requirements.Add(requirement);
            }
        }

        foreach (var root in startRoots)
        {
            QuestIndexBuilder.ScanForStartRequirements(root, AddRequirement);
        }

        return requirements;
    }

    public IEnumerable<JsonElement> SafeSerializeConditionRoots(
            IReadOnlyList<object?> conditions,
            Dictionary<string, int> unknownConditionTypes,
            string questId,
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
                throw new QuestDataBoundsException(
                    message: $"Quest {questId} has null {category} condition root.",
                    questId: questId,
                    category: category);
            }

            try
            {
                results.Add(_owner.SerializeToJsonElement(cond));
            }
            catch (Exception ex)
            {
                var typeName = cond.GetType().FullName ?? "<unknown>";
                throw new QuestDataBoundsException(
                    message: $"Failed to serialize {category} condition ({typeName}) for quest {questId}.",
                    questId: questId,
                    category: category,
                    innerException: ex);
            }
        }

        return results;
    }

    public (int? MinSeconds, int? MaxSeconds) ExtractAcceptDelaySecondsRange(
            string questId,
            IReadOnlyList<object?> startConditions,
            Dictionary<string, int> unknownConditionTypes)
    {
        var startRoots = SafeSerializeConditionRoots(startConditions, unknownConditionTypes, questId, "start");
        return ExtractAcceptDelaySecondsRangeFromRoots(startRoots);
    }

    private static (int? MinSeconds, int? MaxSeconds) ExtractAcceptDelaySecondsRangeFromRoots(
            IEnumerable<JsonElement> startRoots)
    {
        int? maxMin = null;
        int? maxMax = null;

        void Consider(int minSeconds, int maxSeconds)
        {
            if (minSeconds < 0)
            {
                return;
            }

            maxMin = maxMin.HasValue ? Math.Max(maxMin.Value, minSeconds) : minSeconds;
            maxMax = maxMax.HasValue ? Math.Max(maxMax.Value, maxSeconds) : maxSeconds;
        }

        foreach (var root in startRoots)
        {
            QuestIndexBuilder.ScanForAcceptDelayRanges(root, Consider);
        }

        return (maxMin, maxMax);
    }

    public static void ScanForQuestLinks(JsonElement element, string kind, Action<string, string, IReadOnlyList<int>?> emit)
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
                // SPT quest conditions normally use a scalar "target" questId, but some packs emit an array of questIds.
                // Treat both shapes as strict/authoritative and emit one link per target questId.
                var targetQuestIds = new List<string>(capacity: 1);
                if (element.TryGetProperty("target", out var target))
                {
                    if (target.ValueKind == JsonValueKind.String)
                    {
                        var s = target.GetString();
                        if (!string.IsNullOrWhiteSpace(s))
                        {
                            targetQuestIds.Add(s);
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
                                targetQuestIds.Add(s);
                            }
                        }
                    }
                }

                IReadOnlyList<int>? statuses = null;
                if (element.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.Array)
                {
                    var list = new List<int>();
                    foreach (var v in st.EnumerateArray())
                    {
                        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i))
                        {
                            list.Add(i);
                        }
                    }

                    if (list.Count > 0)
                    {
                        statuses = list;
                    }
                }

                if (targetQuestIds.Count > 0)
                {
                    foreach (var t in targetQuestIds)
                    {
                        emit(kind, t, statuses);
                    }
                }
            }

            foreach (var prop in element.EnumerateObject())
            {
                QuestIndexBuilder.ScanForQuestLinks(prop.Value, kind, emit);
            }

            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                QuestIndexBuilder.ScanForQuestLinks(item, kind, emit);
            }
        }
    }

    public static void ScanForStartRequirements(JsonElement element, Action<QuestStartRequirementDto> emit)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var conditionType = QuestIndexJsonElementReader.TryGetStringIgnoreCase(element, "conditionType");
            if (!string.IsNullOrWhiteSpace(conditionType))
            {
                if (conditionType.Equals("Quest", StringComparison.OrdinalIgnoreCase))
                {
                    var statuses = ReadStatuses(element);
                    var availableAfterMin = QuestIndexJsonElementReader.TryGetIntIgnoreCase(element, "availableAfter");
                    var dispersion = QuestIndexJsonElementReader.TryGetIntIgnoreCase(element, "dispersion") ?? 0;
                    var availableAfterMax = availableAfterMin.HasValue
                        ? availableAfterMin.Value + Math.Max(0, dispersion)
                        : (int?)null;

                    foreach (var questId in ReadTargetStrings(element))
                    {
                        emit(new QuestStartRequirementDto(
                            Kind: "Quest",
                            QuestId: questId,
                            Statuses: statuses,
                            AvailableAfterSecondsMin: availableAfterMin,
                            AvailableAfterSecondsMax: availableAfterMax));
                    }
                }
                else if (conditionType.Equals("Level", StringComparison.OrdinalIgnoreCase))
                {
                    var value = QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(element, "value");
                    if (value.HasValue)
                    {
                        emit(new QuestStartRequirementDto(
                            Kind: "Level",
                            CompareMethod: QuestIndexJsonElementReader.TryGetStringIgnoreCase(element, "compareMethod"),
                            Value: value.Value));
                    }
                }
                else if (conditionType.Equals("TraderStanding", StringComparison.OrdinalIgnoreCase))
                {
                    var traderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(element, "target");
                    var value = QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(element, "value");
                    if (!string.IsNullOrWhiteSpace(traderId) && value.HasValue)
                    {
                        emit(new QuestStartRequirementDto(
                            Kind: "TraderStanding",
                            CompareMethod: QuestIndexJsonElementReader.TryGetStringIgnoreCase(element, "compareMethod"),
                            Value: value.Value,
                            TraderId: traderId));
                    }
                }
                else if (conditionType.Equals("TraderLoyalty", StringComparison.OrdinalIgnoreCase))
                {
                    var traderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(element, "target");
                    var value = QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(element, "value");
                    if (!string.IsNullOrWhiteSpace(traderId) && value.HasValue)
                    {
                        emit(new QuestStartRequirementDto(
                            Kind: "TraderLoyalty",
                            CompareMethod: QuestIndexJsonElementReader.TryGetStringIgnoreCase(element, "compareMethod"),
                            Value: value.Value,
                            TraderId: traderId));
                    }
                }
            }

            foreach (var prop in element.EnumerateObject())
            {
                QuestIndexBuilder.ScanForStartRequirements(prop.Value, emit);
            }

            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                QuestIndexBuilder.ScanForStartRequirements(item, emit);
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

            if (conditionType is not null && conditionType.Equals("Quest", StringComparison.OrdinalIgnoreCase))
            {
                if (element.TryGetProperty("availableAfter", out var aa) && TryGetInt(aa, out var availableAfterSeconds))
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
                QuestIndexBuilder.ScanForAcceptDelayRanges(prop.Value, emit);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                QuestIndexBuilder.ScanForAcceptDelayRanges(item, emit);
            }
        }
    }

    private static IReadOnlyList<int>? ReadStatuses(JsonElement element)
    {
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(element, "status", out var statusElement)
            || statusElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var statuses = new List<int>();
        foreach (var item in statusElement.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var status))
            {
                statuses.Add(status);
            }
        }

        return statuses.Count == 0 ? null : statuses.OrderBy(x => x).ToArray();
    }

    private static IEnumerable<string> ReadTargetStrings(JsonElement element)
    {
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(element, "target", out var targetElement))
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
