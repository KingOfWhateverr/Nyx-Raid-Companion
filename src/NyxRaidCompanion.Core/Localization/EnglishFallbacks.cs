using System;
using System.Collections.Generic;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Traders;

namespace NyxRaidCompanion.Core.Localization;

/// <summary>
/// English fallback strings for canonical identifiers.
/// 
/// Locale (global/&lt;lang&gt;.json) is the primary source of display strings.
/// These are only used when a locale key is missing or locale is unavailable.
/// </summary>
public static class EnglishFallbacks
{
    private static readonly Dictionary<string, string> s_mapNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["bigmap"] = "Customs",
            ["factory4_day"] = "Factory",
            ["factory4_night"] = "Factory (Night)",
            ["woods"] = "Woods",
            ["interchange"] = "Interchange",
            ["shoreline"] = "Shoreline",
            ["rezervbase"] = "Reserve",
            ["lighthouse"] = "Lighthouse",
            ["tarkovstreets"] = "Streets of Tarkov",
            ["laboratory"] = "The Lab",

            // Ground Zero (collapsed: sandbox_high -> sandbox)
            ["sandbox"] = "Ground Zero",

            // Optional / EFT 1.0+ content
            ["terminal"] = "Terminal",
            ["labyrinth"] = "Labyrinth",
            ["icebreaker"] = "Icebreaker",
        };

    private static readonly Dictionary<string, string> s_traderNicknames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [TraderIdentityRegistry.Prapor] = "Prapor",
            [TraderIdentityRegistry.Therapist] = "Therapist",
            [TraderIdentityRegistry.Fence] = "Fence",
            [TraderIdentityRegistry.Skier] = "Skier",
            [TraderIdentityRegistry.Peacekeeper] = "Peacekeeper",
            [TraderIdentityRegistry.Mechanic] = "Mechanic",
            [TraderIdentityRegistry.Ragman] = "Ragman",
            [TraderIdentityRegistry.Jaeger] = "Jaeger",
            [TraderIdentityRegistry.Lightkeeper] = "Lightkeeper",
            [TraderIdentityRegistry.BtrDriver] = "BTR Driver",
            [TraderIdentityRegistry.Ref] = "Ref",
            [TraderIdentityRegistry.StorySystem] = "Story",
            [TraderIdentityRegistry.StoryAlt] = "Story",
            [TraderIdentityRegistry.MrKerman] = "Mr. Kerman",
            [TraderIdentityRegistry.Voevoda] = "Voevoda",
            [TraderIdentityRegistry.Taran] = "Taran",
            [TraderIdentityRegistry.RadioStation] = "Radio Station",
            [TraderIdentityRegistry.Survivor] = "Survivor",
        };

    public static bool TryGetMapName(string? canonicalMapId, out string name)
    {
        name = string.Empty;

        if (string.IsNullOrWhiteSpace(canonicalMapId))
        {
            return false;
        }

        var canonical = MapIdentityRegistry.TryResolveCanonicalId(canonicalMapId) ?? canonicalMapId.Trim();
        return s_mapNames.TryGetValue(canonical, out name!) && !string.IsNullOrWhiteSpace(name);
    }

    public static bool TryGetTraderNickname(string? traderIdOrAlias, out string nickname)
    {
        nickname = string.Empty;

        if (string.IsNullOrWhiteSpace(traderIdOrAlias))
        {
            return false;
        }

        var traderId = TraderIdentityRegistry.TryResolveTraderId(traderIdOrAlias) ?? traderIdOrAlias.Trim();
        return s_traderNicknames.TryGetValue(traderId, out nickname!) && !string.IsNullOrWhiteSpace(nickname);
    }
}
