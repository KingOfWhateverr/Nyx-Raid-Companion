using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Traders;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Ui;

internal static class RaidBoardUiMetadataHelper
{
    internal const string CollectorQuestId = "5c51aac186f77432ea65c552";
    private const string FactoryDayMapId = "factory4_day";
    private const string FactoryNightMapId = "factory4_night";
    private const int FallbackLocationOrderBase = 200;
    private const int UnknownMapOrder = 900;
    private const int DiagnosticsMapOrder = 1_000;

    private static readonly IReadOnlySet<string> s_syntheticMapIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        MapConstants.AnyLocationId,
        MapConstants.SkillId,
        MapConstants.QuestId,
        MapConstants.LoyaltyId,
        MapConstants.GunsmithId,
        MapConstants.SellId,
        MapConstants.EquipmentId,
        MapConstants.HideoutId,
        MapConstants.HandInId,
        MapConstants.ArenaId,
        MapConstants.NoMapId,
    };

    private static readonly IReadOnlyDictionary<string, int> s_mapBucketUiOrder =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [MapConstants.AnyLocationId] = 0,
            [MapConstants.SkillId] = 1,
            [MapConstants.QuestId] = 2,
            [MapConstants.LoyaltyId] = 3,
            [MapConstants.GunsmithId] = 4,
            [MapConstants.SellId] = 5,
            [MapConstants.EquipmentId] = 6,
            [MapConstants.HideoutId] = 7,
            [MapConstants.HandInId] = 8,

            ["sandbox"] = 100,
            ["bigmap"] = 101,
            [FactoryDayMapId] = 102,
            [FactoryNightMapId] = 102,
            ["woods"] = 103,
            ["shoreline"] = 104,
            ["interchange"] = 105,
            ["tarkovstreets"] = 106,
            ["rezervbase"] = 107,
            ["lighthouse"] = 108,
            ["laboratory"] = 109,
            ["terminal"] = 110,
            ["labyrinth"] = 111,
            [MapConstants.ArenaId] = 112,

            [MapConstants.NoMapId] = DiagnosticsMapOrder,
        };

    private static readonly IReadOnlyDictionary<string, string> s_mapBannerBaseNameByMapId =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["bigmap"] = "banner_bigmap",
            ["tarkovstreets"] = "banner_TarkovStreets",
            ["woods"] = "banner_woods",
            ["laboratory"] = "banner_laboratory",
            ["shoreline"] = "banner_shoreline",
            ["sandbox"] = "banner_Sandbox",
            ["rezervbase"] = "banner_RezervBase",
            ["lighthouse"] = "banner_lighthouse",
            ["interchange"] = "banner_interchange",
            ["labyrinth"] = "67eac0afef0822d52d09f6a5",
            [FactoryDayMapId] = "banner_factory4",
            [FactoryNightMapId] = "banner_factory4",
        };

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<TraderItemOfferDto>> s_emptyTraderOffers =
        new Dictionary<string, IReadOnlyList<TraderItemOfferDto>>(StringComparer.OrdinalIgnoreCase);

    private static readonly object MetadataGate = new();
    private static MetadataProjection? s_projection;

    private readonly record struct MetadataKey(
        string ModVersion, string IndexVersion, string LocaleCode,
        string HideoutVersion, string ProductionVersion, string KeyCatalogVersion);

    private sealed record MetadataProjection(
        MetadataKey Key,
        IReadOnlyList<object> Traders,
        IReadOnlyList<object> Maps,
        IReadOnlyList<string> SpecialItemTpls,
        IReadOnlyList<long> PmcLevelCumulativeXp,
        IReadOnlyDictionary<string, IReadOnlyList<TraderItemOfferDto>> TraderOffers);

    internal static object BuildMetaPayload(
        string modVersion,
        QuestTreeIndexResponseDto tree,
        QuestIndexProvider.IndexBuildStateSnapshot indexState,
        MapLocaleResolver mapLocale,
        TraderLocaleResolver traderLocale,
        TraderAvatarResolver traderAvatars,
        SptDisplayNameResolver displayNameResolver,
        SptProgressionMetadataProvider? progressionMetadata = null,
        SptMapExfilCatalog? mapExfilCatalog = null,
        SptTraderAssortOfferCatalog? traderAssortOffers = null,
        HideoutCatalogFileService? hideoutCatalog = null,
        HideoutProductionCatalogFileService? productionCatalog = null,
        QuestKeyCatalog? questKeyCatalog = null)
    {
        var hideoutVersion = string.Empty;
        var productionVersion = string.Empty;
        var areas = hideoutCatalog?.LoadAreas(out hideoutVersion);
        var recipes = productionCatalog?.LoadRecipes(out productionVersion);
        var localeCode = displayNameResolver.ActiveLocaleCode;
        var key = new MetadataKey(modVersion, tree.IndexVersion, localeCode,
            hideoutVersion, productionVersion, questKeyCatalog?.Version ?? string.Empty);

        MetadataProjection projection;
        lock (MetadataGate)
        {
            if (s_projection is null || s_projection.Key != key)
            {
                s_projection = new MetadataProjection(
                    key,
                    BuildTraderMetadataList(tree, traderLocale, traderAvatars, progressionMetadata),
                    BuildMapMetadataList(tree, mapLocale, mapExfilCatalog),
                    CollectSpecialItemTpls(tree, displayNameResolver),
                    progressionMetadata?.GetPmcLevelCumulativeXp() ?? Array.Empty<long>(),
                    traderAssortOffers?.GetOffersByTemplateIds(CollectTrackedItemTpls(tree, areas, recipes))
                        ?? s_emptyTraderOffers);
            }

            projection = s_projection;
        }

        return new
        {
            modVersion,
            indexVersion = tree.IndexVersion,
            localeCode,
            indexState = new
            {
                state = indexState.State,
                startedUtc = indexState.StartedUtc,
                completedUtc = indexState.CompletedUtc,
                lastError = indexState.LastError,
            },
            collectorQuestId = CollectorQuestId,
            pmcLevelCumulativeXp = projection.PmcLevelCumulativeXp,
            traders = projection.Traders,
            maps = projection.Maps,
            specialItemTpls = projection.SpecialItemTpls,
            traderOffers = projection.TraderOffers,
        };
    }

    internal static string CssSlug(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "none";
        }

        Span<char> buf = stackalloc char[value.Length];
        var n = 0;

        foreach (var ch in value)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                buf[n++] = char.ToLowerInvariant(ch);
                continue;
            }

            if (ch is ' ' or '_' or '-' && n > 0 && buf[n - 1] != '-')
            {
                buf[n++] = '-';
            }
        }

        if (n > 0 && buf[n - 1] == '-')
        {
            n--;
        }

        return n == 0 ? "none" : new string(buf[..n]);
    }

    internal static bool TryGetMapBannerAssetUrl(string? mapId, out string? assetUrl)
    {
        assetUrl = null;
        var normalized = NormalizeMapBucketId(mapId);
        if (string.IsNullOrWhiteSpace(normalized) || !s_mapBannerBaseNameByMapId.ContainsKey(normalized))
        {
            return false;
        }

        assetUrl = $"{RaidBoardRoutes.UiRoot}/assets/maps/{Uri.EscapeDataString(normalized)}";
        return true;
    }

    internal static bool TryResolveMapBannerAsset(string? mapId, out AssetFileDescriptor? asset)
    {
        asset = null;

        var normalized = NormalizeMapBucketId(mapId);
        if (string.IsNullOrWhiteSpace(normalized) ||
            !s_mapBannerBaseNameByMapId.TryGetValue(normalized, out var bannerBaseName) ||
            string.IsNullOrWhiteSpace(bannerBaseName))
        {
            return false;
        }

        var bannersDir = Path.Combine(AppContext.BaseDirectory, "SPT_Data", "images", "banners");
        var bannerPath = ResolveFirstExistingFile(bannersDir, bannerBaseName);
        if (string.IsNullOrWhiteSpace(bannerPath))
        {
            return false;
        }

        return TryDescribeAssetFile(bannerPath, out asset);
    }

    internal static bool TryDescribeAssetFile(string? filePath, out AssetFileDescriptor? asset)
    {
        asset = null;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            var file = new FileInfo(filePath);
            if (!file.Exists || file.Length == 0)
            {
                return false;
            }

            asset = new AssetFileDescriptor(
                file.FullName,
                GetImageContentType(file.FullName),
                file.Length,
                file.LastWriteTimeUtc);
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static string? NormalizeMapBucketId(string? mapId)
    {
        if (string.IsNullOrWhiteSpace(mapId))
        {
            return null;
        }

        var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId.Trim()) ?? mapId.Trim();
        if (string.Equals(canonical, FactoryNightMapId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(canonical, FactoryDayMapId, StringComparison.OrdinalIgnoreCase))
        {
            return FactoryDayMapId;
        }

        return canonical;
    }

    internal static int GetMapUiOrderIndex(string? mapId)
    {
        if (string.IsNullOrWhiteSpace(mapId))
        {
            return UnknownMapOrder;
        }

        var normalized = NormalizeMapBucketId(mapId) ?? mapId.Trim();
        if (s_mapBucketUiOrder.TryGetValue(normalized, out var explicitOrder))
        {
            return explicitOrder;
        }

        var registryOrder = MapIdentityRegistry.GetUiOrderIndex(normalized);
        return registryOrder == int.MaxValue
            ? UnknownMapOrder
            : FallbackLocationOrderBase + registryOrder;
    }

    private static IReadOnlyList<object> BuildTraderMetadataList(
        QuestTreeIndexResponseDto tree,
        TraderLocaleResolver traderLocale,
        TraderAvatarResolver traderAvatars,
        SptProgressionMetadataProvider? progressionMetadata)
    {
        return tree.Traders
            .Where(t => !string.IsNullOrWhiteSpace(t.TraderId))
            .Select(t =>
            {
                var name = !string.IsNullOrWhiteSpace(t.Name)
                    ? t.Name!
                    : traderLocale.GetNickname(t.TraderId);
                var order = TraderIdentityRegistry.GetUiOrderIndex(t.TraderId);
                var avatarUrl = traderAvatars.TryGetAvatarFilePath(t.TraderId, out _)
                    ? $"{RaidBoardRoutes.UiRoot}/assets/traders/{Uri.EscapeDataString(t.TraderId)}"
                    : null;
                var slug = TraderIdentityRegistry.TryGetCanonicalSlug(t.TraderId);
                if (string.IsNullOrWhiteSpace(slug))
                {
                    var css = CssSlug(name);
                    slug = string.Equals(css, "none", StringComparison.Ordinal)
                        ? $"trader-{t.TraderId.Trim().ToLowerInvariant()}"
                        : css;
                }

                var loyaltyThresholds = progressionMetadata?.GetTraderLoyaltyThresholds(t.TraderId)
                    ?? Array.Empty<TraderLoyaltyThresholdDto>();

                return new
                {
                    traderId = t.TraderId,
                    name,
                    slug,
                    order,
                    avatarUrl,
                    loyaltyThresholds,
                };
            })
            .OrderBy(t => t.order)
            .ThenBy(t => t.name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.traderId, StringComparer.OrdinalIgnoreCase)
            .Cast<object>()
            .ToArray();
    }

    private static IReadOnlyList<object> BuildMapMetadataList(
        QuestTreeIndexResponseDto tree,
        MapLocaleResolver mapLocale,
        SptMapExfilCatalog? mapExfilCatalog = null)
    {
        var mapIds = new HashSet<string>(s_mapBucketUiOrder.Keys, StringComparer.OrdinalIgnoreCase);
        mapIds.Remove(FactoryNightMapId);

        foreach (var quest in tree.Traders.SelectMany(t => t.Quests))
        {
            foreach (var objective in CollectAllObjectiveNodes(quest.Objectives))
            {
                if (!string.IsNullOrWhiteSpace(objective.Map?.Id))
                {
                    var normalized = NormalizeMapBucketId(objective.Map.Id);
                    if (!string.IsNullOrWhiteSpace(normalized))
                    {
                        mapIds.Add(normalized);
                    }
                }

                if (objective.Map?.Ids is null)
                {
                    continue;
                }

                foreach (var candidateId in objective.Map.Ids)
                {
                    var normalized = NormalizeMapBucketId(candidateId);
                    if (!string.IsNullOrWhiteSpace(normalized))
                    {
                        mapIds.Add(normalized);
                    }
                }
            }
        }

        return mapIds
            .Select(mapId =>
            {
                var name = mapLocale.GetDisplayName(mapId);
                var order = GetMapUiOrderIndex(mapId);
                var isSynthetic = s_syntheticMapIds.Contains(mapId);
                TryGetMapBannerAssetUrl(mapId, out var bannerUrl);
                var exfils = isSynthetic
                    ? Array.Empty<MapExfilDto>()
                    : (mapExfilCatalog?.GetExfilsForMap(mapId) ?? Array.Empty<MapExfilDto>());

                return new
                {
                    mapId,
                    name,
                    order,
                    bannerUrl,
                    isSynthetic,
                    exfils,
                };
            })
            .OrderBy(m => m.order)
            .ThenBy(m => m.name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.mapId, StringComparer.OrdinalIgnoreCase)
            .Cast<object>()
            .ToArray();
    }

    private static IReadOnlyList<string> CollectSpecialItemTpls(
        QuestTreeIndexResponseDto tree,
        SptDisplayNameResolver displayNameResolver)
    {
        var specialTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void ConsiderTpl(string? tpl)
        {
            var trimmed = tpl?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && displayNameResolver.IsSpecialItemTpl(trimmed))
            {
                specialTpls.Add(trimmed);
            }
        }

        foreach (var quest in tree.Traders.SelectMany(t => t.Quests))
        {
            foreach (var objective in CollectAllObjectiveNodes(quest.Objectives))
            {
                if (objective.RequiredItems is null)
                {
                    continue;
                }

                foreach (var req in objective.RequiredItems)
                {
                    foreach (var tpl in req.TargetItemTpls)
                    {
                        ConsiderTpl(tpl);
                    }
                }
            }

            foreach (var reward in quest.Rewards.Concat(quest.StartingItems))
            {
                ConsiderTpl(reward.SourceItemTpl);
            }
        }

        return specialTpls
            .OrderBy(tpl => tpl, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static HashSet<string> CollectTrackedItemTpls(
        QuestTreeIndexResponseDto tree,
        IReadOnlyList<HideoutAreaDefinition>? areas,
        IReadOnlyList<HideoutProductionRecipeDefinition>? recipes)
    {
        var trackedTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddTpl(string? tpl)
        {
            var trimmed = tpl?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                trackedTpls.Add(trimmed);
            }
        }

        foreach (var quest in tree.Traders.SelectMany(t => t.Quests))
        {
            foreach (var objective in CollectAllObjectiveNodes(quest.Objectives))
            {
                if (objective.RequiredItems is not null)
                {
                    foreach (var req in objective.RequiredItems)
                    {
                        foreach (var tpl in req.TargetItemTpls)
                        {
                            AddTpl(tpl);
                        }
                    }
                }

                if (objective.WeaponAssembly is not null)
                {
                    foreach (var tpl in objective.WeaponAssembly.TargetItemTpls)
                    {
                        AddTpl(tpl);
                    }

                    foreach (var tpl in objective.WeaponAssembly.ContainsItemTpls)
                    {
                        AddTpl(tpl);
                    }
                }
            }

            foreach (var reward in quest.Rewards.Concat(quest.StartingItems))
            {
                AddTpl(reward.SourceItemTpl);
            }

            if (quest.RequiredKeys is { Count: > 0 })
            {
                foreach (var keyReq in quest.RequiredKeys)
                {
                    AddTpl(keyReq.TemplateId);
                }
            }
        }

        if (areas is not null)
        {
            foreach (var area in areas)
            {
                foreach (var stage in area.Stages.Values)
                {
                    foreach (var req in stage.Requirements)
                    {
                        if (string.Equals(req.Kind?.Trim(), "Item", StringComparison.OrdinalIgnoreCase))
                        {
                            AddTpl(ProfileValueReader.GetString(req.Payload, "templateId"));
                        }
                    }
                }
            }
        }

        if (recipes is not null)
        {
            foreach (var recipe in recipes)
            {
                AddTpl(recipe.EndProductTpl);

                foreach (var req in recipe.Requirements)
                {
                    var kind = req.Kind?.Trim();
                    if (string.Equals(kind, "Item", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(kind, "Tool", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(kind, "Resource", StringComparison.OrdinalIgnoreCase))
                    {
                        AddTpl(ProfileValueReader.GetString(req.Payload, "templateId"));
                    }
                }
            }
        }

        return trackedTpls;
    }

    private static IEnumerable<QuestConditionNodeDto> CollectAllObjectiveNodes(
        IReadOnlyList<QuestConditionNodeDto>? roots)
    {
        if (roots is null || roots.Count == 0)
        {
            yield break;
        }

        var stack = new Stack<QuestConditionNodeDto>(roots);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;

            if (node.Children is not { Count: > 0 })
            {
                continue;
            }

            foreach (var child in node.Children)
            {
                stack.Push(child);
            }
        }
    }

    private static string? ResolveFirstExistingFile(string directory, string baseName)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(baseName))
        {
            return null;
        }

        try
        {
            if (!Directory.Exists(directory))
            {
                return null;
            }

            foreach (var candidate in Directory.EnumerateFiles(directory, baseName + ".*", SearchOption.TopDirectoryOnly))
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static string GetImageContentType(string path)
    {
        var ext = Path.GetExtension(path)?.ToLowerInvariant();
        return ext switch
        {
            ".png" => "image/png",
            ".jpg" => "image/jpeg",
            ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            _ => "application/octet-stream",
        };
    }

    internal sealed record AssetFileDescriptor(
        string FilePath,
        string ContentType,
        long Length,
        DateTime LastWriteUtc);
}
