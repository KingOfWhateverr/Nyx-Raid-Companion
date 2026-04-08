using System;
using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Traders;

/// <summary>
/// Trader ids, aliases, and UI ordering for vanilla Tarkov traders.
/// </summary>
/// <remarks>
/// Modded traders are not registered here yet.
/// </remarks>
public static class TraderIdentityRegistry
{
    // Vanilla trader ids used by EFT/SPT quest data and locale keys.
    /// <summary>Prapor trader id.</summary>
    public const string Prapor = "54cb50c76803fa8b248b4571";
    /// <summary>Therapist trader id.</summary>
    public const string Therapist = "54cb57776803fa99248b456e";
    /// <summary>Fence trader id.</summary>
    public const string Fence = "579dc571d53a0658a154fbec";
    /// <summary>Skier trader id.</summary>
    public const string Skier = "58330581ace78e27b8b10cee";
    /// <summary>Peacekeeper trader id.</summary>
    public const string Peacekeeper = "5935c25fb3acc3127c3d8cd9";
    /// <summary>Mechanic trader id.</summary>
    public const string Mechanic = "5a7c2eca46aef81a7ca2145d";
    /// <summary>Ragman trader id.</summary>
    public const string Ragman = "5ac3b934156ae10c4430e83c";
    /// <summary>Jaeger trader id.</summary>
    public const string Jaeger = "5c0647fdd443bc2504c2d371";
    /// <summary>Lightkeeper trader id.</summary>
    public const string Lightkeeper = "638f541a29ffd1183d187f57";

    // In-raid / special traders.
    /// <summary>BtrDriver trader id.</summary>
    public const string BtrDriver = "656f0f98d80a697f855d34b1";
    /// <summary>Ref trader id.</summary>
    public const string Ref = "6617beeaa9cfa777ca915b7c";

    /// <summary>
    /// Vanilla trader ids in stable UI order.
    /// </summary>
    public static readonly IReadOnlyList<string> VanillaIdsInUiOrder = new List<string>
    {
        Prapor,
        Therapist,
        Skier,
        Peacekeeper,
        Mechanic,
        Ragman,
        Jaeger,
        BtrDriver,
        Ref,
        Lightkeeper,
        Fence,
    };

    private static readonly Dictionary<string, int> s_uiOrderIndex = BuildUiOrderIndex();

    private static readonly Dictionary<string, string> s_aliasToTraderId =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Common short aliases.
            ["prapor"] = Prapor,
            ["therapist"] = Therapist,
            ["fence"] = Fence,
            ["skier"] = Skier,
            ["peacekeeper"] = Peacekeeper,
            ["mechanic"] = Mechanic,
            ["ragman"] = Ragman,
            ["jaeger"] = Jaeger,
            ["lightkeeper"] = Lightkeeper,
            ["caretaker"] = Lightkeeper,
            ["btr"] = BtrDriver,
            ["btr-driver"] = BtrDriver,
            ["ref"] = Ref,
        };

    /// <summary>
    /// Attempts to resolve a trader id from an id or known alias.
    /// Returns <c>null</c> when the input cannot be resolved.
    /// </summary>
    public static string? TryResolveTraderId(string? traderIdOrAlias)
    {
        if (string.IsNullOrWhiteSpace(traderIdOrAlias))
        {
            return null;
        }

        var token = traderIdOrAlias.Trim();

        // Direct id.
        if (s_uiOrderIndex.TryGetValue(token, out _))
        {
            return token;
        }

        if (s_aliasToTraderId.TryGetValue(token, out var id) && !string.IsNullOrWhiteSpace(id))
        {
            return id;
        }

        return null;
    }

    /// <summary>
    /// Returns a stable UI ordering index for a trader id or alias.
    /// Unknown ids are sorted after known ids.
    /// </summary>
    public static int GetUiOrderIndex(string? traderIdOrAlias)
    {
        var id = TryResolveTraderId(traderIdOrAlias);
        if (id is null)
        {
            return int.MaxValue;
        }

        return s_uiOrderIndex.TryGetValue(id, out var idx) ? idx : int.MaxValue;
    }

    private static Dictionary<string, int> BuildUiOrderIndex()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < VanillaIdsInUiOrder.Count; i++)
        {
            d[VanillaIdsInUiOrder[i]] = i;
        }

        return d;
    }
}
