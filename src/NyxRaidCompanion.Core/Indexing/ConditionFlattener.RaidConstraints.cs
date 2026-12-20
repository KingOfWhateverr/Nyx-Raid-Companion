using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Core.Indexing;

public static partial class ConditionFlattener
{
    private const int MaxCombinedDisjunctiveGroups = 256;

    private static TaskRaidConstraintsDto? ExtractStandaloneRaidConstraints(JsonElement node, string nodeType)
    {
        if (nodeType.ToUpperInvariant() is "KILLS" or "SHOTS" or "EQUIPMENT" or "EXITSTATUS" or "COUNTERCREATOR" or "HEALTHEFFECT" or "HEALTHBUFF"
            || IsPlantItemConditionType(nodeType))
        {
            return ExtractRaidConstraintsFromNode(node);
        }

        return TryGetBool(node, "oneSessionOnly") == true || TryGetBool(node, "resetOnSessionEnd") == true
            ? new TaskRaidConstraintsDto(OneSessionOnly: true)
            : null;
    }

    private static TaskRaidConstraintsDto? ExtractCounterCreatorRaidConstraints(IReadOnlyList<JsonElement> children)
    {
        int? daytimeFrom = null;
        int? daytimeTo = null;
        List<string>? weaponTpls = null;
        HashSet<string>? weaponTplSet = null;
        List<IReadOnlyList<string>>? weaponModGroups = null;
        List<IReadOnlyList<string>>? weaponModExclusiveGroups = null;
        HashSet<string>? weaponModExclusiveGroupKeys = null;
        List<IReadOnlyList<string>>? equipmentGroups = null;
        List<IReadOnlyList<string>>? equipmentExclusiveGroups = null;
        HashSet<string>? equipmentExclusiveGroupKeys = null;
        TaskNumericComparisonDto? distance = null;
        TaskNumericComparisonDto? distanceMin = null;
        TaskNumericComparisonDto? distanceMax = null;
        var bodyParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var weaponCalibers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exitStatuses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var healthEffects = new List<JsonElement>();
        double? plantTimeSeconds = null;
        var oneSessionOnly = false;

        for (var i = 0; i < children.Count; i++)
        {
            if (TryGetBool(children[i], "resetOnSessionEnd") == true)
            {
                oneSessionOnly = true;
            }

            var extracted = ExtractRaidConstraintsFromNode(children[i]);
            if (extracted is null)
            {
                continue;
            }

            if (daytimeFrom is null && daytimeTo is null
                && (extracted.DaytimeFrom.HasValue || extracted.DaytimeTo.HasValue))
            {
                daytimeFrom = extracted.DaytimeFrom;
                daytimeTo = extracted.DaytimeTo;
            }

            if (extracted.WeaponTpls is { Count: > 0 })
            {
                weaponTpls ??= new List<string>(extracted.WeaponTpls.Count);
                weaponTplSet ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var tpl in extracted.WeaponTpls)
                {
                    if (weaponTplSet.Add(tpl))
                    {
                        weaponTpls.Add(tpl);
                    }
                }
            }

            MergeInclusiveGroups(ref weaponModGroups, extracted.WeaponModGroups);
            MergeExclusiveGroups(ref weaponModExclusiveGroups, ref weaponModExclusiveGroupKeys, extracted.WeaponModExclusiveGroups);
            MergeInclusiveGroups(ref equipmentGroups, extracted.EquipmentGroups);
            MergeExclusiveGroups(ref equipmentExclusiveGroups, ref equipmentExclusiveGroupKeys, extracted.EquipmentExclusiveGroups);

            distance ??= extracted.Distance;
            if (extracted.DistanceMin is { } min
                && (distanceMin is null || min.Value > distanceMin.Value
                    || (min.Value == distanceMin.Value && min.CompareMethod == ">")))
            {
                distanceMin = min;
            }

            if (extracted.DistanceMax is { } max
                && (distanceMax is null || max.Value < distanceMax.Value
                    || (max.Value == distanceMax.Value && max.CompareMethod == "<")))
            {
                distanceMax = max;
            }

            bodyParts.UnionWith(extracted.BodyParts ?? []);
            weaponCalibers.UnionWith(extracted.WeaponCalibers ?? []);
            exitStatuses.UnionWith(extracted.ExitStatuses ?? []);
            healthEffects.AddRange(extracted.HealthEffects ?? []);
            plantTimeSeconds ??= extracted.PlantTimeSeconds;
            oneSessionOnly |= extracted.OneSessionOnly;
        }

        return BuildRaidConstraintsOrNull(
            daytimeFrom,
            daytimeTo,
            weaponTpls,
            weaponModGroups,
            weaponModExclusiveGroups,
            equipmentGroups,
            equipmentExclusiveGroups,
            distance,
            bodyParts.Count == 0 ? null : bodyParts.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            weaponCalibers.Count == 0 ? null : weaponCalibers.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            healthEffects.Count == 0 ? null : healthEffects.DistinctBy(static effect => effect.GetRawText()).ToArray(),
            distanceMin,
            distanceMax,
            exitStatuses.Count == 0 ? null : exitStatuses.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            plantTimeSeconds,
            oneSessionOnly);
    }

    private static TaskRaidConstraintsDto? ExtractRaidConstraintsFromNode(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var (daytimeFrom, daytimeTo) = ReadDaytimeRange(node);
        var weaponTpls = ReadDistinctStringList(node, "weapon");
        var weaponModGroups = ReadNestedStringGroups(node, "weaponModsInclusive");
        var weaponModExclusiveGroups = ReadNestedStringGroups(node, "weaponModsExclusive");
        var equipmentGroups = ReadNestedStringGroups(node, "equipmentInclusive");
        var equipmentExclusiveGroups = ReadNestedStringGroups(node, "equipmentExclusive");
        var rawDistance = ReadComparison(node, "distance");
        var distance = rawDistance is { Value: > 0 } ? rawDistance : null;
        var distanceMin = distance is { CompareMethod: ">" or ">=" } ? distance : null;
        var distanceMax = distance is { CompareMethod: "<" or "<=" } ? distance : null;
        if (TryGet(node, "distance", out var range) && range.ValueKind == JsonValueKind.Object)
        {
            var from = TryGetDouble(range, "from") ?? TryGetDouble(range, "min");
            var to = TryGetDouble(range, "to") ?? TryGetDouble(range, "max");
            distanceMin ??= from is >= 0 ? new TaskNumericComparisonDto(">=", from.Value) : ReadComparison(range, "min");
            distanceMax ??= to is > 0 ? new TaskNumericComparisonDto("<=", to.Value) : ReadComparison(range, "max");
        }

        var conditionType = TryGetString(node, "conditionType") ?? string.Empty;
        var plantTime = IsPlantItemConditionType(conditionType) ? TryGetDouble(node, "plantTime") : null;
        var exitStatuses = conditionType.Equals("ExitStatus", StringComparison.OrdinalIgnoreCase)
            ? ReadDistinctStringList(node, "status") ?? ReadDistinctStringList(node, "target")
            : null;

        return BuildRaidConstraintsOrNull(
            daytimeFrom,
            daytimeTo,
            weaponTpls,
            weaponModGroups,
            weaponModExclusiveGroups,
            equipmentGroups,
            equipmentExclusiveGroups,
            distance ?? distanceMin ?? distanceMax,
            ReadDistinctStringList(node, "bodyPart"),
            ReadDistinctStringList(node, "weaponCaliber"),
            ReadHealthEffects(node, conditionType),
            distanceMin,
            distanceMax,
            exitStatuses,
            plantTime is > 0 && double.IsFinite(plantTime.Value) ? plantTime : null,
            TryGetBool(node, "oneSessionOnly") == true || TryGetBool(node, "resetOnSessionEnd") == true);
    }

    private static TaskRaidConstraintsDto? BuildRaidConstraintsOrNull(
        int? daytimeFrom,
        int? daytimeTo,
        IReadOnlyList<string>? weaponTpls,
        IReadOnlyList<IReadOnlyList<string>>? weaponModGroups,
        IReadOnlyList<IReadOnlyList<string>>? weaponModExclusiveGroups,
        IReadOnlyList<IReadOnlyList<string>>? equipmentGroups,
        IReadOnlyList<IReadOnlyList<string>>? equipmentExclusiveGroups,
        TaskNumericComparisonDto? distance,
        IReadOnlyList<string>? bodyParts,
        IReadOnlyList<string>? weaponCalibers,
        IReadOnlyList<JsonElement>? healthEffects,
        TaskNumericComparisonDto? distanceMin,
        TaskNumericComparisonDto? distanceMax,
        IReadOnlyList<string>? exitStatuses,
        double? plantTimeSeconds,
        bool oneSessionOnly)
    {
        if (daytimeFrom is null
            && daytimeTo is null
            && weaponTpls is not { Count: > 0 }
            && weaponModGroups is not { Count: > 0 }
            && weaponModExclusiveGroups is not { Count: > 0 }
            && equipmentGroups is not { Count: > 0 }
            && equipmentExclusiveGroups is not { Count: > 0 }
            && distance is null
            && bodyParts is null
            && weaponCalibers is null
            && healthEffects is null
            && exitStatuses is null
            && plantTimeSeconds is null
            && !oneSessionOnly)
        {
            return null;
        }

        return new TaskRaidConstraintsDto(
            DaytimeFrom: daytimeFrom,
            DaytimeTo: daytimeTo,
            WeaponTpls: weaponTpls is { Count: > 0 } ? weaponTpls : null,
            WeaponModGroups: weaponModGroups is { Count: > 0 } ? weaponModGroups : null,
            EquipmentGroups: equipmentGroups is { Count: > 0 } ? equipmentGroups : null,
            Distance: distance,
            WeaponModExclusiveGroups: weaponModExclusiveGroups is { Count: > 0 } ? weaponModExclusiveGroups : null,
            EquipmentExclusiveGroups: equipmentExclusiveGroups is { Count: > 0 } ? equipmentExclusiveGroups : null,
            BodyParts: bodyParts,
            WeaponCalibers: weaponCalibers,
            HealthEffects: healthEffects,
            DistanceMin: distanceMin,
            DistanceMax: distanceMax,
            ExitStatuses: exitStatuses,
            PlantTimeSeconds: plantTimeSeconds,
            OneSessionOnly: oneSessionOnly);
    }

    private static IReadOnlyList<JsonElement>? ReadHealthEffects(JsonElement node, string conditionType)
    {
        var effects = new List<JsonElement>();
        foreach (var key in new[] { "healthEffect", "healthEffects", "enemyHealthEffects", "buff" })
        {
            if (!TryGet(node, key, out var raw))
            {
                continue;
            }

            if (raw.ValueKind == JsonValueKind.Array)
            {
                effects.AddRange(raw.EnumerateArray().Select(static effect => effect.Clone()));
            }
            else if (raw.ValueKind is JsonValueKind.Object or JsonValueKind.String)
            {
                effects.Add(raw.Clone());
            }
        }

        if (conditionType.Equals("HealthBuff", StringComparison.OrdinalIgnoreCase)
            && TryGet(node, "target", out var buffTarget))
        {
            if (buffTarget.ValueKind == JsonValueKind.String)
            {
                if (!string.IsNullOrWhiteSpace(buffTarget.GetString()))
                {
                    effects.Add(buffTarget.Clone());
                }
            }
            else if (buffTarget.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in buffTarget.EnumerateArray())
                {
                    if (entry.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(entry.GetString()))
                    {
                        effects.Add(entry.Clone());
                    }
                }
            }
        }

        if (TryGet(node, "bodyPartsWithEffects", out var bodyPartsWithEffects)
            && bodyPartsWithEffects.ValueKind == JsonValueKind.Array)
        {
            var duration = ReadComparison(node, "time");
            var effectiveDuration = duration is { Value: > 0 } && double.IsFinite(duration.Value) ? duration : null;

            foreach (var entry in bodyPartsWithEffects.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object || !HasNamedHealthEffects(entry))
                {
                    continue;
                }

                effects.Add(CloneBodyPartHealthEffectEntry(entry, effectiveDuration));
            }
        }

        return effects.Count == 0 ? null : effects;
    }

    private static bool HasNamedHealthEffects(JsonElement entry)
    {
        if (!TryGet(entry, "effects", out var effectsElement))
        {
            return false;
        }

        if (effectsElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in effectsElement.EnumerateObject())
            {
                if (!string.IsNullOrWhiteSpace(prop.Name))
                {
                    return true;
                }
            }

            return false;
        }

        if (effectsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in effectsElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static JsonElement CloneBodyPartHealthEffectEntry(JsonElement entry, TaskNumericComparisonDto? duration)
    {
        if (duration is null || TryGet(entry, "time", out _))
        {
            return entry.Clone();
        }

        var buffer = new System.Buffers.ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var prop in entry.EnumerateObject())
            {
                prop.WriteTo(writer);
            }

            writer.WritePropertyName("time");
            writer.WriteStartObject();
            writer.WriteString("compareMethod", duration.CompareMethod);
            writer.WriteNumber("value", duration.Value);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        using var doc = JsonDocument.Parse(buffer.WrittenMemory);
        return doc.RootElement.Clone();
    }

    private static (int? From, int? To) ReadDaytimeRange(JsonElement node)
    {
        if (!TryGet(node, "daytime", out var daytime) || daytime.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        var from = ReadOptionalIntOrRoundedDouble(daytime, "from");
        var to = ReadOptionalIntOrRoundedDouble(daytime, "to");
        if (from is null && to is null)
        {
            return (null, null);
        }

        var resolvedFrom = from ?? 0;
        var resolvedTo = to ?? 0;
        if (resolvedFrom == 0 && resolvedTo == 0)
        {
            return (null, null);
        }

        return (resolvedFrom, resolvedTo);
    }

    private static int? ReadOptionalIntOrRoundedDouble(JsonElement obj, string propertyName)
    {
        var intVal = TryGetInt(obj, propertyName);
        if (intVal.HasValue)
        {
            return intVal.Value;
        }

        var doubleVal = TryGetDouble(obj, propertyName);
        return doubleVal.HasValue ? (int)Math.Round(doubleVal.Value) : null;
    }

    private static IReadOnlyList<string>? ReadDistinctStringList(JsonElement node, string propertyName)
    {
        if (!TryGet(node, propertyName, out var value))
        {
            return null;
        }

        var raw = ExtractScalarStringList(value);
        if (raw.Count == 0)
        {
            return null;
        }

        var deduped = raw
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return deduped.Length == 0 ? null : deduped;
    }

    private static IReadOnlyList<IReadOnlyList<string>>? ReadNestedStringGroups(JsonElement node, string propertyName)
    {
        if (!TryGet(node, propertyName, out var outer) || outer.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var groups = new List<IReadOnlyList<string>>();
        var groupKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in outer.EnumerateArray())
        {
            IReadOnlyList<string> normalizedGroup;
            if (entry.ValueKind == JsonValueKind.Array)
            {
                var items = new List<string>();
                var itemSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var inner in entry.EnumerateArray())
                {
                    if (inner.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var text = inner.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(text) && itemSet.Add(text))
                    {
                        items.Add(text);
                    }
                }

                if (items.Count == 0)
                {
                    continue;
                }

                normalizedGroup = items;
            }
            else if (entry.ValueKind == JsonValueKind.String)
            {
                var text = entry.GetString()?.Trim();
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                normalizedGroup = new[] { text };
            }
            else
            {
                continue;
            }

            var key = string.Join("\u001F", normalizedGroup);
            if (groupKeys.Add(key))
            {
                groups.Add(normalizedGroup);
            }
        }

        return groups.Count == 0 ? null : groups;
    }

    private static void MergeInclusiveGroups(
        ref List<IReadOnlyList<string>>? target,
        IReadOnlyList<IReadOnlyList<string>>? incoming)
    {
        if (incoming is not { Count: > 0 })
        {
            return;
        }

        if (target is null)
        {
            target = new List<IReadOnlyList<string>>(incoming.Count);
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AppendDistinctGroups(incoming, target, seenKeys);
            return;
        }

        target = CombineDisjunctiveGroups(target, incoming);
    }

    private static void MergeExclusiveGroups(
        ref List<IReadOnlyList<string>>? target,
        ref HashSet<string>? seenKeys,
        IReadOnlyList<IReadOnlyList<string>>? incoming)
    {
        if (incoming is not { Count: > 0 })
        {
            return;
        }

        target ??= new List<IReadOnlyList<string>>(incoming.Count);
        seenKeys ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AppendDistinctGroups(incoming, target, seenKeys);
    }

    private static List<IReadOnlyList<string>> CombineDisjunctiveGroups(
        IReadOnlyList<IReadOnlyList<string>> existing,
        IReadOnlyList<IReadOnlyList<string>> incoming)
    {
        var combined = new List<IReadOnlyList<string>>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var left in existing)
        {
            if (left is not { Count: > 0 })
            {
                continue;
            }

            foreach (var right in incoming)
            {
                if (right is not { Count: > 0 })
                {
                    continue;
                }

                var merged = new List<string>(left.Count + right.Count);
                var itemSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in left)
                {
                    if (!string.IsNullOrWhiteSpace(item) && itemSet.Add(item))
                    {
                        merged.Add(item);
                    }
                }

                foreach (var item in right)
                {
                    if (!string.IsNullOrWhiteSpace(item) && itemSet.Add(item))
                    {
                        merged.Add(item);
                    }
                }

                if (merged.Count == 0)
                {
                    continue;
                }

                var key = string.Join("\u001F", merged.OrderBy(static item => item, StringComparer.OrdinalIgnoreCase));
                if (!seenKeys.Add(key))
                {
                    continue;
                }

                if (combined.Count >= MaxCombinedDisjunctiveGroups)
                {
                    var fallback = new List<IReadOnlyList<string>>(existing.Count + incoming.Count);
                    var fallbackKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    AppendDistinctGroups(existing, fallback, fallbackKeys);
                    AppendDistinctGroups(incoming, fallback, fallbackKeys);
                    return fallback;
                }

                combined.Add(merged);
            }
        }

        return combined;
    }

    private static void AppendDistinctGroups(
        IReadOnlyList<IReadOnlyList<string>> source,
        List<IReadOnlyList<string>> target,
        HashSet<string> seenKeys)
    {
        foreach (var group in source)
        {
            if (group is not { Count: > 0 })
            {
                continue;
            }

            var key = string.Join("\u001F", group);
            if (seenKeys.Add(key))
            {
                target.Add(group);
            }
        }
    }
}
