using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Skills;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class QuestRewardHandlerContext
{
    private readonly SptDisplayNameResolver _displayNameResolver;
    private readonly TraderLocaleResolver _traderLocale;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SkillDisplayNameResolver _skillDisplayNames;
    private readonly ServerPhraseCatalog? _phraseCatalog;

    public QuestRewardHandlerContext(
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

    public string ActiveLocaleCode
        => _phraseCatalog?.ActiveLocaleCode
            ?? _displayNameResolver?.ActiveLocaleCode
            ?? ServerPhraseCatalog.FallbackLocaleCode;

    public string GetPhrase(string key)
        => ServerPhraseCatalog.Get(ActiveLocaleCode, key);

    public string FormatPhrase(string key, params object?[] args)
        => ServerPhraseCatalog.Format(ActiveLocaleCode, key, args);

    public string ItemNameOrTpl(string itemTpl)
        => _displayNameResolver.ItemNameOrTpl(itemTpl);

    public string CustomizationNameOrId(string customizationId)
        => _displayNameResolver.CustomizationNameOrId(customizationId);

    public string AchievementNameOrId(string achievementId)
        => _displayNameResolver.AchievementNameOrId(achievementId);

    public string ResolveSkillName(string? skillId)
        => _skillDisplayNames.Resolve(skillId);

    public string? TryGetTraderNickname(string? traderId)
    {
        if (string.IsNullOrWhiteSpace(traderId))
        {
            return null;
        }

        return _traderLocale.GetNickname(traderId);
    }

    public string? TryGetHideoutAreaName(int? areaType)
        => areaType.HasValue ? _hideoutLocale.GetAreaName(areaType.Value) : null;

    public string ResolveTraderDisplayName(string? traderId)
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

    public string? ResolveTraderUnlockName(string? traderId)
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

    public string? TryResolveFirstRootItemName(JsonElement reward)
        => TryResolveFirstRootItem(reward).ItemName;

    public (string? ItemTpl, string? ItemName) TryResolveFirstRootItem(JsonElement reward)
    {
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, "items", out var itemsArr) || itemsArr.ValueKind != JsonValueKind.Array)
        {
            return (null, null);
        }

        return TryResolveFirstRootItemFromItems(itemsArr);
    }

    public string? TryResolveFirstRootItemNameFromItems(JsonElement itemsArr)
        => TryResolveFirstRootItemFromItems(itemsArr).ItemName;

    public (string? ItemTpl, string? ItemName) TryResolveFirstRootItemFromItems(JsonElement itemsArr)
    {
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
        var validTpl = SPTarkov.Server.Core.Models.Common.MongoId.IsValidMongoId(trimmedTpl)
            ? trimmedTpl
            : null;
        return (validTpl, ItemNameOrTpl(trimmedTpl));
    }

    public IReadOnlyList<QuestRewardDto> AggregateItemRewards(JsonElement itemsArr)
    {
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
            var label = ItemNameOrTpl(tpl);
            if (byTpl.TryGetValue(tpl, out var existing))
            {
                byTpl[tpl] = (existing.Label, existing.Count + count);
            }
            else
            {
                byTpl[tpl] = (label, count);
            }
        }

        if (byTpl.Count == 0)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var results = new List<QuestRewardDto>(byTpl.Count);
        foreach (var kvp in byTpl)
        {
            results.Add(new QuestRewardDto("Item", kvp.Value.Label, kvp.Value.Count, kvp.Key));
        }

        return results;
    }

    public IReadOnlyList<string> ExtractNotificationPopupSummaries(JsonElement rewards)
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

    public static string FormatNumericValue(double value)
        => value.ToString(value % 1 == 0 ? "0" : "0.##", System.Globalization.CultureInfo.InvariantCulture);

    public static string FormatTraderStandingValue(double value)
    {
        var sign = value >= 0 ? "+" : string.Empty;
        return string.Concat(sign, value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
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
}
