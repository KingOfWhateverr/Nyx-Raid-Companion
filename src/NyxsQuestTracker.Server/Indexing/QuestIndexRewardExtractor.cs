using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Indexing.Rewards;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Skills;
using SPTarkov.DI.Annotations;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class QuestIndexRewardExtractor
{
    private readonly IReadOnlyList<IQuestRewardHandler> _successHandlers;
    private readonly IReadOnlyList<IQuestRewardHandler> _startedHandlers;
    private readonly IReadOnlyList<IQuestRewardHandler> _startedUnlockHandlers;
    private readonly IReadOnlyList<IQuestRewardHandler> _failHandlers;
    private readonly QuestRewardHandlerContext _handlerContext;

    public QuestIndexRewardExtractor(
        SptDisplayNameResolver displayNameResolver,
        TraderLocaleResolver traderLocale,
        HideoutLocaleResolver hideoutLocale,
        SkillDisplayNameResolver skillDisplayNames,
        ServerPhraseCatalog? phraseCatalog = null)
    {
        _handlerContext = new QuestRewardHandlerContext(
            displayNameResolver,
            traderLocale,
            hideoutLocale,
            skillDisplayNames,
            phraseCatalog);

        var experienceHandler = new ExperienceRewardHandler();
        var traderStandingHandler = new TraderStandingRewardHandler();
        var skillHandler = new SkillRewardHandler();
        var itemHandler = new ItemRewardHandler();
        var productionSchemeHandler = new ProductionSchemeRewardHandler();
        var assortmentUnlockHandler = new AssortmentUnlockRewardHandler();
        var traderUnlockHandler = new TraderUnlockRewardHandler();
        var customizationHandler = new CustomizationRewardHandler();
        var achievementHandler = new AchievementRewardHandler();
        var traderStandingRestoreHandler = new TraderStandingRestoreRewardHandler();
        var webPromoCodeHandler = new WebPromoCodeRewardHandler();
        var notificationPopupHandler = new NotificationPopupRewardHandler();
        var pocketsHandler = new PocketsRewardHandler();
        var fallbackHandler = new FallbackRewardHandler();

        _successHandlers = new IQuestRewardHandler[]
        {
            experienceHandler,
            traderStandingHandler,
            skillHandler,
            itemHandler,
            productionSchemeHandler,
            assortmentUnlockHandler,
            traderUnlockHandler,
            customizationHandler,
            achievementHandler,
            traderStandingRestoreHandler,
            webPromoCodeHandler,
            notificationPopupHandler,
            pocketsHandler,
            fallbackHandler,
        };

        _startedHandlers = new IQuestRewardHandler[]
        {
            itemHandler,
        };

        _startedUnlockHandlers = new IQuestRewardHandler[]
        {
            assortmentUnlockHandler,
            productionSchemeHandler,
        };

        _failHandlers = new IQuestRewardHandler[]
        {
            experienceHandler,
            traderStandingHandler,
            itemHandler,
            fallbackHandler,
        };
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
        var unlockIndexByBaseKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        void Add(QuestRewardDto r)
        {
            var labelForKey = NormalizeUnlockLabelForDedupe(r.Type, r.Label);
            var amountKey = r.Amount.HasValue ? r.Amount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null";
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
        => ExtractRewards(questJson, rewardBucketName: "Success", traderId, _successHandlers, includeNotificationPopupSummaries: true);

    public IReadOnlyList<QuestRewardDto> ExtractQuestStartedItemRewards(JsonElement questJson)
        => ExtractRewards(questJson, rewardBucketName: "Started", traderId: null, _startedHandlers, includeNotificationPopupSummaries: false);

    public IReadOnlyList<QuestRewardDto> ExtractQuestStartedUnlockRewards(JsonElement questJson, string? traderId)
    {
        var extracted = ExtractRewards(
            questJson,
            rewardBucketName: "Started",
            traderId: traderId,
            _startedUnlockHandlers,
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

    private static string? NormalizeUnlockLabelForDedupe(string? rewardType, string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return label;
        }

        if ((string.Equals(rewardType, "AssortmentUnlock", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(rewardType, "ProductionScheme", StringComparison.OrdinalIgnoreCase)) &&
            label.EndsWith(" (On Accept)", StringComparison.OrdinalIgnoreCase))
        {
            return label[..^" (On Accept)".Length];
        }

        return label;
    }

    public IReadOnlyList<QuestRewardDto> ExtractQuestFailRewards(JsonElement questJson, string? traderId)
        => ExtractRewards(questJson, rewardBucketName: "Fail", traderId, _failHandlers, includeNotificationPopupSummaries: false);

    public IReadOnlyList<QuestRewardDto> ExtractRewardArray(JsonElement rewardArr, string? traderId = null)
        => ExtractRewardsFromArray(rewardArr, traderId, _successHandlers, includeNotificationPopupSummaries: true);

    public JsonElement SerializeQuest(SptQuest quest, Func<object, JsonElement> serializer)
    {
        return serializer(quest);
    }

    private IReadOnlyList<QuestRewardDto> ExtractRewards(
        JsonElement questJson,
        string rewardBucketName,
        string? traderId,
        IReadOnlyList<IQuestRewardHandler> handlers,
        bool includeNotificationPopupSummaries)
    {
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(questJson, "rewards", out var rewardsObj) || rewardsObj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(rewardsObj, rewardBucketName, out var rewardArr) || rewardArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        return ExtractRewardsFromArray(rewardArr, traderId, handlers, includeNotificationPopupSummaries);
    }

    private IReadOnlyList<QuestRewardDto> ExtractRewardsFromArray(
        JsonElement rewardArr,
        string? traderId,
        IReadOnlyList<IQuestRewardHandler> handlers,
        bool includeNotificationPopupSummaries)
    {
        if (rewardArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var extractionContext = new QuestRewardExtractionContext(
            _handlerContext,
            traderId,
            includeNotificationPopupSummaries
                ? _handlerContext.ExtractNotificationPopupSummaries(rewardArr)
                : Array.Empty<string>());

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

            AppendHandledRewards(results, reward, rewardType, extractionContext, handlers);
        }

        return results;
    }

    private static void AppendHandledRewards(
        ICollection<QuestRewardDto> results,
        JsonElement reward,
        string rewardType,
        QuestRewardExtractionContext context,
        IReadOnlyList<IQuestRewardHandler> handlers)
    {
        for (var i = 0; i < handlers.Count; i++)
        {
            var handler = handlers[i];
            if (!handler.CanHandle(rewardType))
            {
                continue;
            }

            var handledRewards = handler.Handle(reward, context);
            for (var j = 0; j < handledRewards.Count; j++)
            {
                results.Add(handledRewards[j]);
            }

            return;
        }
    }
}
