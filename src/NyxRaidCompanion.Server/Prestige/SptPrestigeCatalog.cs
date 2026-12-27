using System;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Prestige;

[Injectable(InjectionType.Singleton)]
public sealed class SptPrestigeCatalog(
    TemplateTable templates,
    PrestigeIconResolver? icons = null,
    HandbookAssetAndPriceCatalog? prices = null,
    HideoutLocaleResolver? hideoutLocale = null,
    SkillDisplayNameResolver? skillDisplayNames = null,
    TaskIndexRewardExtractor? rewardExtractor = null)
{
    private const string RoublesTemplateId = "5449016a4bdc2d6f028b456f";

    internal ProfilePrestigeSummaryDto? Build(
        SelectedPmcProfileResult profile, PmcLiveConditionState state, int level, SptDisplayNameResolver? names)
    {
        if (templates.Prestige?.Elements is not { Count: > 0 } tiers)
        {
            return null;
        }

        // SPT stores tiers in unlock order with no explicit level field.
        var summaries = tiers.Select((tier, index) => new PrestigeTierSummaryDto(
            index + 1, tier.Id, $"Prestige {index + 1}", icons?.GetIconAssetUrl(tier.Id),
            tier.Conditions?.Count(condition => condition is not null) ?? 0,
            tier.Rewards?.Where(reward => reward?.Type is not (null or RewardType.Stub))
                .Select(reward => RewardSummary(reward, names)).ToArray())).ToArray();
        var current = level > 0 && level <= tiers.Count ? summaries[level - 1] : null;
        PrestigeTierDto? next = null;
        if (level >= 0 && level < tiers.Count && tiers[level] is { Id: { } id } tier)
        {
            var conditions = (tier.Conditions ?? []).Where(condition => condition is not null)
                .Select(condition => Evaluate(condition, profile, state, names)).ToArray();
            next = new PrestigeTierDto(level + 1, id, summaries[level].Title, summaries[level].IconUrl,
                conditions, conditions.Count(condition => condition.IsMet), conditions.Length, summaries[level].Rewards);
        }

        return new ProfilePrestigeSummaryDto(level, current?.IconUrl, next, tiers.Count, summaries);
    }

    private PrestigeRewardDto RewardSummary(Reward reward, SptDisplayNameResolver? names)
    {
        var type = reward.Type!.Value.ToString();
        var target = reward.Target;
        var label = type switch
        {
            "Item" when reward.Items?.FirstOrDefault() is { } item => ItemLabel(item.Template.ToString(), names),
            "Skill" => rewardExtractor?.SkillRewardLabel(target) ?? $"{skillDisplayNames?.Resolve(target) ?? target} XP",
            "CustomizationDirect" => target is not null && names?.CustomizationNameOrId(target) is { Length: > 0 } name
                && name != target ? name : "Customization",
            "ExtraDailyQuest" => names?.TryGetGlobalLocaleValue($"{target} Name", out var title) == true ? title : "Extra task",
            "Quest" => "Task",
            _ => type
        };
        return new PrestigeRewardDto(type, label, reward.Value);
    }

    private string ItemLabel(string id, SptDisplayNameResolver? names)
    {
        var label = names?.ItemNameOrTpl(id);
        if (!string.IsNullOrWhiteSpace(label) && label != id) return label;
        return MongoId.IsValidMongoId(id) && templates.Items?.TryGetValue(id, out var item) == true
            ? item.Name ?? id : id;
    }

    private string TaskLabel(string id, SptDisplayNameResolver? names)
    {
        var title = names?.TaskNameOrId(id, null);
        if (!string.IsNullOrWhiteSpace(title) && title != id) return title;
        var key = $"{id} name";
        if (names?.TryGetGlobalLocaleValue(key, out var global) == true && !string.IsNullOrWhiteSpace(global)) return global;
        if (MongoId.IsValidMongoId(id) && templates.Quests?.TryGetValue(id, out var task) == true && task.Localization is { } locales)
        {
            foreach (var locale in new[] { names?.ActiveLocaleCode ?? "en", "en" })
            {
                if (locales.TryGetValue(locale, out var entries) && entries.TryGetValue(key, out var text)
                    && !string.IsNullOrWhiteSpace(text)) return text.Trim();
            }
        }
        return names?.TryGetEnglishGlobalLocaleValue(key, out var english) == true && !string.IsNullOrWhiteSpace(english)
            ? english : id;
    }

    private PrestigeConditionProgressDto Evaluate(
        QuestCondition condition, SelectedPmcProfileResult profile, PmcLiveConditionState state, SptDisplayNameResolver? names)
    {
        var id = condition.Id.ToString();
        var kind = condition.ConditionType ?? condition.Type ?? "Unknown";
        var targets = condition.Target?.List?.ToArray() ?? (condition.Target?.Item is { } item ? [item] : []);
        var target = kind == "HideoutArea" ? condition.AreaType?.ToString() ?? targets.FirstOrDefault() : targets.FirstOrDefault();
        var label = kind switch
        {
            "Quest" when target is not null => TaskLabel(target, names),
            "HasItem" or "Item" when target is not null => ItemLabel(target, names),
            "Skill" when target is not null => skillDisplayNames?.Resolve(target) ?? target,
            "HideoutArea" when Enum.TryParse<HideoutAreas>(target, true, out var area)
                => hideoutLocale?.GetAreaName((int)area) ?? $"Hideout area {(int)area}",
            "Quest" => "Task",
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
                else
                {
                    var matches = kind == "Roubles"
                        ? entry.TemplateId == RoublesTemplateId
                        : targets.Contains(entry.TemplateId, StringComparer.OrdinalIgnoreCase);
                    if (matches) count += entry.StackCount;
                }
            }

            result = TaskLiveProgress.Evaluate(count, required, condition.CompareMethod);
        }
        else
        {
            result = state.Evaluate(kind, new TaskLiveConditionDto(target, required, condition.CompareMethod,
                condition.Status?.Select(status => (int)status).ToArray() ?? [(int)TaskStatus.Success]));
        }

        return new PrestigeConditionProgressDto(id, label, result?.Current ?? 0, result?.Target ?? required,
            result?.IsComplete ?? false);
    }
}
