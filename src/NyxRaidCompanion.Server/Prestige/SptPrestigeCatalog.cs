using System;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Prestige;

[Injectable(InjectionType.Singleton)]
public sealed class SptPrestigeCatalog(
    TemplateTable templates,
    PrestigeIconResolver? icons = null,
    HandbookAssetAndPriceCatalog? prices = null)
{
    internal ProfilePrestigeSummaryDto? Build(
        SelectedPmcProfileResult profile, PmcLiveConditionState state, int level, SptDisplayNameResolver? names)
    {
        if (templates.Prestige?.Elements is not { Count: > 0 } tiers)
        {
            return null;
        }

        // SPT stores tiers in unlock order with no explicit level field.
        var current = level > 0 && level <= tiers.Count ? tiers[level - 1] : null;
        PrestigeTierDto? next = null;
        if (level < tiers.Count && tiers[level] is { Id: { } id } tier)
        {
            var conditions = (tier.Conditions ?? []).Where(c => c is not null)
                .Select(c => Evaluate(c, profile, state, names)).ToArray();
            next = new PrestigeTierDto(level + 1, id, $"Prestige {level + 1}", icons?.GetIconAssetUrl(id),
                conditions, conditions.Count(c => c.IsMet), conditions.Length);
        }

        return new ProfilePrestigeSummaryDto(level, icons?.GetIconAssetUrl(current?.Id), next, tiers.Count);
    }

    private PrestigeConditionProgressDto Evaluate(
        QuestCondition condition, SelectedPmcProfileResult profile, PmcLiveConditionState state, SptDisplayNameResolver? names)
    {
        var id = condition.Id.ToString();
        var kind = condition.ConditionType ?? condition.Type ?? "Unknown";
        var targets = condition.Target?.List?.ToArray() ?? (condition.Target?.Item is { } item ? [item] : []);
        var target = condition.AreaType?.ToString() ?? targets.FirstOrDefault();
        var label = kind switch
        {
            "Quest" when target is not null => names?.TaskNameOrId(target, null) ?? target,
            "HasItem" or "Item" when target is not null => names?.ItemNameOrTpl(target) ?? target,
            "Skill" or "HideoutArea" => target ?? kind,
            _ => kind
        };
        var required = condition.Value ?? 1;
        TaskLiveProgress? result;
        if (kind is "HasItem" or "Item" or "Roubles" or "StashValue")
        {
            var inventory = profile.GetInventory();
            double count = 0;
            foreach (var entry in inventory.Items)
            {
                if (inventory.GetGeneralLocation(entry) != InventoryLocation.Stash
                    || (condition.OnlyFoundInRaid == true && !entry.FoundInRaid))
                {
                    continue;
                }

                if (kind == "StashValue")
                {
                    if (prices?.TryGetItemMetadata(entry.TemplateId, out var metadata) == true)
                    {
                        count += metadata.PriceRub * entry.StackCount;
                    }
                }
                else if (kind == "Roubles" ? entry.TemplateId == "5449016a4bdc2d6f028b456f"
                    : targets.Contains(entry.TemplateId, StringComparer.OrdinalIgnoreCase))
                {
                    count += entry.StackCount;
                }
            }

            result = TaskLiveProgress.Evaluate(count, required, condition.CompareMethod);
        }
        else
        {
            result = state.Evaluate(kind, new TaskLiveConditionDto(target, required, condition.CompareMethod,
                condition.Status?.Select(status => (int)status).ToArray() ?? [4]));
        }

        return new PrestigeConditionProgressDto(id, label, result?.Current ?? 0, result?.Target ?? required,
            result?.IsComplete ?? false);
    }
}
