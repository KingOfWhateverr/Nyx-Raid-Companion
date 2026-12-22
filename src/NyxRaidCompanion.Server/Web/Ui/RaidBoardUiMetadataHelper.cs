using System;
using System.Collections.Frozen;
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
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Web.Ui;

// Share map, trader and item metadata across Raid Board requests. The cache key tracks
// locale, side and catalog revisions because these can change independently of the task tree.
internal static class RaidBoardUiMetadataHelper
{
    internal const string CollectorTaskId = "5c51aac186f77432ea65c552";
    private const string FactoryDayMapId = "factory4_day";
    private const string FactoryNightMapId = "factory4_night";
    private const int FallbackLocationOrderBase = 200;
    private const int UnknownMapOrder = 900;
    private const int DiagnosticsMapOrder = 1_000;

    private static readonly IReadOnlySet<string> s_syntheticMapIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        MapConstants.AnyLocationId,
        MapConstants.SkillId,
        MapConstants.TaskId,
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
            [MapConstants.TaskId] = 2,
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
            ["icebreaker"] = 112,
            [MapConstants.ArenaId] = 113,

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
    private static readonly List<MetadataProjection> s_projections = [];

    private readonly record struct MetadataKey(
        string ModVersion, string IndexVersion, string LocaleCode,
        string HideoutVersion, string ProductionVersion, string KeyCatalogVersion,
        string StoryIndexVersion,
        string SideToken, long? HandbookEpoch, long? StockRevision, long? ExfilEpoch, bool HasItemTemplateCatalog,
        int FleaMarketMinLevel, bool TraderPurchasesAreFoundInRaid);

    private sealed record MetadataProjection(
        MetadataKey Key,
        FrozenSet<string> BaseTrackedTpls,
        IReadOnlyList<object> Traders,
        IReadOnlyList<object> Maps,
        IReadOnlyList<string> SpecialItemTpls,
        IReadOnlyList<long> PmcLevelCumulativeXp,
        IReadOnlyDictionary<string, IReadOnlyList<TraderItemOfferDto>> TraderOffers,
        IReadOnlyDictionary<string, object> ItemHandbook,
        int FleaMarketMinLevel,
        bool TraderPurchasesAreFoundInRaid);

    internal static void InvalidateCache()
    {
        lock (MetadataGate)
        {
            s_projections.Clear();
        }
    }

    internal static object BuildMetaPayload(
        string modVersion,
        TaskTreeIndexResponseDto tree,
        TaskIndexProvider.IndexBuildStateSnapshot indexState,
        MapLocaleResolver mapLocale,
        TraderLocaleResolver traderLocale,
        TraderAvatarResolver traderAvatars,
        SptDisplayNameResolver displayNameResolver,
        SptProgressionMetadataProvider? progressionMetadata = null,
        SptMapExfilCatalog? mapExfilCatalog = null,
        SptTraderAssortOfferCatalog? traderAssortOffers = null,
        HideoutCatalogFileService? hideoutCatalog = null,
        HideoutProductionCatalogFileService? productionCatalog = null,
        TaskKeyCatalog? taskKeyCatalog = null,
        string? activeSide = null,
        HandbookAssetAndPriceCatalog? handbookCatalog = null,
        object? selectedPmc = null,
        SptItemTemplateCatalog? itemTemplateCatalog = null,
        JsonUtil? jsonUtil = null,
        LocationTable? locations = null,
        StoryIndexResponseDto? storyIndex = null)
    {
        var hideoutVersion = string.Empty;
        var productionVersion = string.Empty;
        var areas = hideoutCatalog?.LoadAreas(out hideoutVersion);
        var recipes = productionCatalog?.LoadRecipes(out productionVersion);
        var localeCode = displayNameResolver.ActiveLocaleCode;
        var sideToken = TaskIndexProvider.NormalizeSideToken(activeSide);
        var fleaMarketMinLevel = progressionMetadata?.GetFleaMarketMinLevel() ?? 15;
        var traderPurchasesAreFoundInRaid = progressionMetadata?.GetTraderPurchasesAreFoundInRaid() ?? false;
        var key = new MetadataKey(modVersion, tree.IndexVersion, localeCode,
            hideoutVersion, productionVersion, taskKeyCatalog?.Version ?? string.Empty,
            storyIndex?.StoryIndexVersion ?? string.Empty, sideToken,
            handbookCatalog?.CacheEpoch, traderAssortOffers?.StockRevision, mapExfilCatalog?.CacheEpoch, itemTemplateCatalog is not null,
            fleaMarketMinLevel, traderPurchasesAreFoundInRaid);

        MetadataProjection projection;
        lock (MetadataGate)
        {
            var cached = s_projections.Find(entry => entry.Key == key);
            if (cached is null)
            {
                var trackedTpls = CollectTrackedItemTpls(tree, areas, recipes, storyIndex);
                ProfileRequiredItemInventorySnapshotProvider.AddExfilTemplateIds(trackedTpls, tree, mapExfilCatalog);
                var offers = traderAssortOffers?.GetOffersByTemplateIds(trackedTpls) ?? s_emptyTraderOffers;
                ProfileRequiredItemInventorySnapshotProvider.AddBarterCostTemplateIds(trackedTpls, offers, itemTemplateCatalog);
                cached = new MetadataProjection(
                    key,
                    trackedTpls.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
                    BuildTraderMetadataList(tree, traderLocale, traderAvatars, progressionMetadata),
                    BuildMapMetadataList(tree, mapLocale, mapExfilCatalog, locations),
                    CollectSpecialItemTpls(tree, displayNameResolver),
                    progressionMetadata?.GetPmcLevelCumulativeXp() ?? Array.Empty<long>(),
                    offers,
                    BuildItemHandbookMetadata(trackedTpls, handbookCatalog),
                    fleaMarketMinLevel,
                    traderPurchasesAreFoundInRaid);
                if (handbookCatalog is null || handbookCatalog.IsLoaded || trackedTpls.Count == 0)
                {
                    if (s_projections.Count == 4)
                    {
                        s_projections.RemoveAt(0);
                    }
                    s_projections.Add(cached);
                }
            }
            projection = cached;
        }

        var traderOffers = projection.TraderOffers;
        var itemHandbook = projection.ItemHandbook;

        if (selectedPmc is not null)
        {
            var repeatableTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ProfileRequiredItemInventorySnapshotProvider.AddRepeatableTemplateIds(selectedPmc, repeatableTpls, jsonUtil);
            repeatableTpls.ExceptWith(projection.BaseTrackedTpls);

            if (repeatableTpls.Count > 0)
            {
                var extraOffers = traderAssortOffers?.GetOffersByTemplateIds(repeatableTpls);
                if (extraOffers is { Count: > 0 })
                {
                    var mergedOffers = new Dictionary<string, IReadOnlyList<TraderItemOfferDto>>(
                        projection.TraderOffers.Count + extraOffers.Count,
                        StringComparer.OrdinalIgnoreCase);
                    foreach (var (tpl, offerList) in projection.TraderOffers)
                    {
                        mergedOffers[tpl] = offerList;
                    }

                    foreach (var (tpl, offerList) in extraOffers)
                    {
                        mergedOffers[tpl] = offerList;
                    }

                    traderOffers = mergedOffers;
                    ProfileRequiredItemInventorySnapshotProvider.AddBarterCostTemplateIds(
                        repeatableTpls,
                        extraOffers,
                        itemTemplateCatalog);
                    repeatableTpls.ExceptWith(projection.BaseTrackedTpls);
                }

                if (handbookCatalog is not null && repeatableTpls.Count > 0)
                {
                    var extraHandbook = BuildItemHandbookMetadata(repeatableTpls, handbookCatalog);
                    if (extraHandbook.Count > 0)
                    {
                        var mergedHandbook = new Dictionary<string, object>(
                            projection.ItemHandbook.Count + extraHandbook.Count,
                            StringComparer.OrdinalIgnoreCase);
                        foreach (var (tpl, entry) in projection.ItemHandbook)
                        {
                            mergedHandbook[tpl] = entry;
                        }

                        foreach (var (tpl, entry) in extraHandbook)
                        {
                            mergedHandbook[tpl] = entry;
                        }

                        itemHandbook = mergedHandbook;
                    }
                }
            }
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
            collectorTaskId = CollectorTaskId,
            fleaMarketMinLevel = projection.FleaMarketMinLevel,
            traderPurchasesAreFoundInRaid = projection.TraderPurchasesAreFoundInRaid,
            pmcLevelCumulativeXp = projection.PmcLevelCumulativeXp,
            traders = projection.Traders,
            maps = projection.Maps,
            specialItemTpls = projection.SpecialItemTpls,
            traderOffers,
            itemHandbook,
        };
    }

    private static Dictionary<string, object> BuildItemHandbookMetadata(
        HashSet<string> trackedTpls,
        HandbookAssetAndPriceCatalog? handbookCatalog)
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (handbookCatalog is null || trackedTpls.Count == 0)
        {
            return result;
        }

        foreach (var tpl in trackedTpls)
        {
            if (!handbookCatalog.TryGetItemMetadata(tpl, out var meta))
            {
                continue;
            }

            var iconFile = string.IsNullOrWhiteSpace(meta.IconFileName) ? null : meta.IconFileName;
            if (iconFile is null && meta.PriceRub <= 0d)
            {
                continue;
            }

            result[tpl] = new
            {
                icon = iconFile,
                iconUrl = iconFile is not null
                    ? $"{RaidBoardRoutes.UiRoot}/assets/handbook/{Uri.EscapeDataString(iconFile)}"
                    : null,
                priceRub = meta.PriceRub,
            };
        }

        return result;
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

    internal static bool TryGetMapBannerAssetUrl(string? mapId, out string? assetUrl, LocationTable? locations = null)
    {
        assetUrl = null;
        var normalized = NormalizeMapBucketId(mapId);
        if (string.IsNullOrWhiteSpace(normalized) || (GetBannerPath(locations, normalized) is null && !s_mapBannerBaseNameByMapId.ContainsKey(normalized)))
        {
            return false;
        }

        assetUrl = $"{RaidBoardRoutes.UiRoot}/assets/maps/{Uri.EscapeDataString(normalized)}";
        return true;
    }

    private static string? GetBannerPath(LocationTable? locations, string mapId)
    {
        if (locations is null) return null;
        foreach (var (key, location) in locations.GetDictionary())
        {
            if (mapId.Equals(location?.Base?.Id, StringComparison.OrdinalIgnoreCase)
                || mapId.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                var path = location?.Base?.Banners?.FirstOrDefault()?.Picture?.Path;
                if (!string.IsNullOrWhiteSpace(path)) return path;
            }
        }

        return null;
    }

    internal static bool TryResolveMapBannerAsset(string? mapId, out AssetFileDescriptor? asset,
        LocationTable? locations = null, string? dataDirectory = null)
    {
        asset = null;
        var normalized = NormalizeMapBucketId(mapId);
        if (string.IsNullOrWhiteSpace(normalized)) return false;

        var sptData = dataDirectory ?? Path.Combine(AppContext.BaseDirectory, "SPT_Data");
        var bannersDir = Path.Combine(sptData, "images", "banners");
        string? bannerPath;
        if (GetBannerPath(locations, normalized) is { } path)
        {
            if (!ImageAssetPathResolver.TryGetFileName(path, out var fileName)
                || Path.GetExtension(fileName).ToLowerInvariant() is not (".jpg" or ".png" or ".webp"))
            {
                return false;
            }

            bannerPath = ImageAssetPathResolver.GetContainedImage(Path.Combine(bannersDir, fileName), sptData);
        }
        else
        {
            if (!s_mapBannerBaseNameByMapId.TryGetValue(normalized, out var baseName)) return false;
            bannerPath = ResolveFirstExistingFile(bannersDir, baseName, sptData);
        }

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
            if (!SptImageFiles.IsImageExtension(file.Name) || !file.Exists || file.Length == 0)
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
        TaskTreeIndexResponseDto tree,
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
        TaskTreeIndexResponseDto tree,
        MapLocaleResolver mapLocale,
        SptMapExfilCatalog? mapExfilCatalog = null, LocationTable? locations = null)
    {
        var mapIds = new HashSet<string>(s_mapBucketUiOrder.Keys, StringComparer.OrdinalIgnoreCase);
        mapIds.Remove(FactoryNightMapId);

        foreach (var task in tree.Traders.SelectMany(t => t.Tasks))
        {
            foreach (var objective in CollectAllObjectiveNodes(task.Objectives))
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
                TryGetMapBannerAssetUrl(mapId, out var bannerUrl, locations);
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
        TaskTreeIndexResponseDto tree,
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

        foreach (var task in tree.Traders.SelectMany(t => t.Tasks))
        {
            foreach (var objective in CollectAllObjectiveNodes(task.Objectives))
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

            foreach (var reward in task.Rewards.Concat(task.StartingItems))
            {
                ConsiderTpl(reward.SourceItemTpl);
            }
        }

        return specialTpls
            .OrderBy(tpl => tpl, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static HashSet<string> CollectTrackedItemTpls(
        TaskTreeIndexResponseDto tree,
        IReadOnlyList<HideoutAreaDefinition>? areas,
        IReadOnlyList<HideoutProductionRecipeDefinition>? recipes,
        StoryIndexResponseDto? storyIndex = null)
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

        foreach (var task in tree.Traders.SelectMany(t => t.Tasks))
        {
            foreach (var objective in CollectAllObjectiveNodes(task.Objectives))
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

                trackedTpls.UnionWith(ProfileRequiredItemInventorySnapshotProvider.EnumerateRaidConstraintTemplateIds(objective.RaidConstraints));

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

            foreach (var reward in task.Rewards.Concat(task.StartingItems))
            {
                AddTpl(reward.SourceItemTpl);
            }

            if (task.RequiredKeys is { Count: > 0 })
            {
                foreach (var keyReq in task.RequiredKeys)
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

        ProfileRequiredItemInventorySnapshotProvider.AddStoryTemplateIds(storyIndex, trackedTpls);

        return trackedTpls;
    }

    private static IEnumerable<TaskConditionNodeDto> CollectAllObjectiveNodes(
        IReadOnlyList<TaskConditionNodeDto>? roots)
    {
        if (roots is null || roots.Count == 0)
        {
            yield break;
        }

        var stack = new Stack<TaskConditionNodeDto>(roots);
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

    private static string? ResolveFirstExistingFile(string directory, string baseName, string root)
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
                if (ImageAssetPathResolver.GetContainedImage(candidate, root) is { } contained)
                {
                    return contained;
                }
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    internal static string GetImageContentType(string path)
    {
        var ext = Path.GetExtension(path)?.ToLowerInvariant();
        return ext switch
        {
            ".png" => "image/png",
            ".jpg" => "image/jpeg",
            ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            _ => "application/octet-stream",
        };
    }

    internal sealed record AssetFileDescriptor(
        string FilePath,
        string ContentType,
        long Length,
        DateTime LastWriteUtc);
}
