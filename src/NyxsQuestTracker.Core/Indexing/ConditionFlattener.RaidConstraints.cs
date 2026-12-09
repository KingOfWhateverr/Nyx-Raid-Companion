using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Core.Indexing;

public static partial class ConditionFlattener
{
    private static QuestRaidConstraintsDto? ExtractStandaloneRaidConstraints(JsonElement node, string nodeType)
    {
        if (!nodeType.Equals("Kills", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("Shots", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("Equipment", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return ExtractRaidConstraintsFromNode(node);
    }

    private static QuestRaidConstraintsDto? ExtractCounterCreatorRaidConstraints(IReadOnlyList<JsonElement> children)
    {
        int? daytimeFrom = null;
        int? daytimeTo = null;
        List<string>? weaponTpls = null;
        HashSet<string>? weaponTplSet = null;
        List<IReadOnlyList<string>>? weaponModGroups = null;
        HashSet<string>? weaponModGroupKeys = null;
        List<IReadOnlyList<string>>? equipmentGroups = null;
        HashSet<string>? equipmentGroupKeys = null;
        QuestNumericComparisonDto? distance = null;

        for (var i = 0; i < children.Count; i++)
        {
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

            if (extracted.WeaponModGroups is { Count: > 0 })
            {
                weaponModGroups ??= new List<IReadOnlyList<string>>(extracted.WeaponModGroups.Count);
                weaponModGroupKeys ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                AppendDistinctGroups(extracted.WeaponModGroups, weaponModGroups, weaponModGroupKeys);
            }

            if (extracted.EquipmentGroups is { Count: > 0 })
            {
                equipmentGroups ??= new List<IReadOnlyList<string>>(extracted.EquipmentGroups.Count);
                equipmentGroupKeys ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                AppendDistinctGroups(extracted.EquipmentGroups, equipmentGroups, equipmentGroupKeys);
            }

            distance ??= extracted.Distance;
        }

        return BuildRaidConstraintsOrNull(
            daytimeFrom,
            daytimeTo,
            weaponTpls,
            weaponModGroups,
            equipmentGroups,
            distance);
    }

    private static QuestRaidConstraintsDto? ExtractRaidConstraintsFromNode(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var (daytimeFrom, daytimeTo) = ReadDaytimeRange(node);
        var weaponTpls = ReadDistinctStringList(node, "weapon");
        var weaponModGroups = ReadNestedStringGroups(node, "weaponModsInclusive");
        var equipmentGroups = ReadNestedStringGroups(node, "equipmentInclusive");
        var rawDistance = ReadComparison(node, "distance");
        var distance = rawDistance is { Value: > 0 } ? rawDistance : null;

        return BuildRaidConstraintsOrNull(
            daytimeFrom,
            daytimeTo,
            weaponTpls,
            weaponModGroups,
            equipmentGroups,
            distance);
    }

    private static QuestRaidConstraintsDto? BuildRaidConstraintsOrNull(
        int? daytimeFrom,
        int? daytimeTo,
        IReadOnlyList<string>? weaponTpls,
        IReadOnlyList<IReadOnlyList<string>>? weaponModGroups,
        IReadOnlyList<IReadOnlyList<string>>? equipmentGroups,
        QuestNumericComparisonDto? distance)
    {
        if (daytimeFrom is null
            && daytimeTo is null
            && weaponTpls is not { Count: > 0 }
            && weaponModGroups is not { Count: > 0 }
            && equipmentGroups is not { Count: > 0 }
            && distance is null)
        {
            return null;
        }

        return new QuestRaidConstraintsDto(
            DaytimeFrom: daytimeFrom,
            DaytimeTo: daytimeTo,
            WeaponTpls: weaponTpls is { Count: > 0 } ? weaponTpls : null,
            WeaponModGroups: weaponModGroups is { Count: > 0 } ? weaponModGroups : null,
            EquipmentGroups: equipmentGroups is { Count: > 0 } ? equipmentGroups : null,
            Distance: distance);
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

        var raw = ExtractStringList(value);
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
