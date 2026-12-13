using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxRaidCompanion.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class QuestIndexRewardExtractor
{
    private enum RewardExtractionMode
    {
        Success,
        StartedItems,
        StartedUnlocks,
        Fail,
    }

    private readonly SptDisplayNameResolver _displayNameResolver;
    private readonly TraderLocaleResolver _traderLocale;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SkillDisplayNameResolver _skillDisplayNames;
    private readonly ServerPhraseCatalog? _phraseCatalog;

    public QuestIndexRewardExtractor(
        SptDisplayNameResolver displayNameResolver,
        TraderLocaleResolver traderLocale,
        HideoutLocaleResolver hideoutLocale,
        SkillDisplayNameResolver skillDisplayNames,
        ServerPhraseCatalog? phraseCatalog = null)
    {
        _displayNameResolver = displayNameResolver;
        _traderLocale = traderLocale;
        _hideoutLocale = hideoutLocale;
        _skillDisplayNames = skillDisplayNames;
        _phraseCatalog = phraseCatalog;
    }

    private string ActiveLocaleCode
        => _phraseCatalog?.ActiveLocaleCode
            ?? _displayNameResolver?.ActiveLocaleCode
            ?? ServerPhraseCatalog.FallbackLocaleCode;

    private string GetPhrase(string key)
        => ServerPhraseCatalog.Get(ActiveLocaleCode, key);

    private string FormatPhrase(string key, params object?[] args)
        => ServerPhraseCatalog.Format(ActiveLocaleCode, key, args);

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
        var unlockIndexByBaseKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        void Add(QuestRewardDto r)
        {
            var labelForKey = NormalizeUnlockLabelForDedupe(r.Type, r.Label);
            var amountKey = r.Amount.HasValue ? r.Amount.Value.ToString(CultureInfo.InvariantCulture) : "null";
            var baseKey = $"{r.Type}|{labelForKey}|{amountKey}";
            var key = $"{baseKey}|{r.SourceItemTpl}";

            if (string.Equals(r.Type, "AssortmentUnlock", StringComparison.OrdinalIgnoreCase)
                || string.Equals(r.Type, "ProductionScheme", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(r.SourceItemTpl))
                {
                    if (unlockIndexByBaseKey.ContainsKey(baseKey))
                    {
                        return;
                    }
                }
                else if (unlockIndexByBaseKey.TryGetValue(baseKey, out var existingIdx))
                {
                    var existing = merged[existingIdx];
                    if (string.IsNullOrWhiteSpace(existing.SourceItemTpl))
                    {
                        merged[existingIdx] = existing with { SourceItemTpl = r.SourceItemTpl };
                        seen.Add(key);
                        return;
                    }
                }
            }

            if (seen.Add(key))
            {
                unlockIndexByBaseKey.TryAdd(baseKey, merged.Count);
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
        => ExtractRewards(questJson, rewardBucketName: "Success", traderId, RewardExtractionMode.Success, includeNotificationPopupSummaries: true);

    public IReadOnlyList<QuestRewardDto> ExtractQuestStartedItemRewards(JsonElement questJson)
        => ExtractRewards(questJson, rewardBucketName: "Started", traderId: null, RewardExtractionMode.StartedItems, includeNotificationPopupSummaries: false);

    public IReadOnlyList<QuestRewardDto> ExtractQuestStartedUnlockRewards(JsonElement questJson, string? traderId)
    {
        var extracted = ExtractRewards(
            questJson,
            rewardBucketName: "Started",
            traderId: traderId,
            RewardExtractionMode.StartedUnlocks,
            includeNotificationPopupSummaries: false);

        if (extracted.Count == 0)
        {
            return extracted;
        }

        var staged = new QuestRewardDto[extracted.Count];
        for (var i = 0; i < extracted.Count; i++)
        {
            staged[i] = extracted[i] with { Stage = "Started" };
        }

        return staged;
    }

    public IReadOnlyList<QuestRewardDto> ExtractQuestFailRewards(JsonElement questJson, string? traderId)
        => ExtractRewards(questJson, rewardBucketName: "Fail", traderId, RewardExtractionMode.Fail, includeNotificationPopupSummaries: false);

    public IReadOnlyList<QuestRewardDto> ExtractRewardArray(JsonElement rewardArr, string? traderId = null)
        => ExtractRewardsFromArray(rewardArr, traderId, RewardExtractionMode.Success, includeNotificationPopupSummaries: true);

    public JsonElement SerializeQuest(SptQuest quest, Func<object, JsonElement> serializer)
        => serializer(quest);

    internal static string ResolvePocketsLabel(string? target, Func<string, string?> resolveItemName, string? localeCode = null)
    {
        var fallback = ServerPhraseCatalog.Get(localeCode, "reward.pockets_fallback");
        if (string.IsNullOrWhiteSpace(target))
        {
            return fallback;
        }

        var trimmed = target.Trim();
        var resolved = resolveItemName(trimmed);
        return string.IsNullOrWhiteSpace(resolved)
            || string.Equals(resolved.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(resolved.Trim(), "Pockets", StringComparison.OrdinalIgnoreCase)
            ? fallback
            : resolved.Trim();
    }

    private static string? NormalizeUnlockLabelForDedupe(string? rewardType, string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return label;
        }

        if ((string.Equals(rewardType, "AssortmentUnlock", StringComparison.OrdinalIgnoreCase)
             || string.Equals(rewardType, "ProductionScheme", StringComparison.OrdinalIgnoreCase))
            && label.EndsWith(" (On Accept)", StringComparison.OrdinalIgnoreCase))
        {
            return label[..^" (On Accept)".Length];
        }

        return label;
    }

    private IReadOnlyList<QuestRewardDto> ExtractRewards(
        JsonElement questJson,
        string rewardBucketName,
        string? traderId,
        RewardExtractionMode mode,
        bool includeNotificationPopupSummaries)
    {
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(questJson, "rewards", out var rewardsObj)
            || rewardsObj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(rewardsObj, rewardBucketName, out var rewardArr)
            || rewardArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        return ExtractRewardsFromArray(rewardArr, traderId, mode, includeNotificationPopupSummaries);
    }

    private IReadOnlyList<QuestRewardDto> ExtractRewardsFromArray(
        JsonElement rewardArr,
        string? traderId,
        RewardExtractionMode mode,
        bool includeNotificationPopupSummaries)
    {
        if (rewardArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var popupSummaries = includeNotificationPopupSummaries
            ? ExtractNotificationPopupSummaries(rewardArr)
            : Array.Empty<string>();

        var results = new List<QuestRewardDto>(Math.Max(4, rewardArr.GetArrayLength()));
        foreach (var reward in rewardArr.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var rewardType = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "type") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rewardType))
            {
                rewardType = "Unknown";
            }

            AppendReward(results, reward, rewardType, traderId, mode, popupSummaries);
        }

        return results;
    }

    private void AppendReward(
        ICollection<QuestRewardDto> results,
        JsonElement reward,
        string rewardType,
        string? defaultTraderId,
        RewardExtractionMode mode,
        IReadOnlyList<string> popupSummaries)
    {
        if (mode == RewardExtractionMode.StartedItems)
        {
            if (rewardType.Equals("Item", StringComparison.OrdinalIgnoreCase))
            {
                AddItemRewards(results, reward);
            }

            return;
        }

        if (mode == RewardExtractionMode.StartedUnlocks)
        {
            if (rewardType.Equals("AssortmentUnlock", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(BuildAssortmentUnlockReward(reward, defaultTraderId));
            }
            else if (rewardType.Equals("ProductionScheme", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(BuildProductionSchemeReward(reward));
            }

            return;
        }

        if (mode == RewardExtractionMode.Fail)
        {
            if (rewardType.Equals("Experience", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(BuildExperienceReward(reward));
            }
            else if (rewardType.Equals("TraderStanding", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(BuildTraderStandingReward(reward, defaultTraderId));
            }
            else if (rewardType.Equals("Item", StringComparison.OrdinalIgnoreCase))
            {
                AddItemRewards(results, reward);
            }
            else
            {
                results.Add(BuildFallbackReward(reward));
            }

            return;
        }

        switch (rewardType.ToLowerInvariant())
        {
            case "experience":
                results.Add(BuildExperienceReward(reward));
                break;
            case "traderstanding":
                results.Add(BuildTraderStandingReward(reward, defaultTraderId));
                break;
            case "skill":
                results.Add(BuildSkillReward(reward));
                break;
            case "item":
                AddItemRewards(results, reward);
                break;
            case "productionscheme":
                results.Add(BuildProductionSchemeReward(reward));
                break;
            case "assortmentunlock":
                results.Add(BuildAssortmentUnlockReward(reward, defaultTraderId));
                break;
            case "traderunlock":
                results.Add(BuildTraderUnlockReward(reward, defaultTraderId));
                break;
            case "customizationdirect":
            case "customizationunlock":
            case "customization":
                results.Add(BuildCustomizationReward(reward));
                break;
            case "achievement":
                results.Add(BuildAchievementReward(reward));
                break;
            case "traderstandingrestore":
                results.Add(BuildTraderStandingRestoreReward(reward, defaultTraderId));
                break;
            case "webpromocode":
                results.Add(BuildWebPromoCodeReward(popupSummaries));
                break;
            case "notificationpopup":
                break;
            case "pockets":
                results.Add(BuildPocketsReward(reward));
                break;
            default:
                results.Add(BuildFallbackReward(reward));
                break;
        }
    }

    private QuestRewardDto BuildExperienceReward(JsonElement reward)
    {
        var amount = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "Value");
        return new QuestRewardDto("Experience", GetPhrase("reward.experience"), amount);
    }

    private QuestRewardDto BuildTraderStandingReward(JsonElement reward, string? defaultTraderId)
    {
        var targetTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target") ?? defaultTraderId;
        var traderNickname = TryGetTraderNickname(targetTraderId);
        var value = QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(reward, "value");
        var label = traderNickname is null
            ? GetPhrase("reward.trader_rep_fallback")
            : FormatPhrase("reward.trader_rep_named", traderNickname);
        if (value.HasValue)
        {
            label = $"{label} {FormatTraderStandingValue(value.Value)}";
        }

        return new QuestRewardDto(
            "TraderStanding",
            label,
            null,
            targetTraderId: string.IsNullOrWhiteSpace(targetTraderId) ? null : targetTraderId.Trim(),
            standingDelta: value);
    }

    private QuestRewardDto BuildTraderStandingRestoreReward(JsonElement reward, string? defaultTraderId)
    {
        var targetTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
            ?? defaultTraderId
            ?? string.Empty;
        var traderName = ResolveTraderDisplayName(targetTraderId);
        var rawValue = QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(reward, "value");
        var restoreValue = rawValue ?? 0d;
        var valueText = FormatNumericValue(restoreValue);
        var label = FormatPhrase("reward.trader_standing_restore", traderName, valueText);
        return new QuestRewardDto(
            "TraderStandingRestore",
            label,
            null,
            targetTraderId: string.IsNullOrWhiteSpace(targetTraderId) ? null : targetTraderId.Trim(),
            standingDelta: rawValue);
    }

    private QuestRewardDto BuildSkillReward(JsonElement reward)
    {
        var skillId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "skillName");
        var skillName = _skillDisplayNames.Resolve(skillId);
        var amount = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "Value");
        var label = string.IsNullOrWhiteSpace(skillName)
            ? GetPhrase("reward.skill_exp_fallback")
            : FormatPhrase("reward.skill_exp_named", skillName);
        return new QuestRewardDto("Skill", label, amount);
    }

    private void AddItemRewards(ICollection<QuestRewardDto> results, JsonElement reward)
    {
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, "items", out var itemsArr)
            || itemsArr.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var byTpl = new Dictionary<string, (string Label, int Count)>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in QuestIndexJsonElementReader.EnumerateRootRewardItems(itemsArr))
        {
            var tpl = QuestIndexJsonElementReader.TryGetStringIgnoreCase(item, "_tpl")
                ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(item, "tpl")
                ?? string.Empty;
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
            results.Add(new QuestRewardDto("Item", kvp.Value.Label, kvp.Value.Count, kvp.Key));
        }
    }

    private QuestRewardDto BuildProductionSchemeReward(JsonElement reward)
    {
        var (productTpl, productName) = TryResolveFirstRootItem(reward);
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
            label = FormatPhrase("reward.production_unlock_full", productName, areaName, areaLevel.Value);
        }
        else if (!string.IsNullOrWhiteSpace(productName) && !string.IsNullOrWhiteSpace(areaName))
        {
            label = FormatPhrase("reward.production_unlock_area", productName, areaName);
        }
        else if (!string.IsNullOrWhiteSpace(productName))
        {
            label = FormatPhrase("reward.production_unlock_item", productName);
        }
        else
        {
            label = GetPhrase("reward.production_unlock_fallback");
        }

        return new QuestRewardDto("ProductionScheme", label, null, sourceItemTpl: productTpl);
    }

    private QuestRewardDto BuildAssortmentUnlockReward(JsonElement reward, string? defaultTraderId)
    {
        var (itemTpl, itemName) = TryResolveFirstRootItem(reward);
        var unlockTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "targetTraderId")
            ?? defaultTraderId;
        var traderNickname = TryGetTraderNickname(unlockTraderId);
        var loyaltyLevel = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "loyaltyLevel")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "loyalty")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "level");

        string label;
        if (!string.IsNullOrWhiteSpace(itemName) && !string.IsNullOrWhiteSpace(traderNickname) && loyaltyLevel.HasValue)
        {
            label = FormatPhrase("reward.assortment_unlock_full", itemName, traderNickname, loyaltyLevel.Value);
        }
        else if (!string.IsNullOrWhiteSpace(itemName))
        {
            label = FormatPhrase("reward.assortment_unlock_item", itemName);
        }
        else
        {
            label = GetPhrase("reward.assortment_unlock_fallback");
        }

        return new QuestRewardDto("AssortmentUnlock", label, null, sourceItemTpl: itemTpl);
    }

    private QuestRewardDto BuildTraderUnlockReward(JsonElement reward, string? defaultTraderId)
    {
        var unlockTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
            ?? defaultTraderId;
        var traderName = ResolveTraderUnlockName(unlockTraderId);
        var label = string.IsNullOrWhiteSpace(traderName)
            ? GetPhrase("reward.trader_unlock_fallback")
            : FormatPhrase("reward.trader_unlock_named", traderName);
        var normalizedTraderId = string.IsNullOrWhiteSpace(unlockTraderId) ? null : unlockTraderId.Trim();
        return new QuestRewardDto("TraderUnlock", label, null, targetTraderId: normalizedTraderId);
    }

    private QuestRewardDto BuildCustomizationReward(JsonElement reward)
    {
        var customizationId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "customizationId")
            ?? string.Empty;

        string label;
        if (string.IsNullOrWhiteSpace(customizationId))
        {
            label = GetPhrase("reward.customization_fallback");
        }
        else
        {
            var resolvedCustomizationName = _displayNameResolver.CustomizationNameOrId(customizationId);
            label = string.IsNullOrWhiteSpace(resolvedCustomizationName)
                ? GetPhrase("reward.customization_fallback")
                : FormatPhrase("reward.customization_named", resolvedCustomizationName);
        }

        return new QuestRewardDto("CustomizationDirect", label, null);
    }

    private QuestRewardDto BuildAchievementReward(JsonElement reward)
    {
        var achievementId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
            ?? string.Empty;
        var achievementName = string.IsNullOrWhiteSpace(achievementId)
            ? null
            : _displayNameResolver.AchievementNameOrId(achievementId);
        var label = string.IsNullOrWhiteSpace(achievementName)
            ? GetPhrase("reward.achievement_fallback")
            : FormatPhrase("reward.achievement_named", achievementName);
        return new QuestRewardDto("Achievement", label, null);
    }

    private QuestRewardDto BuildWebPromoCodeReward(IReadOnlyList<string> popupSummaries)
    {
        string? promoSummary = null;
        for (var i = 0; i < popupSummaries.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(popupSummaries[i]))
            {
                promoSummary = popupSummaries[i];
                break;
            }
        }

        var label = string.IsNullOrWhiteSpace(promoSummary)
            ? GetPhrase("reward.web_promo_fallback")
            : FormatPhrase("reward.web_promo_named", promoSummary);
        return new QuestRewardDto("WebPromoCode", label, null);
    }

    private QuestRewardDto BuildPocketsReward(JsonElement reward)
    {
        var target = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id");
        var label = ResolvePocketsLabel(target, _displayNameResolver.ItemNameOrTpl, ActiveLocaleCode);
        return new QuestRewardDto("Pockets", label, null);
    }

    private static QuestRewardDto BuildFallbackReward(JsonElement reward)
    {
        var type = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "type") ?? "Unknown";
        var label = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
            ?? type;
        var amount = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value");
        return new QuestRewardDto(type, label, amount);
    }

    private string? TryGetTraderNickname(string? traderId)
        => string.IsNullOrWhiteSpace(traderId) ? null : _traderLocale.GetNickname(traderId);

    private string ResolveTraderDisplayName(string? traderId)
    {
        if (string.IsNullOrWhiteSpace(traderId))
        {
            return GetPhrase("reward.the_trader_fallback");
        }

        var nickname = _traderLocale.GetNickname(traderId);
        if (!string.IsNullOrWhiteSpace(nickname) && !string.Equals(nickname, traderId, StringComparison.OrdinalIgnoreCase))
        {
            return nickname;
        }

        return _displayNameResolver.TraderNameOrId(traderId);
    }

    private string? ResolveTraderUnlockName(string? traderId)
    {
        if (string.IsNullOrWhiteSpace(traderId))
        {
            return null;
        }

        var traderName = TryGetTraderNickname(traderId);
        if (string.IsNullOrWhiteSpace(traderName) || string.Equals(traderName, traderId, StringComparison.OrdinalIgnoreCase))
        {
            traderName = _displayNameResolver.TraderNameOrId(traderId);
        }

        return string.IsNullOrWhiteSpace(traderName)
            ? traderName
            : TraderLocaleResolver.NormalizeSpecialNickname(traderName, ActiveLocaleCode);
    }

    private (string? ItemTpl, string? ItemName) TryResolveFirstRootItem(JsonElement reward)
    {
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, "items", out var itemsArr)
            || itemsArr.ValueKind != JsonValueKind.Array)
        {
            return (null, null);
        }

        var firstRoot = QuestIndexJsonElementReader.EnumerateRootRewardItems(itemsArr).FirstOrDefault();
        if (firstRoot.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        var tpl = QuestIndexJsonElementReader.TryGetStringIgnoreCase(firstRoot, "_tpl")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(firstRoot, "tpl");
        if (string.IsNullOrWhiteSpace(tpl))
        {
            return (null, null);
        }

        var trimmedTpl = tpl.Trim();
        var validTpl = MongoId.IsValidMongoId(trimmedTpl) ? trimmedTpl : null;
        return (validTpl, _displayNameResolver.ItemNameOrTpl(trimmedTpl));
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

    private static string FormatNumericValue(double value)
        => value.ToString(value % 1 == 0 ? "0" : "0.##", CultureInfo.InvariantCulture);

    private static string FormatTraderStandingValue(double value)
    {
        var sign = value >= 0 ? "+" : string.Empty;
        return string.Concat(sign, value.ToString("0.00", CultureInfo.InvariantCulture));
    }
}
