using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class SptProgressionMetadataProvider
{
    private const int DefaultFleaMarketMinLevel = 15;

    private readonly GlobalTable? _globals;
    private readonly TradersTable? _traders;
    private readonly TraderConfig? _traderConfig;
    private readonly IReadOnlyList<int>? _expTableDeltasOverride;
    private readonly int? _fleaMarketMinLevelOverride;
    private readonly bool? _traderPurchasesAreFoundInRaidOverride;

    public SptProgressionMetadataProvider(GlobalTable globals, TradersTable traders, TraderConfig? traderConfig = null)
    {
        _globals = globals;
        _traders = traders;
        _traderConfig = traderConfig;
    }

    internal SptProgressionMetadataProvider(
        IReadOnlyList<int>? expTableDeltas,
        TradersTable? traders = null,
        int? fleaMarketMinLevel = null,
        bool? traderPurchasesAreFoundInRaid = null)
    {
        _expTableDeltasOverride = expTableDeltas;
        _traders = traders;
        _fleaMarketMinLevelOverride = fleaMarketMinLevel;
        _traderPurchasesAreFoundInRaidOverride = traderPurchasesAreFoundInRaid;
    }

    public int GetFleaMarketMinLevel()
    {
        if (_fleaMarketMinLevelOverride is > 0)
        {
            return _fleaMarketMinLevelOverride.Value;
        }

        var minUserLevel = _globals?.Configuration?.RagFair?.MinUserLevel;
        return minUserLevel is > 0 and <= int.MaxValue ? (int)Math.Ceiling(minUserLevel.Value) : DefaultFleaMarketMinLevel;
    }

    public bool GetTraderPurchasesAreFoundInRaid()
        => _traderPurchasesAreFoundInRaidOverride ?? (_traderConfig?.PurchasesAreFoundInRaid == true);

    public IReadOnlyList<long> GetPmcLevelCumulativeXp()
    {
        if (_expTableDeltasOverride is not null)
        {
            return ComputeCumulativeXp(_expTableDeltasOverride);
        }

        var expTable = _globals?.Configuration?.Exp?.Level?.ExperienceTable;
        if (expTable is null || expTable.Length == 0)
        {
            return Array.Empty<long>();
        }

        return ComputeCumulativeXp(expTable.Select(static entry => entry?.Experience ?? 0));
    }

    public IReadOnlyList<TraderLoyaltyThresholdDto> GetTraderLoyaltyThresholds(string traderId)
    {
        if (string.IsNullOrWhiteSpace(traderId) || _traders is null)
        {
            return Array.Empty<TraderLoyaltyThresholdDto>();
        }

        var trimmed = traderId.Trim();
        if (!MongoId.IsValidMongoId(trimmed))
        {
            return Array.Empty<TraderLoyaltyThresholdDto>();
        }

        if (!_traders.TryGetValue(new MongoId(trimmed.ToLowerInvariant()), out var trader)
            && !_traders.TryGetValue(new MongoId(trimmed), out trader))
        {
            return Array.Empty<TraderLoyaltyThresholdDto>();
        }

        var levels = trader?.Base?.LoyaltyLevels;
        if (levels is null || levels.Count == 0)
        {
            return Array.Empty<TraderLoyaltyThresholdDto>();
        }

        var result = new List<TraderLoyaltyThresholdDto>(levels.Count);
        for (var i = 0; i < levels.Count; i++)
        {
            var level = levels[i];
            if (level is null)
            {
                continue;
            }

            result.Add(new TraderLoyaltyThresholdDto(
                LoyaltyLevel: i + 1,
                MinLevel: level.MinLevel,
                MinSalesSum: (double)level.MinSalesSum,
                MinStanding: level.MinStanding));
        }

        return result;
    }

    internal static IReadOnlyList<long> ComputeCumulativeXp(IEnumerable<int> expDeltas)
    {
        var deltas = expDeltas as IReadOnlyList<int> ?? expDeltas.ToArray();
        if (deltas.Count == 0)
        {
            return Array.Empty<long>();
        }

        var cumulative = new long[deltas.Count];
        cumulative[0] = 0;
        for (var i = 1; i < deltas.Count; i++)
        {
            var delta = deltas[i] > 0 ? (long)deltas[i] : 0L;
            cumulative[i] = cumulative[i - 1] + delta;
        }

        return cumulative;
    }
}
