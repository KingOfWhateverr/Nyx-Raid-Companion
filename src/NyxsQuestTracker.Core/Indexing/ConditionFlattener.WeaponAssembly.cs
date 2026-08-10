using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Core.Indexing;

public static partial class ConditionFlattener
{
    private static QuestWeaponAssemblyRequirementDto? ExtractWeaponAssemblyRequirement(
        JsonElement node,
        string nodeType)
    {
        if (!nodeType.Equals("WeaponAssembly", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return new QuestWeaponAssemblyRequirementDto(
            TargetItemTpls: ReadStringList(node, "target"),
            ContainsItemTpls: ReadStringList(node, "containsItems"),
            RequiredCategoryIds: ReadStringList(node, "hasItemFromCategory"),
            Durability: ReadComparison(node, "durability"),
            Ergonomics: ReadComparison(node, "ergonomics"),
            Recoil: ReadComparison(node, "recoil"),
            MagazineCapacity: ReadComparison(node, "magazineCapacity"),
            Weight: ReadComparison(node, "weight"),
            Width: ReadComparison(node, "width"),
            Height: ReadComparison(node, "height"),
            BaseAccuracy: ReadComparison(node, "baseAccuracy"),
            EffectiveDistance: ReadComparison(node, "effectiveDistance"),
            MuzzleVelocity: ReadComparison(node, "muzzleVelocity"),
            EmptyTacticalSlot: ReadComparison(node, "emptyTacticalSlot"));
    }

    private static IReadOnlyList<string> ReadStringList(JsonElement node, string propertyName)
    {
        return TryGet(node, propertyName, out var value)
            ? ExtractStringList(value)
            : Array.Empty<string>();
    }

    private static QuestNumericComparisonDto? ReadComparison(JsonElement node, string propertyName)
    {
        if (!TryGet(node, propertyName, out var comparison) || comparison.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var compareMethod = TryGetString(comparison, "compareMethod");
        var value = TryGetDouble(comparison, "value");
        return string.IsNullOrWhiteSpace(compareMethod) || !value.HasValue
            ? null
            : new QuestNumericComparisonDto(compareMethod.Trim(), value.Value);
    }
}
