using System;
using System.Collections.Generic;

namespace NyxRaidCompanion.Core.Traders;

// Vanilla trader ids and stable UI order. Modded traders are intentionally not registered here yet.
public static class TraderIdentityRegistry
{
    // Vanilla trader ids used by EFT/SPT task data and locale keys.
    public const string Prapor = "54cb50c76803fa8b248b4571";
    public const string Therapist = "54cb57776803fa99248b456e";
    public const string Fence = "579dc571d53a0658a154fbec";
    public const string Skier = "58330581ace78e27b8b10cee";
    public const string Peacekeeper = "5935c25fb3acc3127c3d8cd9";
    public const string Mechanic = "5a7c2eca46aef81a7ca2145d";
    public const string Ragman = "5ac3b934156ae10c4430e83c";
    public const string Jaeger = "5c0647fdd443bc2504c2d371";
    public const string Lightkeeper = "638f541a29ffd1183d187f57";

    public const string PlayerSelfTraderId = "67f7af56c117b6140af2a607";

    public static bool IsPlayerSelfTrader(string? traderId)
        => string.Equals(traderId?.Trim(), PlayerSelfTraderId, StringComparison.OrdinalIgnoreCase);

    // In-raid / special traders.
    public const string BtrDriver = "656f0f98d80a697f855d34b1";
    public const string Ref = "6617beeaa9cfa777ca915b7c";

    // EFT 1.0 storyline-only NPCs (excluded from VanillaIdsInUiOrder so the regular trader rail stays clean).
    public const string StorySystem = "67f7af56c117b6140af2a607";
    public const string StoryAlt = "6864e812f9fe664cb8b8e152";
    public const string MrKerman = "688246518448b05efd61d461";
    public const string Voevoda = "688246958448b05efd61d462";
    public const string Taran = "68fe15910f29ba3fdbba9d54";
    public const string RadioStation = "68fe15990f29ba3fdbba9d55";
    public const string Survivor = "69e0d6cc77b63940375b9173";

    private static readonly HashSet<string> s_storyOnlyNpcIds = new(StringComparer.OrdinalIgnoreCase)
    {
        StorySystem,
        StoryAlt,
        MrKerman,
        Voevoda,
        Taran,
        RadioStation,
        Survivor,
    };

    public static bool IsStoryOnlyNpc(string? traderId)
        => !string.IsNullOrWhiteSpace(traderId) && s_storyOnlyNpcIds.Contains(traderId.Trim());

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

    private static readonly Dictionary<string, string> s_traderIdToSlug =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [Prapor] = "prapor",
            [Therapist] = "therapist",
            [Fence] = "fence",
            [Skier] = "skier",
            [Peacekeeper] = "peacekeeper",
            [Mechanic] = "mechanic",
            [Ragman] = "ragman",
            [Jaeger] = "jaeger",
            [Lightkeeper] = "lightkeeper",
            [BtrDriver] = "btr-driver",
            [Ref] = "ref",
            [StorySystem] = "story",
            [StoryAlt] = "story",
            [MrKerman] = "mr-kerman",
            [Voevoda] = "voevoda",
            [Taran] = "taran",
            [RadioStation] = "radio-station",
            [Survivor] = "survivor",
        };

    public static string? TryGetCanonicalSlug(string? traderId)
    {
        var resolvedId = TryResolveTraderId(traderId);
        if (resolvedId is null)
        {
            return null;
        }

        return s_traderIdToSlug.TryGetValue(resolvedId, out var slug) ? slug : null;
    }

    public static string? TryResolveTraderId(string? traderIdOrAlias)
    {
        if (string.IsNullOrWhiteSpace(traderIdOrAlias))
        {
            return null;
        }

        var token = traderIdOrAlias.Trim();

        // Direct id (standard vanilla traders or EFT 1.0 storyline NPCs).
        if (s_uiOrderIndex.ContainsKey(token) || s_storyOnlyNpcIds.Contains(token))
        {
            return token;
        }

        if (s_aliasToTraderId.TryGetValue(token, out var id) && !string.IsNullOrWhiteSpace(id))
        {
            return id;
        }

        return null;
    }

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
