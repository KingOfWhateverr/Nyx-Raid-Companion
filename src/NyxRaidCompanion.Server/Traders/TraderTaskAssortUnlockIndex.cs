using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Traders;

// Some unlocks never show up in the task reward block.
// Pull them from SPT's hydrated tables so mod-added trader data is included.
[Injectable(InjectionType.Singleton)]
public sealed class TraderTaskAssortUnlockIndex
{
    private readonly SptTaskConfigProvider? _config;
    private readonly TradersTable _traders;
    private readonly TemplateTable _templates;
    private readonly Func<string, string> _traderNameResolver;
    private readonly Func<string, string> _itemNameResolver;
    private readonly Func<string, string> _customizationNameResolver;
    private readonly Func<string> _localeCodeProvider;
    private readonly Action<string> _logError;

    private readonly object _gate = new();
    private CacheSnapshot? _cache;

    public TraderTaskAssortUnlockIndex(
        ISptLogger<NyxRaidCompanionMod> logger,
        TraderLocaleResolver traderLocale,
        SptDisplayNameResolver displayNameResolver,
        TradersTable traders,
        TemplateTable templates,
        ServerPhraseCatalog? phraseCatalog = null, SptTaskConfigProvider? config = null)
        : this(
            traders,
            templates,
            traderLocale.GetNickname,
            displayNameResolver.ItemNameOrTpl,
            displayNameResolver.CustomizationNameOrId,
            message => logger.Error(message),
            () => phraseCatalog?.ActiveLocaleCode ?? displayNameResolver.ActiveLocaleCode, config)
    {
    }

    internal TraderTaskAssortUnlockIndex(
        TradersTable traders,
        TemplateTable templates,
        Func<string, string> traderNameResolver,
        Func<string, string> itemNameResolver,
        Func<string, string> customizationNameResolver,
        Action<string>? logError = null,
        Func<string>? localeCodeProvider = null,
        SptTaskConfigProvider? config = null)
    {
        _config = config;
        _traders = traders;
        _templates = templates;
        _traderNameResolver = traderNameResolver;
        _itemNameResolver = itemNameResolver;
        _customizationNameResolver = customizationNameResolver;
        _logError = logError ?? (_ => { });
        _localeCodeProvider = localeCodeProvider ?? (static () => ServerPhraseCatalog.FallbackLocaleCode);
    }

    public IReadOnlyList<TaskRewardDto> GetRewardsForTask(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return Array.Empty<TaskRewardDto>();
        }

        var cache = EnsureBuilt();
        return cache.RewardsByTaskId.TryGetValue(taskId, out var rewards)
            ? rewards
            : Array.Empty<TaskRewardDto>();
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
        var activeLocale = _localeCodeProvider();
        var cached = Volatile.Read(ref _cache);
        if (cached is not null
            && string.Equals(cached.LocaleCode, activeLocale, StringComparison.OrdinalIgnoreCase))
        {
            return cached;
        }

        lock (_gate)
        {
            activeLocale = _localeCodeProvider();
            cached = Volatile.Read(ref _cache);
            if (cached is not null
                && string.Equals(cached.LocaleCode, activeLocale, StringComparison.OrdinalIgnoreCase))
            {
                return cached;
            }

            CacheSnapshot built;
            try
            {
                built = BuildIndex(activeLocale);
            }
            catch (Exception ex)
            {
                _logError($"Failed to build TraderTaskAssortUnlockIndex: {ex}");
                built = CacheSnapshot.Empty(activeLocale);
            }

            if (built.RewardsByTaskId.Count > 0 || built.AssortUnlockLabelByAssortId.Count > 0 || built.CustomizationLabelById.Count > 0)
            {
                Volatile.Write(ref _cache, built);
            }
            return built;
        }
    }

    private CacheSnapshot BuildIndex(string activeLocale)
    {
        var byTask = new Dictionary<string, List<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase);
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
                IndexTaskAssortUnlocks(byTask, assortUnlockLabelByAssortId, traderId, trader, activeLocale);
            }
            catch (Exception ex)
            {
                _logError($"TraderTaskAssortUnlockIndex: failed indexing assortments for trader {traderId}: {ex.Message}");
            }

            try
            {
                IndexSuitUnlocks(byTask, customizationLabelById, traderId, trader, activeLocale);
            }
            catch (Exception ex)
            {
                _logError($"TraderTaskAssortUnlockIndex: failed indexing suits for trader {traderId}: {ex.Message}");
            }
        }

        if (_config is not null)
        {
            var shared = _config.GetOrLoad().SharedAssortUnlocks;
            foreach (var (source, alternatives) in shared)
            {
                if (!byTask.TryGetValue(source, out var rewards)) continue;
                foreach (var reward in rewards.Where(r => r.Type == "AssortmentUnlock").ToArray())
                {
                    foreach (var alternative in alternatives)
                    {
                        if (!byTask.TryGetValue(alternative, out var existing)
                            || !existing.Any(r => r.Type == reward.Type && r.Label == reward.Label && r.Stage == reward.Stage))
                        {
                            AddReward(byTask, alternative, reward, deduplicate: false);
                        }
                    }
                }
            }
        }

        var finalized = new Dictionary<string, IReadOnlyList<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (taskId, rewards) in byTask)
        {
            finalized[taskId] = rewards
                .OrderBy(static reward => reward.Type, StringComparer.Ordinal)
                .ThenBy(static reward => reward.Label ?? string.Empty, StringComparer.Ordinal)
                .ToList();
        }

        return new CacheSnapshot(activeLocale, finalized, assortUnlockLabelByAssortId, customizationLabelById);
    }

    private void IndexTaskAssortUnlocks(
        Dictionary<string, List<TaskRewardDto>> byTask,
        Dictionary<string, string> assortUnlockLabelByAssortId,
        string traderId,
        Trader trader,
        string activeLocale)
    {
        var assort = trader.Assort;
        var taskAssort = trader.QuestAssort;
        if (assort is null || taskAssort is null)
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
        foreach (var (rawStage, mappings) in taskAssort)
        {
            if (mappings is null || string.IsNullOrWhiteSpace(rawStage))
            {
                continue;
            }

            var stage = rawStage.Trim().ToLowerInvariant();
            foreach (var (assortId, taskId) in mappings)
            {
                if (assortId.IsEmpty || taskId.IsEmpty || !templateByAssortId.TryGetValue(assortId, out var itemTpl))
                {
                    continue;
                }

                var loyaltyLevel = 0;
                assort.LoyalLevelItems?.TryGetValue(assortId, out loyaltyLevel);

                var itemTplStr = itemTpl.ToString();
                var itemName = _itemNameResolver(itemTplStr);
                var label = loyaltyLevel > 0
                    ? ServerPhraseCatalog.Format(activeLocale, "reward.assortment_unlock_full", itemName, traderName, loyaltyLevel)
                    : ServerPhraseCatalog.Format(activeLocale, "reward.assortment_unlock_at_trader", itemName, traderName);

                assortUnlockLabelByAssortId[assortId.ToString()] = label;
                AddReward(
                    byTask,
                    taskId.ToString(),
                    new TaskRewardDto("AssortmentUnlock", label, null, sourceItemTpl: itemTplStr, stage: stage),
                    deduplicate: false);
            }
        }
    }

    private void IndexSuitUnlocks(
        Dictionary<string, List<TaskRewardDto>> byTask,
        Dictionary<string, string> customizationLabelById,
        string traderId,
        Trader trader,
        string activeLocale)
    {
        var traderName = _traderNameResolver(traderId);

        foreach (var suit in trader.Suits ?? [])
        {
            if (suit is null || suit.SuiteId.IsEmpty || suit.Requirements?.QuestRequirements is not { } taskRequirements)
            {
                continue;
            }

            var suiteId = suit.SuiteId.ToString();
            var suitName = ResolveCustomizationName(suit.SuiteId);
            var suitSide = ResolveCustomizationSide(suit.SuiteId);
            var loyaltyLevel = TryParseLoyaltyLevel(suit.Requirements.LoyaltyLevel);

            foreach (var taskId in taskRequirements)
            {
                if (string.IsNullOrWhiteSpace(taskId))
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
                    byTask,
                    taskId,
                    new TaskRewardDto("CustomizationUnlock", label, null),
                    deduplicate: true);
            }
        }
    }

    internal string? ResolveCustomizationOfferName(string offerId)
    {
        if (!MongoId.IsValidMongoId(offerId))
        {
            return null;
        }

        var id = new MongoId(offerId.ToLowerInvariant());
        foreach (var trader in _traders.Values)
        {
            foreach (var suit in trader?.Suits ?? [])
            {
                if (suit is not null && suit.Id == id && !suit.SuiteId.IsEmpty)
                {
                    return ResolveCustomizationName(suit.SuiteId);
                }
            }
        }

        return null;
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
        Dictionary<string, List<TaskRewardDto>> byTask,
        string taskId,
        TaskRewardDto reward,
        bool deduplicate)
    {
        if (!byTask.TryGetValue(taskId, out var rewards))
        {
            rewards = [];
            byTask[taskId] = rewards;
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
        string LocaleCode,
        Dictionary<string, IReadOnlyList<TaskRewardDto>> RewardsByTaskId,
        Dictionary<string, string> AssortUnlockLabelByAssortId,
        Dictionary<string, string> CustomizationLabelById)
    {
        public static CacheSnapshot Empty(string localeCode) => new(
            localeCode,
            new Dictionary<string, IReadOnlyList<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
    }
}
