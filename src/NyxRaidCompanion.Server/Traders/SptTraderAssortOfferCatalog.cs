using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Commerce;

namespace NyxRaidCompanion.Server.Traders;

// Indexes live trader cash and barter assortment offers from SPT's hydrated TradersTable.
[Injectable(InjectionType.Singleton)]
public sealed class SptTraderAssortOfferCatalog
{
    private const string FenceId = "579dc571d53a0658a154fbec";
    private readonly FenceService? _fenceService;
    private const int MaxOffersPerTemplate = 6;
    internal const int MaxTrackedConstraintTplsPerGroup = 30;
    private static readonly long DefaultStockObserveIntervalMs = 2_000;
    private readonly long _stockObserveIntervalMs;

    private static readonly FrozenDictionary<string, double> FallbackCurrencyRates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
    {
        ["5449016a4bdc2d6f028b456f"] = 1, // Roubles
        ["5696686a4bdc2da3298b456a"] = 120, // Dollars
        ["569668774bdc2da2298b4568"] = 135, // Euros
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] TaskAssortStagePriority = ["success", "started", "fail"];

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<TraderItemOfferDto>> EmptyOffers =
        new Dictionary<string, IReadOnlyList<TraderItemOfferDto>>(StringComparer.OrdinalIgnoreCase);

    private readonly TradersTable _traders;
    private readonly TemplateTable? _templates;
    private readonly EventTaskCatalogFileService? _eventTaskCatalog;
    private readonly Func<string, string> _traderNameResolver;
    private readonly Func<string, string> _itemNameResolver;
    private readonly Func<string, string?> _taskNameResolver;
    private readonly Func<string, bool>? _isEventTaskResolver;
    private readonly Action<string> _logError;
    private readonly Func<string> _localeCodeProvider;

    private readonly object _gate = new();
    private CacheSnapshot? _cache;

    public SptTraderAssortOfferCatalog(
        ISptLogger<NyxRaidCompanionMod> logger,
        TraderLocaleResolver traderLocale,
        SptDisplayNameResolver displayNameResolver,
        TradersTable traders,
        ServerPhraseCatalog? phraseCatalog = null,
        TemplateTable? templates = null,
        FenceService? fenceService = null,
        EventTaskCatalogFileService? eventTaskCatalog = null)
        : this(
            traders,
            traderLocale.GetNickname,
            displayNameResolver.ItemNameOrTpl,
            message => logger.Error(message),
            () => phraseCatalog?.ActiveLocaleCode ?? displayNameResolver.ActiveLocaleCode,
            templates,
            fenceService,
            taskId =>
            {
                var resolved = displayNameResolver.TaskNameOrId(taskId, null);
                return string.IsNullOrWhiteSpace(resolved) || string.Equals(resolved, taskId, StringComparison.OrdinalIgnoreCase)
                    ? null
                    : resolved;
            },
            eventTaskCatalog: eventTaskCatalog,
            stockObserveIntervalMs: DefaultStockObserveIntervalMs)
    {
    }

    internal SptTraderAssortOfferCatalog(
        TradersTable traders,
        Func<string, string> traderNameResolver,
        Func<string, string> itemNameResolver,
        Action<string>? logError = null,
        Func<string>? localeCodeProvider = null,
        TemplateTable? templates = null,
        FenceService? fenceService = null,
        Func<string, string?>? taskNameResolver = null,
        Func<string, bool>? isEventTaskResolver = null,
        EventTaskCatalogFileService? eventTaskCatalog = null,
        long stockObserveIntervalMs = 0)
    {
        ArgumentNullException.ThrowIfNull(traders);
        ArgumentNullException.ThrowIfNull(traderNameResolver);
        ArgumentNullException.ThrowIfNull(itemNameResolver);

        _traders = traders;
        _templates = templates;
        _fenceService = fenceService;
        _eventTaskCatalog = eventTaskCatalog;
        _traderNameResolver = traderNameResolver;
        _itemNameResolver = itemNameResolver;
        _taskNameResolver = taskNameResolver ?? (static _ => null);
        _isEventTaskResolver = isEventTaskResolver;
        _logError = logError ?? (_ => { });
        _localeCodeProvider = localeCodeProvider ?? (static () => ServerPhraseCatalog.FallbackLocaleCode);
        _stockObserveIntervalMs = Math.Max(0, stockObserveIntervalMs);
    }

    public IReadOnlyDictionary<string, IReadOnlyList<TraderItemOfferDto>> GetOffersByTemplateIds(
        IReadOnlySet<string>? filterTemplateIds = null,
        IEnumerable<TaskRaidConstraintsDto>? raidConstraints = null,
        IEnumerable<string>? exfilRequiredItemTpls = null)
    {
        var cache = EnsureBuilt();
        if (filterTemplateIds is null && raidConstraints is null && exfilRequiredItemTpls is null)
        {
            return cache.OffersByItemTpl;
        }

        if (cache.OffersByItemTpl.Count == 0)
        {
            return EmptyOffers;
        }

        var tracked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (filterTemplateIds is not null)
        {
            tracked.UnionWith(filterTemplateIds);
        }

        tracked.UnionWith(exfilRequiredItemTpls ?? []);
        foreach (var constraints in raidConstraints ?? [])
        {
            if (constraints.WeaponTpls is { Count: > 0 and <= MaxTrackedConstraintTplsPerGroup })
            {
                tracked.UnionWith(constraints.WeaponTpls);
            }

            AddCappedConstraintGroupTpls(tracked, constraints.WeaponModGroups);
            AddCappedConstraintGroupTpls(tracked, constraints.EquipmentGroups);
        }

        var filtered = new Dictionary<string, IReadOnlyList<TraderItemOfferDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawTpl in tracked)
        {
            if (string.IsNullOrWhiteSpace(rawTpl))
            {
                continue;
            }

            var trimmed = rawTpl.Trim();
            if (cache.OffersByItemTpl.TryGetValue(trimmed, out var offers) && offers.Count > 0)
            {
                filtered[offers[0].ItemTpl] = offers;
            }
        }

        return filtered;
    }

    private static void AddCappedConstraintGroupTpls(
        HashSet<string> target,
        IReadOnlyList<IReadOnlyList<string>>? groups)
    {
        if (groups is not { Count: > 0 })
        {
            return;
        }

        var total = 0;
        for (var i = 0; i < groups.Count; i++)
        {
            total += groups[i]?.Count ?? 0;
            if (total > MaxTrackedConstraintTplsPerGroup)
            {
                return;
            }
        }

        for (var i = 0; i < groups.Count; i++)
        {
            if (groups[i] is { Count: > 0 } group)
            {
                target.UnionWith(group);
            }
        }
    }

    private long _stockRevision;
    private StockState? _observedStock;
    private long _lastStockObservedTickMs;

    public long StockRevision
    {
        get
        {
            lock (_gate)
            {
                try
                {
                    ObserveStock();
                }
                catch (Exception ex)
                {
                    _logError($"Failed to read trader stock: {ex.Message}");
                    _stockRevision++;
                }
                return _stockRevision;
            }
        }
    }

    private StockState ObserveStock()
    {
        var nowTick = Environment.TickCount64;
        if (_observedStock is { } existing
            && _stockObserveIntervalMs > 0
            && (nowTick - _lastStockObservedTickMs) < _stockObserveIntervalMs
            && MatchesQuickStockHeader(existing))
        {
            return existing;
        }

        var stock = ReadStockState();
        _lastStockObservedTickMs = nowTick;
        if (_observedStock != stock)
        {
            _cache = null;
            _observedStock = stock;
            _stockRevision++;
        }
        return stock;
    }

    private bool MatchesQuickStockHeader(StockState existing)
    {
        var resupplyHash = new HashCode();
        var traderItemCount = 0;
        var traderSchemeCount = 0;

        foreach (var (id, trader) in _traders)
        {
            var traderId = trader is null ? string.Empty : ResolveTraderId(id, trader);
            if (trader?.Assort is null || string.Equals(traderId, FenceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            resupplyHash.Add(traderId, StringComparer.OrdinalIgnoreCase);
            resupplyHash.Add(trader.Assort.NextResupply);
            traderItemCount += trader.Assort.Items?.Count ?? 0;
            traderSchemeCount += trader.Assort.BarterScheme?.Count ?? 0;
        }

        return existing.ResupplyChecksum == resupplyHash.ToHashCode()
            && existing.TraderItemCount == traderItemCount
            && existing.TraderSchemeCount == traderSchemeCount
            && existing.FenceUpdate == _fenceService?.GetNextFenceUpdateTimestamp()
            && existing.FenceCount == _fenceService?.GetOfferCount();
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _cache = null;
            _lastStockObservedTickMs = 0;
            _stockRevision++;
        }
    }

    private CacheSnapshot EnsureBuilt()
    {
        lock (_gate)
        {
            var locale = NormalizeLocaleCode(_localeCodeProvider());
            try
            {
                var stock = ObserveStock();
                if (_cache is { } cached && cached.LocaleCode == locale && cached.Stock == stock)
                {
                    return cached;
                }

                var built = BuildIndex(locale, stock, out var hadTransientMutation);
                if (!hadTransientMutation)
                {
                    _cache = built;
                }

                return built;
            }
            catch (Exception ex)
            {
                _stockRevision++;
                _logError($"Failed to build SptTraderAssortOfferCatalog: {ex}");
                return CacheSnapshot.Empty(locale);
            }
        }
    }

    private StockState ReadStockState()
    {
        var resupplyHash = new HashCode();
        var finiteStockHash = new HashCode();
        var traderItemCount = 0;
        var traderSchemeCount = 0;
        var outOfStockCount = 0;

        foreach (var (id, trader) in _traders)
        {
            var traderId = trader is null ? string.Empty : ResolveTraderId(id, trader);
            if (trader?.Assort is null || string.Equals(traderId, FenceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            resupplyHash.Add(traderId, StringComparer.OrdinalIgnoreCase);
            resupplyHash.Add(trader.Assort.NextResupply);

            var items = trader.Assort.Items;
            traderItemCount += items?.Count ?? 0;
            traderSchemeCount += trader.Assort.BarterScheme?.Count ?? 0;

            if (items is not null)
            {
                // Snapshot count defensively; concurrent trader restocks/purchases on Fika can shrink the list.
                try
                {
                    var count = items.Count;
                    for (var i = 0; i < count; i++)
                    {
                        var item = items[i];
                        if (item is null || item.Id.IsEmpty || !IsRootAssortItem(item.ParentId))
                        {
                            continue;
                        }

                        var isUnlimited = item.Upd?.UnlimitedCount == true;
                        var rawStock = item.Upd?.StackObjectsCount;
                        if (!isUnlimited && rawStock.HasValue && double.IsFinite(rawStock.Value))
                        {
                            if (rawStock.Value <= 0d)
                            {
                                outOfStockCount++;
                            }

                            finiteStockHash.Add(item.Id);
                            finiteStockHash.Add(long.CreateSaturating(Math.Floor(rawStock.Value)));
                        }
                    }
                }
                catch (ArgumentOutOfRangeException)
                {
                    // Ignore transient shrink mid-iteration; next throttle window will observe settled stock.
                }
            }
        }

        return new StockState(
            resupplyHash.ToHashCode(),
            traderItemCount,
            traderSchemeCount,
            outOfStockCount,
            finiteStockHash.ToHashCode(),
            _fenceService?.GetNextFenceUpdateTimestamp(),
            _fenceService?.GetOfferCount());
    }

    private CacheSnapshot BuildIndex(string activeLocale, StockState stock, out bool hadTransientMutation)
    {
        hadTransientMutation = false;
        var rawOffersByTpl = new Dictionary<string, List<TraderItemOfferDto>>(StringComparer.OrdinalIgnoreCase);
        var currencyRates = ReadCurrencyRates();
        var eventTaskIds = BuildEventTaskIdSet();

        foreach (var (tableTraderId, trader) in _traders)
        {
            if (trader is null)
            {
                continue;
            }

            var traderId = ResolveTraderId(tableTraderId, trader);
            if (string.IsNullOrWhiteSpace(traderId) || string.Equals(traderId, FenceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                CollectTraderOffers(rawOffersByTpl, traderId, trader.Assort, currencyRates, eventTaskIds, trader);
            }
            catch (InvalidOperationException ex)
            {
                hadTransientMutation = true;
                _logError($"SptTraderAssortOfferCatalog: concurrent mutation indexing trader {traderId}: {ex.Message}");
            }
            catch (Exception ex)
            {
                _logError($"SptTraderAssortOfferCatalog: failed indexing assortments for trader {traderId}: {ex.Message}");
            }
        }

        if (_fenceService is not null)
        {
            try
            {
                CollectTraderOffers(rawOffersByTpl, FenceId, _fenceService.GetMainFenceAssort(), currencyRates, eventTaskIds);
                CollectTraderOffers(rawOffersByTpl, FenceId, _fenceService.GetDiscountFenceAssort(), currencyRates, eventTaskIds, loyaltyOverride: 4);
            }
            catch (InvalidOperationException ex)
            {
                hadTransientMutation = true;
                _logError($"SptTraderAssortOfferCatalog: concurrent mutation indexing live Fence stock: {ex.Message}");
            }
            catch (Exception ex)
            {
                _logError($"SptTraderAssortOfferCatalog: failed indexing live Fence stock: {ex.Message}");
            }
        }

        var finalized = new Dictionary<string, IReadOnlyList<TraderItemOfferDto>>(
            rawOffersByTpl.Count,
            StringComparer.OrdinalIgnoreCase);

        foreach (var (itemTpl, rawOffers) in rawOffersByTpl)
        {
            var ordered = rawOffers
                .OrderBy(static offer => offer.IsOutOfStock ? 1 : 0)
                .ThenBy(static offer => offer.IsBarter ? 1 : 0)
                .ThenBy(static offer => offer.LoyaltyLevel)
                .ThenBy(static offer => string.IsNullOrWhiteSpace(offer.RequiredTaskId) ? 0 : 1)
                .ThenBy(static offer => offer.RoubleEquivalent ?? offer.Costs.Sum(static cost => (long)cost.Count))
                .ThenBy(static offer => offer.TraderName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static offer => offer.TraderId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static offer => offer.AssortId, StringComparer.OrdinalIgnoreCase);

            var deduped = new List<TraderItemOfferDto>(MaxOffersPerTemplate);
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var offer in ordered)
            {
                if (!seenKeys.Add(BuildOfferDedupeKey(offer)))
                {
                    continue;
                }

                deduped.Add(offer);
                if (deduped.Count >= MaxOffersPerTemplate)
                {
                    break;
                }
            }

            if (deduped.Count > 0)
            {
                finalized[itemTpl] = deduped;
            }
        }

        return new CacheSnapshot(activeLocale, finalized, stock);
    }

    private void CollectTraderOffers(
        Dictionary<string, List<TraderItemOfferDto>> rawOffersByTpl,
        string traderId,
        TraderAssort? assort,
        Dictionary<string, double> currencyRates,
        HashSet<string> eventTaskIds,
        Trader? trader = null,
        int? loyaltyOverride = null)
    {
        if (assort?.Items is null || assort.BarterScheme is null || assort.Items.Count == 0 || assort.BarterScheme.Count == 0)
        {
            return;
        }

        var items = Util.LiveProfileSnapshotRetry.Run(() => assort.Items.ToArray());
        if (items.Length == 0)
        {
            return;
        }

        var childrenByParentId = items
            .Where(static item => item is not null && !IsRootAssortItem(item.ParentId))
            .ToLookup(static item => item.ParentId!, StringComparer.OrdinalIgnoreCase);
        var taskRequirementsByAssortId = BuildTaskAssortLookup(trader?.QuestAssort);
        var resolvedTraderName = _traderNameResolver(traderId);
        var traderName = string.IsNullOrWhiteSpace(resolvedTraderName) ? traderId : resolvedTraderName;

        foreach (var item in items)
        {
            if (item is null || item.Id.IsEmpty || item.Template.IsEmpty)
            {
                continue;
            }

            if (!IsRootAssortItem(item.ParentId))
            {
                continue;
            }

            var assortIdStr = item.Id.ToString().Trim();
            var itemTpl = item.Template.ToString().Trim();
            if (assortIdStr.Length == 0 || itemTpl.Length == 0)
            {
                continue;
            }

            if (!assort.BarterScheme.TryGetValue(item.Id, out var schemes) || schemes is null || schemes.Count == 0)
            {
                continue;
            }

            var loyaltyLevel = assort.LoyalLevelItems?.TryGetValue(item.Id, out var ll) == true && ll > 0
                ? ll
                : 1;
            int? buyRestrictionMax = item.Upd?.BuyRestrictionMax is > 0
                ? item.Upd.BuyRestrictionMax
                : null;
            var isUnlimited = item.Upd?.UnlimitedCount == true;
            var rawStock = item.Upd?.StackObjectsCount;
            var isOutOfStock = false;
            int? availableStock = null;
            if (!isUnlimited && rawStock.HasValue && double.IsFinite(rawStock.Value))
            {
                isOutOfStock = rawStock.Value <= 0d;
                availableStock = isOutOfStock
                    ? 0
                    : rawStock.Value >= int.MaxValue
                        ? int.MaxValue
                        : (int)Math.Floor(rawStock.Value);
            }

            string? requiredTaskId = null;
            string? requiredTaskTitle = null;
            var requiredTaskIsEvent = false;
            string? requiredTaskStage = null;
            if (taskRequirementsByAssortId.TryGetValue(assortIdStr, out var taskRequirement))
            {
                requiredTaskId = taskRequirement.TaskId;
                requiredTaskStage = taskRequirement.Stage;
                requiredTaskTitle = _taskNameResolver(requiredTaskId);
                requiredTaskIsEvent = _isEventTaskResolver is not null
                    ? _isEventTaskResolver(requiredTaskId)
                    : eventTaskIds.Contains(requiredTaskId);
            }

            var bundleMods = CollectBundledMods(assortIdStr, childrenByParentId);
            foreach (var schemeRow in schemes)
            {
                if (schemeRow is null || schemeRow.Count == 0)
                {
                    continue;
                }

                var costs = new List<TraderOfferCostItemDto>(schemeRow.Count);
                foreach (var entry in schemeRow)
                {
                    if (entry is null || entry.Template.IsEmpty)
                    {
                        continue;
                    }

                    var costTpl = entry.Template.ToString().Trim();
                    if (costTpl.Length == 0)
                    {
                        continue;
                    }

                    var resolvedItemLabel = _itemNameResolver(costTpl);
                    var label = string.IsNullOrWhiteSpace(resolvedItemLabel) ? costTpl : resolvedItemLabel;
                    var count = NormalizeCostCount(entry.Count);
                    var isCurrency = currencyRates.ContainsKey(costTpl);
                    int? dogtagMinLevel = entry.Level is > 0 ? entry.Level : null;
                    string? dogtagSide = entry.Side is not null ? entry.Side.Value.ToString() : null;

                    costs.Add(new TraderOfferCostItemDto(
                        TemplateId: costTpl,
                        Label: label,
                        Count: count,
                        IsCurrency: isCurrency,
                        DogtagMinLevel: dogtagMinLevel,
                        DogtagSide: dogtagSide));
                }

                if (costs.Count == 0)
                {
                    continue;
                }

                var isBarter = costs.Any(static cost => !cost.IsCurrency);
                var offer = new TraderItemOfferDto(
                    AssortId: assortIdStr,
                    ItemTpl: itemTpl,
                    TraderId: traderId,
                    TraderName: traderName,
                    LoyaltyLevel: loyaltyOverride ?? loyaltyLevel,
                    IsRotatingStock: traderId == FenceId,
                    IsBarter: isBarter,
                    Costs: costs,
                    RequiredTaskId: requiredTaskId,
                    RequiredTaskTitle: requiredTaskTitle,
                    RequiredTaskIsEvent: requiredTaskIsEvent,
                    RequiredTaskStage: requiredTaskStage,
                    BuyRestrictionMax: buyRestrictionMax,
                    RoubleEquivalent: isBarter ? null : costs.Sum(cost => cost.Count * currencyRates[cost.TemplateId]),
                    IsOutOfStock: isOutOfStock,
                    AvailableStock: availableStock);

                AddOffer(offer);
                foreach (var modTpl in bundleMods)
                {
                    if (!string.Equals(modTpl, itemTpl, StringComparison.OrdinalIgnoreCase))
                    {
                        AddOffer(offer with
                        {
                            ItemTpl = modTpl,
                            BundleItemTpl = itemTpl,
                            BundleItemLabel = _itemNameResolver(itemTpl),
                        });
                    }
                }
            }
        }

        void AddOffer(TraderItemOfferDto offer)
        {
            if (!rawOffersByTpl.TryGetValue(offer.ItemTpl, out var itemOffers))
            {
                itemOffers = [];
                rawOffersByTpl[offer.ItemTpl] = itemOffers;
            }

            itemOffers.Add(offer);
        }
    }

    private Dictionary<string, double> ReadCurrencyRates()
    {
        var rates = new Dictionary<string, double>(FallbackCurrencyRates, StringComparer.OrdinalIgnoreCase);
        foreach (var item in _templates?.Handbook?.Items ?? [])
        {
            var tpl = item.Id.ToString();
            if (rates.TryGetValue(tpl, out var rate) && rate != 1d && item.Price is > 0 && double.IsFinite(item.Price.Value))
            {
                rates[tpl] = item.Price.Value;
            }
        }

        return rates;
    }

    private static HashSet<string> CollectBundledMods(string rootId, ILookup<string, Item> childrenByParentId)
    {
        var mods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rootId };
        var pending = new Stack<string>();
        pending.Push(rootId);
        while (pending.TryPop(out var id))
        {
            foreach (var child in childrenByParentId[id])
            {
                var slot = child.SlotId;
                if (child.Id.IsEmpty || slot?.StartsWith("patron_in_weapon", StringComparison.OrdinalIgnoreCase) == true
                    || string.Equals(slot, "cartridges", StringComparison.OrdinalIgnoreCase)
                    || !visited.Add(child.Id.ToString()))
                {
                    continue;
                }

                if (!child.Template.IsEmpty && (string.IsNullOrEmpty(slot) || slot.StartsWith("mod_", StringComparison.OrdinalIgnoreCase)))
                {
                    mods.Add(child.Template.ToString());
                }

                pending.Push(child.Id.ToString());
            }
        }

        return mods;
    }

    private static Dictionary<string, (string TaskId, string Stage)> BuildTaskAssortLookup(
        Dictionary<string, Dictionary<MongoId, MongoId>>? taskAssort)
    {
        var lookup = new Dictionary<string, (string TaskId, string Stage)>(StringComparer.OrdinalIgnoreCase);
        if (taskAssort is null || taskAssort.Count == 0)
        {
            return lookup;
        }

        // Prefer "success" over "started" and "fail" when the same assortId appears in multiple stages.
        foreach (var stage in TaskAssortStagePriority)
        {
            foreach (var (rawStage, mappings) in taskAssort)
            {
                if (mappings is null || !string.Equals(rawStage?.Trim(), stage, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var (assortId, taskId) in mappings)
                {
                    if (assortId.IsEmpty || taskId.IsEmpty)
                    {
                        continue;
                    }

                    var assortIdStr = assortId.ToString().Trim();
                    var taskIdStr = taskId.ToString().Trim();
                    if (assortIdStr.Length == 0 || taskIdStr.Length == 0)
                    {
                        continue;
                    }

                    lookup.TryAdd(assortIdStr, (taskIdStr, stage));
                }
            }
        }

        return lookup;
    }

    private static bool IsRootAssortItem(string? parentId)
        => string.IsNullOrWhiteSpace(parentId)
           || string.Equals(parentId.Trim(), "hideout", StringComparison.OrdinalIgnoreCase);

    private static int NormalizeCostCount(double? rawCount)
    {
        if (!rawCount.HasValue || !double.IsFinite(rawCount.Value) || rawCount.Value <= 0d)
        {
            return 1;
        }

        var ceiled = Math.Ceiling(rawCount.Value);
        return ceiled >= int.MaxValue
            ? int.MaxValue
            : Math.Max(1, (int)ceiled);
    }

    private static string BuildOfferDedupeKey(TraderItemOfferDto offer)
    {
        var costSignature = string.Join(
            "+",
            offer.Costs
                .OrderBy(static c => c.TemplateId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static c => c.Count)
                .ThenBy(static c => c.DogtagMinLevel ?? 0)
                .ThenBy(static c => c.DogtagSide ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .Select(static c => string.Create(
                    CultureInfo.InvariantCulture,
                    $"{c.TemplateId.ToLowerInvariant()}:{c.Count}:{c.DogtagMinLevel?.ToString(CultureInfo.InvariantCulture) ?? string.Empty}:{c.DogtagSide ?? string.Empty}")));

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{offer.TraderId.ToLowerInvariant()}|{offer.LoyaltyLevel}|{offer.RequiredTaskId?.ToLowerInvariant() ?? string.Empty}|{costSignature}|{offer.BundleItemTpl}|{offer.RequiredTaskStage}");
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

    private static string NormalizeLocaleCode(string? localeCode)
        => string.IsNullOrWhiteSpace(localeCode)
            ? ServerPhraseCatalog.FallbackLocaleCode
            : localeCode.Trim().ToLowerInvariant();

    private HashSet<string> BuildEventTaskIdSet()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_eventTaskCatalog is null)
        {
            return ids;
        }

        try
        {
            var snapshot = _eventTaskCatalog.GetClassificationSnapshot();
            foreach (var gate in snapshot.InjectedGates)
            {
                if (!string.IsNullOrWhiteSpace(gate.TaskId)) ids.Add(gate.TaskId.Trim());
            }

            foreach (var gate in snapshot.AdditionalGates)
            {
                if (!string.IsNullOrWhiteSpace(gate.TaskId)) ids.Add(gate.TaskId.Trim());
            }

            foreach (var hint in snapshot.CategoryHints)
            {
                if (!string.IsNullOrWhiteSpace(hint.TaskId)) ids.Add(hint.TaskId.Trim());
            }
        }
        catch (Exception ex)
        {
            _logError($"SptTraderAssortOfferCatalog: failed reading event task classification snapshot: {ex.Message}");
        }

        return ids;
    }

    private readonly record struct StockState(
        int ResupplyChecksum,
        int TraderItemCount,
        int TraderSchemeCount,
        int OutOfStockCount,
        int FiniteStockChecksum,
        long? FenceUpdate,
        int? FenceCount);

    private sealed record CacheSnapshot(
        string LocaleCode,
        IReadOnlyDictionary<string, IReadOnlyList<TraderItemOfferDto>> OffersByItemTpl,
        StockState Stock = default)
    {
        public static CacheSnapshot Empty(string localeCode) => new(
            localeCode,
            EmptyOffers);
    }
}
