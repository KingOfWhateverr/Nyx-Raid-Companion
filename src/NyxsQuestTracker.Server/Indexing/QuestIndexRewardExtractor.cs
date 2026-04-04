using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Skills;
using NyxsQuestTracker.Server.Traders;
using SPTarkov.DI.Annotations;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable]
public sealed class QuestIndexRewardExtractor
{
    private readonly SptDisplayNameResolver _displayNameResolver;
    private readonly TraderLocaleResolver _traderLocale;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SkillDisplayNameResolver _skillDisplayNames;

    public QuestIndexRewardExtractor(
        SptDisplayNameResolver displayNameResolver,
        TraderLocaleResolver traderLocale,
        HideoutLocaleResolver hideoutLocale,
        SkillDisplayNameResolver skillDisplayNames)
    {
        _displayNameResolver = displayNameResolver;
        _traderLocale = traderLocale;
        _hideoutLocale = hideoutLocale;
        _skillDisplayNames = skillDisplayNames;
    }

    public IReadOnlyList<QuestRewardDto> MergeRewards(params IReadOnlyList<QuestRewardDto>?[] rewardSets)
    {
        if (rewardSets is null || rewardSets.Length == 0)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var totalCount = 0;
        foreach (var rewardSet in rewardSets)
        {
            totalCount += rewardSet?.Count ?? 0;
        }

        if (totalCount == 0)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var merged = new List<QuestRewardDto>(totalCount);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(QuestRewardDto r)
        {
            var key = $"{r.Type}|{r.Label}|{(r.Amount.HasValue ? r.Amount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null")}|{r.SourceItemTpl}";
            if (seen.Add(key))
            {
                merged.Add(r);
            }
        }

        foreach (var rewardSet in rewardSets)
        {
            if (rewardSet is null)
            {
                continue;
            }

            for (var i = 0; i < rewardSet.Count; i++)
            {
                Add(rewardSet[i]);
            }
        }

        return merged;
    }

    public IReadOnlyList<QuestRewardDto> ExtractQuestSuccessRewards(JsonElement questJson, string? traderId)
    {
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(questJson, "rewards", out var rewardsObj) || rewardsObj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(rewardsObj, "Success", out var successArr) || successArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var notificationPopupSummaries = ExtractNotificationPopupSummaries(successArr);
        var results = new List<QuestRewardDto>(8);
        foreach (var reward in successArr.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "type") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(type))
            {
                type = "Unknown";
            }

            if (string.Equals(type, "Experience", StringComparison.OrdinalIgnoreCase))
            {
                var amt = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value") ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "Value");
                results.Add(new QuestRewardDto("Experience", "EXP", amt));
                continue;
            }

            if (string.Equals(type, "TraderStanding", StringComparison.OrdinalIgnoreCase))
            {
                var targetTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target") ?? traderId;
                var nick = !string.IsNullOrWhiteSpace(targetTraderId) ? _traderLocale.GetNickname(targetTraderId) : null;
                var v = QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(reward, "value");
                var label = nick is null ? "Trader Rep" : $"{nick} Rep";
                if (v.HasValue)
                {
                    label = $"{label} {FormatTraderStandingValue(v.Value)}";
                }

                results.Add(new QuestRewardDto("TraderStanding", label, null));
                continue;
            }

            if (string.Equals(type, "Skill", StringComparison.OrdinalIgnoreCase))
            {
                var skillId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
                    ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "skillName");
                var skillName = _skillDisplayNames.Resolve(skillId);
                var amt = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value") ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "Value");
                var label = string.IsNullOrWhiteSpace(skillName) ? "Skill Exp" : $"{skillName} Exp";
                results.Add(new QuestRewardDto("Skill", label, amt));
                continue;
            }

            if (string.Equals(type, "Item", StringComparison.OrdinalIgnoreCase))
            {
                if (QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, "items", out var itemsArr) && itemsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var itemReward in AggregateItemRewards(itemsArr))
                    {
                        results.Add(itemReward);
                    }
                }

                continue;
            }

            if (string.Equals(type, "ProductionScheme", StringComparison.OrdinalIgnoreCase))
            {
                string? productName = null;
                if (QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, "items", out var productionItems) && productionItems.ValueKind == JsonValueKind.Array)
                {
                    var firstRoot = QuestIndexJsonElementReader.EnumerateRootRewardItems(productionItems).FirstOrDefault();
                    if (firstRoot.ValueKind == JsonValueKind.Object)
                    {
                        var tpl = QuestIndexJsonElementReader.TryGetStringIgnoreCase(firstRoot, "_tpl") ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(firstRoot, "tpl");
                        if (!string.IsNullOrWhiteSpace(tpl))
                        {
                            productName = _displayNameResolver.ItemNameOrTpl(tpl);
                        }
                    }
                }

                var areaType = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "traderId")
                    ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "areaType")
                    ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "targetAreaType");
                var areaName = areaType.HasValue ? _hideoutLocale.GetAreaName(areaType.Value) : null;
                var areaLevel = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "loyaltyLevel")
                    ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "requiredLevel")
                    ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "level");

                string label;
                if (!string.IsNullOrWhiteSpace(productName) && !string.IsNullOrWhiteSpace(areaName) && areaLevel.HasValue)
                {
                    label = $"Unlock craft for {productName} at {areaName} level {areaLevel.Value}";
                }
                else if (!string.IsNullOrWhiteSpace(productName) && !string.IsNullOrWhiteSpace(areaName))
                {
                    label = $"Unlock craft for {productName} at {areaName}";
                }
                else if (!string.IsNullOrWhiteSpace(productName))
                {
                    label = $"Unlock craft for {productName}";
                }
                else
                {
                    label = "Craft unlock";
                }

                results.Add(new QuestRewardDto("ProductionScheme", label, null));
                continue;
            }

            if (string.Equals(type, "AssortmentUnlock", StringComparison.OrdinalIgnoreCase))
            {
                string? itemName = null;
                if (QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, "items", out var unlockItems) && unlockItems.ValueKind == JsonValueKind.Array)
                {
                    var firstRoot = QuestIndexJsonElementReader.EnumerateRootRewardItems(unlockItems).FirstOrDefault();
                    if (firstRoot.ValueKind == JsonValueKind.Object)
                    {
                        var tpl = QuestIndexJsonElementReader.TryGetStringIgnoreCase(firstRoot, "_tpl") ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(firstRoot, "tpl");
                        if (!string.IsNullOrWhiteSpace(tpl))
                        {
                            itemName = _displayNameResolver.ItemNameOrTpl(tpl);
                        }
                    }
                }

                var unlockTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
                    ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "targetTraderId")
                    ?? traderId;
                var traderNick = !string.IsNullOrWhiteSpace(unlockTraderId) ? _traderLocale.GetNickname(unlockTraderId) : null;
                var ll = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "loyaltyLevel")
                    ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "loyalty")
                    ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "level");

                string label;
                if (!string.IsNullOrWhiteSpace(itemName) && !string.IsNullOrWhiteSpace(traderNick) && ll.HasValue)
                {
                    label = $"Unlock purchase of {itemName} at {traderNick} LL{ll.Value}";
                }
                else if (!string.IsNullOrWhiteSpace(itemName))
                {
                    label = $"Unlock purchase of {itemName}";
                }
                else
                {
                    label = "Assortment unlock";
                }

                results.Add(new QuestRewardDto("AssortmentUnlock", label, null));
                continue;
            }

            if (string.Equals(type, "CustomizationDirect", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "CustomizationUnlock", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "Customization", StringComparison.OrdinalIgnoreCase))
            {
                var customizationId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
                    ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
                    ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "customizationId")
                    ?? string.Empty;

                string label;
                if (string.IsNullOrWhiteSpace(customizationId))
                {
                    label = "Hideout Customization";
                }
                else
                {
                    var resolvedCustomizationName = _displayNameResolver.CustomizationNameOrId(customizationId);
                    label = string.IsNullOrWhiteSpace(resolvedCustomizationName)
                        ? "Hideout Customization"
                        : $"Hideout Customization: {resolvedCustomizationName}";
                }

                results.Add(new QuestRewardDto("CustomizationDirect", label, null));
                continue;
            }

            if (string.Equals(type, "Achievement", StringComparison.OrdinalIgnoreCase))
            {
                var achievementId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
                    ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
                    ?? string.Empty;
                var achievementName = string.IsNullOrWhiteSpace(achievementId)
                    ? null
                    : _displayNameResolver.AchievementNameOrId(achievementId);
                var label = string.IsNullOrWhiteSpace(achievementName)
                    ? "Unlocks achievement"
                    : $"Unlocks achievement {achievementName}";
                results.Add(new QuestRewardDto("Achievement", label, null));
                continue;
            }

            if (string.Equals(type, "TraderUnlock", StringComparison.OrdinalIgnoreCase))
            {
                var unlockTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
                    ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
                    ?? traderId
                    ?? string.Empty;
                var traderName = string.IsNullOrWhiteSpace(unlockTraderId)
                    ? null
                    : _traderLocale.GetNickname(unlockTraderId);
                if (string.IsNullOrWhiteSpace(traderName) || string.Equals(traderName, unlockTraderId, StringComparison.OrdinalIgnoreCase))
                {
                    traderName = _displayNameResolver.TraderNameOrId(unlockTraderId);
                }

                if (string.Equals(traderName, "caretaker", StringComparison.OrdinalIgnoreCase))
                {
                    traderName = "Lightkeeper";
                }
                else if (string.Equals(traderName, "arena", StringComparison.OrdinalIgnoreCase))
                {
                    traderName = "Ref";
                }
                else if (string.Equals(traderName, "БТР", StringComparison.OrdinalIgnoreCase) || string.Equals(traderName, "BTR", StringComparison.OrdinalIgnoreCase))
                {
                    traderName = "BTR Driver";
                }

                var label = string.IsNullOrWhiteSpace(traderName)
                    ? "Unlocks trader"
                    : $"Unlocks {traderName} as trader";
                results.Add(new QuestRewardDto("TraderUnlock", label, null));
                continue;
            }

            if (string.Equals(type, "TraderStandingRestore", StringComparison.OrdinalIgnoreCase))
            {
                var targetTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
                    ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
                    ?? traderId
                    ?? string.Empty;
                var traderName = ResolveTraderDisplayName(targetTraderId);
                var restoreValue = QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(reward, "value") ?? 0d;
                var valueText = FormatNumericValue(restoreValue);
                var label = $"Restores {traderName} reputation to {valueText} if it is below {valueText} (not currently implemented by the SPT server)";
                results.Add(new QuestRewardDto("TraderStandingRestore", label, null));
                continue;
            }

            if (string.Equals(type, "WebPromoCode", StringComparison.OrdinalIgnoreCase))
            {
                var promoSummary = notificationPopupSummaries.FirstOrDefault(summary => !string.IsNullOrWhiteSpace(summary));
                var label = string.IsNullOrWhiteSpace(promoSummary)
                    ? "Web promo reward (not currently implemented by the SPT server)"
                    : $"{promoSummary} (not currently implemented by the SPT server)";
                results.Add(new QuestRewardDto("WebPromoCode", label, null));
                continue;
            }

            if (string.Equals(type, "NotificationPopup", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fallbackLabel = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
                ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
                ?? type;
            results.Add(new QuestRewardDto(type, fallbackLabel, QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value")));
        }

        return results;
    }

    public IReadOnlyList<QuestRewardDto> ExtractQuestStartedItemRewards(JsonElement questJson)
    {
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(questJson, "rewards", out var rewardsObj) || rewardsObj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(rewardsObj, "Started", out var startedArr) || startedArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var results = new List<QuestRewardDto>(4);
        foreach (var reward in startedArr.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "type") ?? string.Empty;
            if (!string.Equals(type, "Item", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, "items", out var itemsArr) || itemsArr.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var itemReward in AggregateItemRewards(itemsArr))
            {
                results.Add(itemReward);
            }
        }

        return results;
    }

    public IReadOnlyList<QuestRewardDto> ExtractQuestFailRewards(JsonElement questJson, string? traderId)
    {
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(questJson, "rewards", out var rewardsObj) || rewardsObj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(rewardsObj, "Fail", out var failArr) || failArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var results = new List<QuestRewardDto>(4);
        foreach (var reward in failArr.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "type") ?? "Unknown";
            if (string.Equals(type, "Experience", StringComparison.OrdinalIgnoreCase))
            {
                var amt = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value") ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "Value");
                results.Add(new QuestRewardDto("Experience", "EXP", amt));
                continue;
            }

            if (string.Equals(type, "TraderStanding", StringComparison.OrdinalIgnoreCase))
            {
                var targetTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target") ?? traderId;
                var nick = !string.IsNullOrWhiteSpace(targetTraderId) ? _traderLocale.GetNickname(targetTraderId) : null;
                var v = QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(reward, "value");
                var label = nick is null ? "Trader Rep" : $"{nick} Rep";
                if (v.HasValue)
                {
                    label = $"{label} {FormatTraderStandingValue(v.Value)}";
                }

                results.Add(new QuestRewardDto("TraderStanding", label, null));
                continue;
            }

            if (string.Equals(type, "Item", StringComparison.OrdinalIgnoreCase))
            {
                if (QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, "items", out var itemsArr) && itemsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var itemReward in AggregateItemRewards(itemsArr))
                    {
                        results.Add(itemReward);
                    }
                }

                continue;
            }

            var fallbackLabel = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
                ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
                ?? type;
            results.Add(new QuestRewardDto(type, fallbackLabel, QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value")));
        }

        return results;
    }

    public JsonElement SerializeQuest(SptQuest quest, Func<object, JsonElement> serializer)
    {
        return serializer(quest);
    }

    private IReadOnlyList<string> ExtractNotificationPopupSummaries(JsonElement rewards)
    {
        var summaries = new List<string>();
        foreach (var reward in rewards.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "type") ?? string.Empty;
            if (!string.Equals(type, "NotificationPopup", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var messageId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "message");
            var summary = TryResolveNotificationPopupSummary(messageId);
            if (!string.IsNullOrWhiteSpace(summary))
            {
                summaries.Add(summary);
            }
        }

        return summaries;
    }

    private string? TryResolveNotificationPopupSummary(string? messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId))
        {
            return null;
        }

        foreach (var key in new[]
                 {
                     $"{messageId} Name",
                     $"{messageId} name",
                     messageId,
                 })
        {
            if (_displayNameResolver.TryGetGlobalLocaleValue(key, out var value)
                && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private string ResolveTraderDisplayName(string? traderId)
    {
        if (string.IsNullOrWhiteSpace(traderId))
        {
            return "the trader";
        }

        var nickname = _traderLocale.GetNickname(traderId);
        if (!string.IsNullOrWhiteSpace(nickname) && !string.Equals(nickname, traderId, StringComparison.OrdinalIgnoreCase))
        {
            return nickname;
        }

        return _displayNameResolver.TraderNameOrId(traderId);
    }

    private static string FormatNumericValue(double value)
        => value.ToString(value % 1 == 0 ? "0" : "0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static string FormatTraderStandingValue(double value)
    {
        var sign = value >= 0 ? "+" : string.Empty;
        return string.Concat(sign, value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
    }

    private IEnumerable<QuestRewardDto> AggregateItemRewards(JsonElement itemsArr)
    {
        var byTpl = new Dictionary<string, (string Label, int Count)>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in QuestIndexJsonElementReader.EnumerateRootRewardItems(itemsArr))
        {
            var tpl = QuestIndexJsonElementReader.TryGetStringIgnoreCase(item, "_tpl") ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(item, "tpl") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(tpl))
            {
                continue;
            }

            var count = QuestIndexJsonElementReader.TryGetStackObjectsCount(item) ?? 1;
            var label = _displayNameResolver.ItemNameOrTpl(tpl);
            if (byTpl.TryGetValue(tpl, out var existing))
            {
                byTpl[tpl] = (existing.Label, existing.Count + count);
            }
            else
            {
                byTpl[tpl] = (label, count);
            }
        }

        foreach (var kvp in byTpl)
        {
            yield return new QuestRewardDto("Item", kvp.Value.Label, kvp.Value.Count, kvp.Key);
        }
    }
}
