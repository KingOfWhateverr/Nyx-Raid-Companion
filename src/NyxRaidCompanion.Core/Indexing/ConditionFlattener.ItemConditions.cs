using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Core.Indexing;

public static partial class ConditionFlattener
{
    private static int? ExtractRequiredCount(JsonElement node, string nodeType)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!nodeType.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("FindItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("HasItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("CompletableItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("CollectItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase)
            && !IsPlantItemConditionType(nodeType)
            && !IsUseItemConditionType(nodeType)
            && !nodeType.Equals("Kills", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("TraderLoyalty", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("Skill", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("Level", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("PrestigeLevel", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("HideoutArea", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("SellItemToTrader", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("ExitStatus", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("Shots", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("LocationTrigger", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("SearchAndDestroy", StringComparison.OrdinalIgnoreCase)
            && !nodeType.StartsWith("Arena", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var required = TryGetInt(node, "value")
                       ?? TryGetInt(node, "count")
                       ?? TryGetInt(node, "amount")
                       ?? TryGetInt(node, "loyaltyLevel")
                       ?? TryGetInt(node, "level");

        if (required is null && (IsUseItemConditionType(nodeType)
            || nodeType.Equals("PlaceBeacon", StringComparison.OrdinalIgnoreCase)
            || nodeType.Equals("CompletableItem", StringComparison.OrdinalIgnoreCase)
            || nodeType.Equals("HasItem", StringComparison.OrdinalIgnoreCase)
            || nodeType.Equals("LocationTrigger", StringComparison.OrdinalIgnoreCase)))
        {
            required = 1;
        }

        return required is > 0 ? required : null;
    }

    private static IReadOnlyList<TaskItemRequirementDto>? ExtractItemRequirements(JsonElement node, string nodeType)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // Focus on item hand-in and placement style requirements in AvailableForFinish.
        // These are the required item objectives that the UI aggregates for stash tracking and raid prep.
        //
        // We intentionally treat multi-target lists as a single "choose one" requirement.
        if (!nodeType.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("FindItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("HasItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("CompletableItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("CollectItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase)
            && !IsPlantItemConditionType(nodeType)
            && !IsUseItemConditionType(nodeType))
        {
            return null;
        }

        var targetTpls = ExtractTargetItemTpls(node);
        if (targetTpls.Count == 0)
        {
            return null;
        }

        var qty = TryGetInt(node, "value")
                  ?? TryGetInt(node, "count")
                  ?? TryGetInt(node, "amount")
                  ?? (IsUseItemConditionType(nodeType)
                      || nodeType.Equals("PlaceBeacon", StringComparison.OrdinalIgnoreCase)
                      || nodeType.Equals("CompletableItem", StringComparison.OrdinalIgnoreCase)
                      || nodeType.Equals("HasItem", StringComparison.OrdinalIgnoreCase)
                      ? 1
                      : 0);

        if (qty <= 0)
        {
            return null;
        }

        var fir = TryGetBool(node, "onlyFoundInRaid")
                  ?? TryGetBool(node, "onlyfoundinraid")
                  ?? false;

        var rawDogtagLevel = TryGetInt(node, "dogtagLevel");
        var dogtagLevel = rawDogtagLevel is > 0 ? rawDogtagLevel : null;
        var rawMinDurability = TryGetDouble(node, "minDurability");
        var minDurability = rawMinDurability is > 0 ? rawMinDurability : null;
        var rawMaxDurability = TryGetDouble(node, "maxDurability");
        var maxDurability = rawMaxDurability is >= 0 and < 100 ? rawMaxDurability : null;
        // SPT serializes false for ordinary item conditions. Only true is a meaningful
        // recodable-component constraint in the current task schema.
        bool? isEncoded = TryGetBool(node, "isEncoded") == true ? true : null;

        var match = targetTpls.Count == 1 ? "Exact" : "AnyOf";

        return new[]
        {
            new TaskItemRequirementDto(
                TargetItemTpls: targetTpls,
                TargetItemLabels: null,
                Quantity: qty,
                FoundInRaid: fir,
                TargetMatch: match,
                DogtagLevel: dogtagLevel,
                MinDurability: minDurability,
                MaxDurability: maxDurability,
                IsEncoded: isEncoded)
        };
    }

    private static bool IsUseItemConditionType(string nodeType)
        => nodeType.Equals("UseItem", StringComparison.OrdinalIgnoreCase);

    private static bool IsPlantItemConditionType(string nodeType)
    {
        return nodeType.Equals("Plant", StringComparison.OrdinalIgnoreCase)
            || nodeType.Equals("PlaceBeacon", StringComparison.OrdinalIgnoreCase)
            || nodeType.Equals("LeaveItemAtLocation", StringComparison.OrdinalIgnoreCase)
            || nodeType.Equals("PlaceItem", StringComparison.OrdinalIgnoreCase)
            || nodeType.Equals("LeaveItemAtLocationCondition", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGet(JsonElement obj, string key, out JsonElement v)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            if (obj.TryGetProperty(key, out v))
            {
                return true;
            }

            // PascalCase fallbacks for mixed-schema inputs.
            var alt = key.Length > 0 ? char.ToUpperInvariant(key[0]) + key[1..] : key;
            if (!string.Equals(alt, key, StringComparison.Ordinal) && obj.TryGetProperty(alt, out v))
            {
                return true;
            }
        }

        v = default;
        return false;
    }
    private static IReadOnlyList<string> ExtractTargetItemTpls(JsonElement node)
    {
        if (!TryGet(node, "target", out var target))
        {
            // Some schemas use "item" or "items".
            if (TryGet(node, "item", out var item))
                return ExtractStringList(item);
            if (TryGet(node, "items", out var items))
                return ExtractStringList(items);
            return Array.Empty<string>();
        }

        return ExtractStringList(target);
    }

    private static IReadOnlyList<string> ExtractStringList(JsonElement value)
    {
        var list = new List<string>();

        if (value.ValueKind == JsonValueKind.String)
        {
            var s = value.GetString();
            if (!string.IsNullOrWhiteSpace(s))
                list.Add(s.Trim());
            return list;
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in value.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.String)
                    continue;
                var s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                    list.Add(s.Trim());
            }
            return list;
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            // Common EFT/SPT wrapper for lists: { "IsList": true, "List": ["tpl", ...] }
            if (TryGet(value, "List", out var listVal) && listVal.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in listVal.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.String)
                        continue;
                    var s = el.GetString();
                    if (!string.IsNullOrWhiteSpace(s))
                        list.Add(s.Trim());
                }
                return list;
            }

            // Some wrappers use single keys.
            if (TryGet(value, "id", out var id))
            {
                var s = ExtractScalarString(id);
                if (!string.IsNullOrWhiteSpace(s))
                    list.Add(s.Trim());
                return list;
            }

            if (TryGet(value, "item", out var item))
            {
                var s = ExtractScalarString(item);
                if (!string.IsNullOrWhiteSpace(s))
                    list.Add(s.Trim());
                return list;
            }

            if (TryGet(value, "value", out var v))
            {
                var s = ExtractScalarString(v);
                if (!string.IsNullOrWhiteSpace(s))
                    list.Add(s.Trim());
                return list;
            }
        }

        return list;
    }
}
