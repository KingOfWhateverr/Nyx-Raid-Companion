using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Traders;

// Some unlocks never show up in the quest reward block.
// Pull them from SPT's hydrated tables so mod-added trader data is included.
[Injectable(InjectionType.Singleton)]
public sealed class TraderQuestAssortUnlockIndex
{
    private readonly TradersTable _traders;
    private readonly TemplateTable _templates;
    private readonly Func<string, string> _traderNameResolver;
    private readonly Func<string, string> _itemNameResolver;
    private readonly Func<string, string> _customizationNameResolver;
    private readonly Func<string> _localeCodeProvider;
    private readonly Action<string> _logError;

    private readonly object _gate = new();
    private CacheSnapshot? _cache;

    public TraderQuestAssortUnlockIndex(
        ISptLogger<NyxsQuestTrackerMod> logger,
        TraderLocaleResolver traderLocale,
        SptDisplayNameResolver displayNameResolver,
        TradersTable traders,
        TemplateTable templates,
        ServerPhraseCatalog? phraseCatalog = null)
        : this(
            traders,
            templates,
            traderLocale.GetNickname,
            displayNameResolver.ItemNameOrTpl,
            displayNameResolver.CustomizationNameOrId,
            message => logger.Error(message),
            () => phraseCatalog?.ActiveLocaleCode ?? displayNameResolver.ActiveLocaleCode)
    {
    }

    internal TraderQuestAssortUnlockIndex(
        TradersTable traders,
        TemplateTable templates,
        Func<string, string> traderNameResolver,
        Func<string, string> itemNameResolver,
        Func<string, string> customizationNameResolver,
        Action<string>? logError = null,
        Func<string>? localeCodeProvider = null)
    {
        _traders = traders;
        _templates = templates;
        _traderNameResolver = traderNameResolver;
        _itemNameResolver = itemNameResolver;
        _customizationNameResolver = customizationNameResolver;
        _logError = logError ?? (_ => { });
        _localeCodeProvider = localeCodeProvider ?? (static () => ServerPhraseCatalog.FallbackLocaleCode);
    }

    public IReadOnlyList<QuestRewardDto> GetRewardsForQuest(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return Array.Empty<QuestRewardDto>();
        }

        var cache = EnsureBuilt();
        return cache.RewardsByQuestId.TryGetValue(questId, out var rewards)
            ? rewards
            : Array.Empty<QuestRewardDto>();
    }

    public bool TryGetAssortmentUnlockLabel(string assortId, out string label)
    {
        label = string.Empty;
        if (string.IsNullOrWhiteSpace(assortId))
        {
            return false;
        }

        return EnsureBuilt().AssortUnlockLabelByAssortId.TryGetValue(assortId, out label!);
    }

    public bool TryGetCustomizationUnlockLabel(string customizationId, out string label)
    {
        label = string.Empty;
        if (string.IsNullOrWhiteSpace(customizationId))
        {
            return false;
        }

        return EnsureBuilt().CustomizationLabelById.TryGetValue(customizationId, out label!);
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            Volatile.Write(ref _cache, null);
        }
    }

    private CacheSnapshot EnsureBuilt()
    {
        var cached = Volatile.Read(ref _cache);
        if (cached is not null)
        {
            return cached;
        }

        lock (_gate)
        {
            cached = Volatile.Read(ref _cache);
            if (cached is not null)
            {
                return cached;
            }

            CacheSnapshot built;
            try
            {
                built = BuildIndex();
            }
            catch (Exception ex)
            {
                _logError($"Failed to build TraderQuestAssortUnlockIndex: {ex}");
                built = CacheSnapshot.Empty;
            }

            Volatile.Write(ref _cache, built);
            return built;
        }
    }

    private CacheSnapshot BuildIndex()
    {
        var byQuest = new Dictionary<string, List<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
        var assortUnlockLabelByAssortId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var customizationLabelById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (tableTraderId, trader) in _traders)
        {
            if (trader is null)
            {
                continue;
            }

            var traderId = ResolveTraderId(tableTraderId, trader);
            if (string.IsNullOrWhiteSpace(traderId))
            {
                continue;
            }

            try
            {
                IndexQuestAssortUnlocks(byQuest, assortUnlockLabelByAssortId, traderId, trader);
            }
            catch (Exception ex)
            {
                _logError($"TraderQuestAssortUnlockIndex: failed indexing assortments for trader {traderId}: {ex.Message}");
            }

            try
            {
                IndexSuitUnlocks(byQuest, customizationLabelById, traderId, trader);
            }
            catch (Exception ex)
            {
                _logError($"TraderQuestAssortUnlockIndex: failed indexing suits for trader {traderId}: {ex.Message}");
            }
        }

        var finalized = new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (questId, rewards) in byQuest)
        {
            finalized[questId] = rewards
                .OrderBy(static reward => reward.Type, StringComparer.Ordinal)
                .ThenBy(static reward => reward.Label ?? string.Empty, StringComparer.Ordinal)
                .ToList();
        }

        return new CacheSnapshot(finalized, assortUnlockLabelByAssortId, customizationLabelById);
    }

    private void IndexQuestAssortUnlocks(
        Dictionary<string, List<QuestRewardDto>> byQuest,
        Dictionary<string, string> assortUnlockLabelByAssortId,
        string traderId,
        Trader trader)
    {
        var assort = trader.Assort;
        var questAssort = trader.QuestAssort;
        if (assort is null || questAssort is null)
        {
            return;
        }

        var templateByAssortId = new Dictionary<MongoId, MongoId>();
        foreach (var item in assort.Items ?? [])
        {
            if (item is null || item.Id.IsEmpty || item.Template.IsEmpty)
            {
                continue;
            }

            templateByAssortId[item.Id] = item.Template;
        }

        var traderName = _traderNameResolver(traderId);

        // Preserve all SPT stages. Nyx historically reports started/fail mappings as
        // well as success mappings when they are present in the hydrated table.
        foreach (var (_, mappings) in questAssort)
        {
            if (mappings is null)
            {
                continue;
            }

            foreach (var (assortId, questId) in mappings)
            {
                if (assortId.IsEmpty || questId.IsEmpty || !templateByAssortId.TryGetValue(assortId, out var itemTpl))
                {
                    continue;
                }

                var loyaltyLevel = 0;
                assort.LoyalLevelItems?.TryGetValue(assortId, out loyaltyLevel);

                var itemTplStr = itemTpl.ToString();
                var itemName = _itemNameResolver(itemTplStr);
                var activeLocale = _localeCodeProvider();
                var label = loyaltyLevel > 0
                    ? ServerPhraseCatalog.Format(activeLocale, "reward.assortment_unlock_full", itemName, traderName, loyaltyLevel)
                    : ServerPhraseCatalog.Format(activeLocale, "reward.assortment_unlock_at_trader", itemName, traderName);

                assortUnlockLabelByAssortId[assortId.ToString()] = label;
                AddReward(
                    byQuest,
                    questId.ToString(),
                    new QuestRewardDto("AssortmentUnlock", label, null, sourceItemTpl: itemTplStr),
                    deduplicate: false);
            }
        }
    }

    private void IndexSuitUnlocks(
        Dictionary<string, List<QuestRewardDto>> byQuest,
        Dictionary<string, string> customizationLabelById,
        string traderId,
        Trader trader)
    {
        var traderName = _traderNameResolver(traderId);
        var activeLocale = _localeCodeProvider();

        foreach (var suit in trader.Suits ?? [])
        {
            if (suit is null || suit.SuiteId.IsEmpty || suit.Requirements?.QuestRequirements is not { } questRequirements)
            {
                continue;
            }

            var suiteId = suit.SuiteId.ToString();
            var suitName = ResolveCustomizationName(suit.SuiteId);
            var suitSide = ResolveCustomizationSide(suit.SuiteId);
            var loyaltyLevel = TryParseLoyaltyLevel(suit.Requirements.LoyaltyLevel);

            foreach (var questId in questRequirements)
            {
                if (string.IsNullOrWhiteSpace(questId))
                {
                    continue;
                }

                var label = loyaltyLevel.HasValue
                    ? ServerPhraseCatalog.Format(activeLocale, "reward.clothing_unlock_full", suitName, traderName, loyaltyLevel.Value)
                    : ServerPhraseCatalog.Format(activeLocale, "reward.clothing_unlock_at_trader", suitName, traderName);
                if (!string.IsNullOrWhiteSpace(suitSide))
                {
                    label = $"[{suitSide}] {label}";
                }

                customizationLabelById[suiteId] = label;
                AddReward(
                    byQuest,
                    questId,
                    new QuestRewardDto("CustomizationUnlock", label, null),
                    deduplicate: true);
            }
        }
    }

    private string ResolveCustomizationName(MongoId customizationId)
    {
        var id = customizationId.ToString();
        var resolved = _customizationNameResolver(id);
        if (!string.IsNullOrWhiteSpace(resolved)
            && !string.Equals(resolved, id, StringComparison.OrdinalIgnoreCase))
        {
            return resolved;
        }

        if (_templates.Customization?.TryGetValue(customizationId, out var template) == true
            && template?.Properties is { } properties)
        {
            if (!string.IsNullOrWhiteSpace(properties.Name))
            {
                return properties.Name;
            }

            if (!string.IsNullOrWhiteSpace(properties.ShortName))
            {
                return properties.ShortName;
            }
        }

        return id;
    }

    private string ResolveCustomizationSide(MongoId customizationId)
    {
        if (_templates.Customization?.TryGetValue(customizationId, out var template) != true
            || template?.Properties is not { } properties)
        {
            return string.Empty;
        }

        foreach (var side in properties.Side ?? [])
        {
            var normalized = NormalizeSideToken(side);
            if (!string.IsNullOrWhiteSpace(normalized) && normalized is not "SAVAGE")
            {
                return normalized is "BEAR" or "USEC" ? normalized : string.Empty;
            }
        }

        return string.Empty;
    }

    private static string ResolveTraderId(MongoId tableTraderId, Trader trader)
    {
        if (!tableTraderId.IsEmpty)
        {
            return tableTraderId.ToString();
        }

        return trader.Base is { } traderBase && !traderBase.Id.IsEmpty
            ? traderBase.Id.ToString()
            : string.Empty;
    }

    private static int? TryParseLoyaltyLevel(double? loyaltyLevel)
    {
        if (!loyaltyLevel.HasValue
            || loyaltyLevel.Value <= 0
            || loyaltyLevel.Value != Math.Truncate(loyaltyLevel.Value)
            || loyaltyLevel.Value > int.MaxValue)
        {
            return null;
        }

        return (int)loyaltyLevel.Value;
    }

    private static string NormalizeSideToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return string.Empty;
        }

        var trimmed = token.Trim();
        if (trimmed.Equals("Bear", StringComparison.OrdinalIgnoreCase))
        {
            return "BEAR";
        }

        if (trimmed.Equals("Usec", StringComparison.OrdinalIgnoreCase))
        {
            return "USEC";
        }

        if (trimmed.Equals("Savage", StringComparison.OrdinalIgnoreCase))
        {
            return "SAVAGE";
        }

        return trimmed.ToUpperInvariant();
    }

    private static void AddReward(
        Dictionary<string, List<QuestRewardDto>> byQuest,
        string questId,
        QuestRewardDto reward,
        bool deduplicate)
    {
        if (!byQuest.TryGetValue(questId, out var rewards))
        {
            rewards = [];
            byQuest[questId] = rewards;
        }

        if (deduplicate
            && rewards.Any(existing => string.Equals(existing.Type, reward.Type, StringComparison.Ordinal)
                && string.Equals(existing.Label, reward.Label, StringComparison.Ordinal)))
        {
            return;
        }

        rewards.Add(reward);
    }

    private sealed record CacheSnapshot(
        Dictionary<string, IReadOnlyList<QuestRewardDto>> RewardsByQuestId,
        Dictionary<string, string> AssortUnlockLabelByAssortId,
        Dictionary<string, string> CustomizationLabelById)
    {
        public static CacheSnapshot Empty => new(
            new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
    }
}
