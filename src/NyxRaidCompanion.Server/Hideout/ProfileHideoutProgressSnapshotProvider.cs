using System;
using System.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Hideout;

// Match the PMC's hideout progress to area and production requirements. Edition and side
// can change the result, so check both before reusing a snapshot even without a cached tree.
[Injectable(InjectionType.Scoped)]
public sealed class ProfileHideoutProgressSnapshotProvider
{
    private const string ApiVersion = RaidBoardVersions.ApiVersion;
    private const string BitcoinFarmRecipeId = "5d5c205bd582a50d042a3c0e";
    private const string WaterCollectorRecipeId = "5d5589c1f934db045e6c5492";
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);
    private static readonly FrozenSet<string> CurrencyTemplateIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "5449016a4bdc2d6f028b456f", // Roubles
        "5696686a4bdc2da3298b456a", // Dollars
        "569668774bdc2da2298b4568", // Euros
        "59faff1d86f7746c51718c9c", // Physical Bitcoin
        "5d235b4d86f7742e017bc88a", // GP coin
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private const int MaxTemplateCacheEntries = 16;
    private static readonly object TemplateGate = new();
    private static readonly List<(string Catalog, string Production, FrozenSet<string> Ids, FrozenSet<string> FunctionalIds)> s_templates = [];

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly HideoutCatalogFileService _db;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SptDisplayNameResolver _display;
    private readonly FirInventoryCounter _fir;
    private readonly SkillDisplayNameResolver _skillDisplayNames;
    private readonly RaidBoardSnapshotCache _snapshotCache;
    private readonly HideoutProductionCatalogFileService? _productionCatalog;
    private readonly TaskIndexProvider? _taskIndexProvider;
    private readonly SaveServer? _saveServer;
    private readonly SptItemTemplateCatalog? _itemTemplateCatalog;
    private readonly TradersTable? _tradersTable;

    public ProfileHideoutProgressSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        HideoutCatalogFileService db,
        HideoutLocaleResolver hideoutLocale,
        SptDisplayNameResolver display,
        FirInventoryCounter fir,
        SkillDisplayNameResolver skillDisplayNames,
        RaidBoardSnapshotCache snapshotCache,
        HideoutProductionCatalogFileService? productionCatalog = null,
        TaskIndexProvider? taskIndexProvider = null,
        SaveServer? saveServer = null,
        SptItemTemplateCatalog? itemTemplateCatalog = null,
        TradersTable? tradersTable = null)
    {
        _profileResolver = profileResolver;
        _db = db;
        _hideoutLocale = hideoutLocale;
        _display = display;
        _fir = fir;
        _skillDisplayNames = skillDisplayNames;
        _snapshotCache = snapshotCache;
        _productionCatalog = productionCatalog;
        _taskIndexProvider = taskIndexProvider;
        _saveServer = saveServer;
        _itemTemplateCatalog = itemTemplateCatalog;
        _tradersTable = tradersTable;
    }

    internal static void InvalidateStaticCache()
    {
        lock (TemplateGate)
        {
            s_templates.Clear();
        }
    }

    public HideoutProgressVersionResponseDto BuildVersion(string? requestedProfileId = null)
    {
        return BuildVersion(PrepareSnapshot(requestedProfileId));
    }

    internal HideoutProgressVersionResponseDto BuildVersion(
        SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto tree)
        => BuildVersion(PrepareSnapshot(resolved, tree));

    internal PreparedHideoutProgressSnapshot PrepareSnapshot(string? requestedProfileId = null)
        => PrepareSnapshot(new SelectedPmcProfileResult(_profileResolver.Resolve(requestedProfileId)), tree: null);

    private PreparedHideoutProgressSnapshot PrepareSnapshot(
        SelectedPmcProfileResult resolved,
        TaskTreeIndexResponseDto? tree = null)
    {
        var localeCode = _display.ActiveLocaleCode;
        var profileEdition = ResolveProfileEdition(resolved);
        var effectiveTree = tree;
        if (effectiveTree is null && _taskIndexProvider is not null)
        {
            _taskIndexProvider.TryGetCachedTreeForProfile(resolved, out effectiveTree);
        }

        var currentProductionVersion = string.Empty;
        if (_productionCatalog is not null)
        {
            _ = _productionCatalog.LoadRecipes(resolved.ProfileId, out currentProductionVersion);
        }

        return _snapshotCache.GetOrCreate(
            $"hideout:{localeCode}",
            resolved.ProfileId,
            SnapshotCacheLifetime,
            () => LiveProfileSnapshotRetry.Run(() => PrepareSnapshotCore(resolved, localeCode, profileEdition, effectiveTree)),
            cached => string.Equals(cached.Version.Profile.Side, resolved.Profile.Side, StringComparison.OrdinalIgnoreCase)
                && string.Equals(cached.ProfileEdition, profileEdition, StringComparison.OrdinalIgnoreCase)
                && string.Equals(cached.ProductionCatalogVersion, currentProductionVersion, StringComparison.Ordinal)
                && (effectiveTree is null || string.Equals(cached.Tree?.IndexVersion, effectiveTree.IndexVersion, StringComparison.Ordinal)));
    }

    private string? ResolveProfileEdition(SelectedPmcProfileResult resolved)
    {
        var info = ProfileValueReader.GetObject(resolved.PmcData, "Info", "info");
        var edition = ProfileValueReader.GetString(info, "GameVersion")?.Trim();
        if (string.IsNullOrWhiteSpace(edition))
        {
            edition = ProfileValueReader.GetString(info, "Edition")?.Trim();
        }

        if (!string.IsNullOrWhiteSpace(edition))
        {
            return HideoutProductionCatalogFileService.NormalizeEdition(edition);
        }

        return _saveServer is not null && MongoId.IsValidMongoId(resolved.ProfileId)
            && _saveServer.GetProfiles().TryGetValue(new MongoId(resolved.ProfileId), out var profile)
            && profile.ProfileInfo?.Edition is { } savedEdition && !string.IsNullOrWhiteSpace(savedEdition)
            ? HideoutProductionCatalogFileService.NormalizeEdition(savedEdition)
            : null;
    }

    private PreparedHideoutProgressSnapshot PrepareSnapshotCore(
        SelectedPmcProfileResult resolved,
        string localeCode,
        string? profileEdition,
        TaskTreeIndexResponseDto? tree = null)
    {
        var pmc = resolved.PmcData;
        var profile = resolved.ProfileWithoutExperience with
        {
            PrestigeLevel = ProfileValueReader.GetInt(ProfileValueReader.GetObject(pmc, "Info"), "PrestigeLevel")
        };
        var definitions = _db.LoadPlayerFacingAreas(out var catalogVersion);
        var areaStateByType = ExtractAreaStates(pmc);
        var (traderLoyaltyById, traderStandingById) = PmcProfileReader.ExtractTraderProgress(pmc);
        var traderUnlockedById = ExtractTraderUnlockedIds(pmc);
        var completedTaskIds = ExtractCompletedTaskIds(pmc);
        var unlockedRecipeIds = ExtractUnlockedProductionRecipeIds(pmc);
        var skillXpById = resolved.SkillXp;
        var productionCatalogVersion = string.Empty;
        var recipes = _productionCatalog is not null
            ? _productionCatalog.LoadRecipes(resolved.ProfileId, out productionCatalogVersion)
            : null;
        var (relevantIds, functionalIds) = GetRelevantTemplateIds(definitions, catalogVersion, recipes, productionCatalogVersion);
        var inventory = resolved.GetInventory();
        var (totalByTpl, firByTpl) = _fir.CountStacksByTpl(inventory, relevantIds);
        IReadOnlyDictionary<string, int>? functionalTotalByTpl = null;
        IReadOnlyDictionary<string, int>? functionalFirByTpl = null;
        if (functionalIds.Count > 0)
        {
            (functionalTotalByTpl, functionalFirByTpl) = CountFunctionalStacksByTpl(
                inventory,
                functionalIds,
                _itemTemplateCatalog);
        }

        var activeCraftToolsByTpl = ExtractActiveCraftToolsByTpl(pmc, relevantIds);
        var needsFuelByAreaType = new Dictionary<int, bool>(definitions.Count);
        foreach (var def in definitions)
        {
            needsFuelByAreaType[def.Type] = def.NeedsFuel;
        }

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var activeCrafts = ExtractActiveCrafts(pmc, recipes, nowUnix, needsFuelByAreaType);
        var generatorStatus = ExtractGeneratorStatus(
            ProfileValueReader.GetObject(pmc, "Hideout", "hideout"),
            areaStateByType);

        var version = ComputeHideoutVersion(
            profile,
            catalogVersion,
            areaStateByType,
            firByTpl,
            traderLoyaltyById,
            traderStandingById,
            skillXpById,
            localeCode,
            totalByTpl,
            productionCatalogVersion,
            activeCrafts,
            completedTaskIds,
            traderUnlockedById,
            unlockedRecipeIds,
            activeCraftToolsByTpl,
            profileEdition,
            functionalTotalByTpl,
            functionalFirByTpl,
            tree?.IndexVersion ?? string.Empty,
            generatorStatus);

        var versionResponse = new HideoutProgressVersionResponseDto(
            ApiVersion: ApiVersion,
            HideoutVersion: version,
            GeneratedAtUtc: DateTimeOffset.UtcNow.UtcDateTime.ToString("O"),
            Profile: profile);

        return new PreparedHideoutProgressSnapshot(
            definitions,
            areaStateByType,
            totalByTpl,
            firByTpl,
            traderLoyaltyById,
            skillXpById,
            recipes,
            activeCrafts,
            versionResponse,
            completedTaskIds,
            traderUnlockedById,
            unlockedRecipeIds,
            activeCraftToolsByTpl,
            profileEdition,
            tree,
            functionalTotalByTpl,
            functionalFirByTpl,
            generatorStatus,
            productionCatalogVersion);
    }

    internal static HideoutProgressVersionResponseDto BuildVersion(PreparedHideoutProgressSnapshot prepared)
        => prepared.Version;

    internal static IReadOnlyList<HideoutAreaDefinition> SelectPlayerFacingAreas(
        IReadOnlyList<HideoutAreaDefinition> definitions)
        => definitions
            .Where(definition => string.IsNullOrWhiteSpace(definition.ParentAreaId))
            .ToArray();

    public HideoutProgressUnchangedResponseDto BuildUnchanged(HideoutProgressVersionResponseDto version)
        => new(
            ApiVersion: version.ApiVersion,
            HideoutVersion: version.HideoutVersion,
            GeneratedAtUtc: version.GeneratedAtUtc,
            Unchanged: true,
            Profile: version.Profile);

    public HideoutProgressResponseDto Build(string? requestedProfileId = null)
    {
        return Build(PrepareSnapshot(requestedProfileId));
    }

    internal HideoutProgressResponseDto Build(PreparedHideoutProgressSnapshot prepared)
    {
        var defs = prepared.Definitions;
        var areaStateByType = prepared.AreaStateByType;
        var totalByTpl = prepared.TotalByTpl;
        var firByTpl = prepared.FirByTpl;

        var areas = new List<HideoutAreaProgressDto>(defs.Count);
        foreach (var def in defs)
        {
            var type = def.Type;
            var name = _hideoutLocale.GetAreaName(type);
            areaStateByType.TryGetValue(type, out var state);
            var currentLevel = state.Level;
            var isConstructing = state.IsConstructing;
            var maxLevel = def.MaxLevel;
            var progress01 = maxLevel <= 0 ? 1.0 : Math.Clamp((double)currentLevel / maxLevel, 0.0, 1.0);
            var currentDesc = _hideoutLocale.GetStageDescription(type, currentLevel);

            var upcomingStages = new List<HideoutNextStageDto>();
            for (var stageLevel = currentLevel + 1; stageLevel <= maxLevel; stageLevel++)
            {
                if (!def.Stages.TryGetValue(stageLevel, out var stage))
                {
                    continue;
                }

                upcomingStages.Add(new HideoutNextStageDto(
                    Level: stageLevel,
                    Description: _hideoutLocale.GetStageDescription(type, stageLevel),
                    Requirements: EvaluateRequirements(
                        stage.Requirements,
                        areaStateByType,
                        prepared.TraderLoyaltyById,
                        prepared.SkillXpById,
                        totalByTpl,
                        firByTpl,
                        prepared.CompletedTaskIds,
                        prepared.TraderUnlockedById,
                        prepared.Tree, prepared.Version.Profile.PrestigeLevel, prepared.ProfileEdition),
                    ConstructionTimeSeconds: stage.ConstructionTimeSeconds));
            }

            long? completeTimeUnix = isConstructing && state.CompleteTimeUnix is > 0
                ? state.CompleteTimeUnix.Value
                : null;
            var nextStage = upcomingStages.FirstOrDefault();
            var canUpgradeNow = !isConstructing
                && nextStage is not null
                && nextStage.Requirements.All(static requirement => requirement.IsMet);

            areas.Add(new HideoutAreaProgressDto(
                Type: type,
                Name: name,
                CurrentLevel: currentLevel,
                MaxLevel: maxLevel,
                Progress01: progress01,
                IsConstructing: isConstructing,
                CurrentStageDescription: currentDesc,
                NextStage: nextStage,
                UpcomingStages: upcomingStages,
                CompleteTimeUnix: completeTimeUnix,
                CanUpgradeNow: canUpgradeNow));
        }

        var hideoutFirPolicy = ComputeHideoutFirPolicy(defs);
        var craftRecipes = prepared.Recipes is not null
            ? BuildCraftRecipes(
                prepared.Recipes,
                totalByTpl,
                firByTpl,
                prepared.UnlockedRecipeIds,
                prepared.ActiveCraftToolsByTpl,
                prepared.ProfileEdition,
                prepared.FunctionalTotalByTpl,
                prepared.FunctionalFirByTpl)
            : null;

        return new HideoutProgressResponseDto(
            ApiVersion: prepared.Version.ApiVersion,
            HideoutVersion: prepared.Version.HideoutVersion,
            GeneratedAtUtc: prepared.Version.GeneratedAtUtc,
            Profile: prepared.Version.Profile,
            Areas: areas,
            HideoutFirPolicy: hideoutFirPolicy,
            CraftRecipes: craftRecipes,
            ActiveCrafts: prepared.ActiveCrafts,
            Generator: prepared.Generator);
    }

    internal static string ComputeHideoutVersion(
        TaskStatusProfileDto profile,
        IReadOnlyList<HideoutAreaDefinition> definitions,
        IReadOnlyDictionary<int, (int Level, bool IsConstructing)> areaStateByType,
        IReadOnlyDictionary<string, int> firByTpl,
        IReadOnlyDictionary<string, int> traderLoyaltyById,
        IReadOnlyDictionary<string, double> traderStandingById,
        IReadOnlyDictionary<string, int> skillXpById,
        string? localeCode = null)
    {
        var expandedAreaStates = areaStateByType.ToDictionary(
            static kvp => kvp.Key,
            static kvp => (kvp.Value.Level, kvp.Value.IsConstructing, (long?)null));
        return ComputeHideoutVersion(
            profile,
            ComputeCatalogVersion(definitions),
            expandedAreaStates,
            firByTpl,
            traderLoyaltyById,
            traderStandingById,
            skillXpById,
            localeCode);
    }

    internal static string ComputeHideoutVersion(
        TaskStatusProfileDto profile,
        string catalogVersion,
        IReadOnlyDictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)> areaStateByType,
        IReadOnlyDictionary<string, int> firByTpl,
        IReadOnlyDictionary<string, int> traderLoyaltyById,
        IReadOnlyDictionary<string, double> traderStandingById,
        IReadOnlyDictionary<string, int> skillXpById,
        string? localeCode = null,
        IReadOnlyDictionary<string, int>? totalByTpl = null,
        string? productionCatalogVersion = null,
        IReadOnlyList<HideoutActiveCraftDto>? activeCrafts = null,
        IReadOnlySet<string>? completedTaskIds = null,
        IReadOnlySet<string>? traderUnlockedById = null,
        IReadOnlySet<string>? unlockedProductionRecipeIds = null,
        IReadOnlyDictionary<string, int>? activeCraftToolsByTpl = null,
        string? profileEdition = null,
        IReadOnlyDictionary<string, int>? functionalTotalByTpl = null,
        IReadOnlyDictionary<string, int>? functionalFirByTpl = null,
        string indexVersion = "",
        HideoutGeneratorStatusDto? generator = null)
    {
        var hashInput = new StringBuilder(8 * 1024);

        void Add(string value)
        {
            hashInput.Append(value);
        }

        Add("L|");
        Add(indexVersion);
        Add("|");
        Add(string.IsNullOrWhiteSpace(localeCode) ? ServerPhraseCatalog.FallbackLocaleCode : localeCode.Trim());
        Add("|");
        Add("P|");
        Add(profile.ProfileId ?? string.Empty);
        Add("|");
        Add(profile.Nickname ?? string.Empty);
        Add("|");
        Add(profile.Side ?? string.Empty);
        Add("|");
        Add(profile.Level.ToString(CultureInfo.InvariantCulture));
        if (profile.PrestigeLevel > 0)
        {
            Add("|prestige|");
            Add(profile.PrestigeLevel.ToString(CultureInfo.InvariantCulture));
        }
        Add("|");

        Add("E|");
        Add(profileEdition?.ToLowerInvariant() ?? string.Empty);
        Add("|");
        Add("D|");
        Add(catalogVersion ?? string.Empty);
        Add(";");

        if (!string.IsNullOrEmpty(productionCatalogVersion))
        {
            Add("PD|");
            Add(productionCatalogVersion);
            Add(";");
        }

        foreach (var area in areaStateByType.OrderBy(x => x.Key))
        {
            Add("A|");
            Add(area.Key.ToString(CultureInfo.InvariantCulture));
            Add("|");
            Add(area.Value.Level.ToString(CultureInfo.InvariantCulture));
            Add("|");
            Add(area.Value.IsConstructing ? "1" : "0");
            if (area.Value.IsConstructing && area.Value.CompleteTimeUnix is > 0)
            {
                Add("|");
                Add(area.Value.CompleteTimeUnix.Value.ToString(CultureInfo.InvariantCulture));
            }
            Add(";");
        }

        foreach (var item in firByTpl.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            Add("I|");
            Add(item.Key ?? string.Empty);
            Add("|");
            Add(item.Value.ToString(CultureInfo.InvariantCulture));
            Add(";");
        }

        if (totalByTpl is { Count: > 0 })
        {
            foreach (var item in totalByTpl.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                Add("IT|");
                Add(item.Key ?? string.Empty);
                Add("|");
                Add(item.Value.ToString(CultureInfo.InvariantCulture));
                Add(";");
            }
        }

        foreach (var entry in traderLoyaltyById.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var traderId = entry.Key ?? string.Empty;
            Add("T|");
            Add(traderId);
            Add("|");
            Add(entry.Value.ToString(CultureInfo.InvariantCulture));
            Add("|");
            Add((traderStandingById.TryGetValue(traderId, out var standing) ? standing : 0d)
                .ToString("R", CultureInfo.InvariantCulture));
            Add(";");
        }

        foreach (var skill in skillXpById.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            Add("S|");
            Add(skill.Key);
            Add("|");
            Add(skill.Value.ToString(CultureInfo.InvariantCulture));
            Add(";");
        }

        if (generator is not null)
        {
            Add("GEN|");
            Add(generator.Level.ToString(CultureInfo.InvariantCulture));
            Add("|");
            Add(generator.IsActive ? "1" : "0");
            Add("|");
            Add(generator.FuelSlotsFilled.ToString(CultureInfo.InvariantCulture));
            Add("|");
            Add(generator.FuelSlotsTotal.ToString(CultureInfo.InvariantCulture));
            Add("|");
            Add(generator.FuelRemainingPercent?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
            Add(";");
        }

        if (activeCrafts is { Count: > 0 })
        {
            foreach (var craft in activeCrafts
                         .OrderBy(static c => c.AreaType ?? int.MaxValue)
                         .ThenBy(static c => c.StartTimestampUnix ?? long.MaxValue)
                         .ThenBy(static c => c.RecipeId, StringComparer.OrdinalIgnoreCase))
            {
                Add("AC|");
                Add(craft.RecipeId);
                Add("|");
                Add(craft.AreaType?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
                Add("|");
                Add(craft.AreaName);
                Add("|");
                Add(craft.EndProductTpl ?? string.Empty);
                Add("|");
                Add(craft.ProductLabel);
                Add("|");
                Add(craft.Count.ToString(CultureInfo.InvariantCulture));
                Add("|");
                Add(craft.StartTimestampUnix?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
                Add("|");
                Add(craft.ProductionTimeSeconds.ToString(CultureInfo.InvariantCulture));
                Add("|");
                Add(craft.CompleteTimeUnix?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
                Add("|");
                Add(craft.IsReadyToCollect ? "1" : "0");
                Add("|");
                Add(craft.IsContinuous ? "1" : "0");
                Add("|");
                Add(craft.IsScavCase ? "1" : "0");
                Add("|");
                Add(craft.IsCultistCircle ? "1" : "0");
                if (craft.IsPaused || craft.RemainingSeconds.HasValue)
                {
                    Add("|");
                    Add(craft.IsPaused ? "1" : "0");
                    Add("|");
                    Add(craft.RemainingSeconds?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
                }
                Add(";");
            }
        }

        if (completedTaskIds is { Count: > 0 })
        {
            foreach (var taskId in completedTaskIds.OrderBy(static q => q, StringComparer.OrdinalIgnoreCase))
            {
                Add("QC|");
                Add(taskId);
                Add(";");
            }
        }

        if (traderUnlockedById is { Count: > 0 })
        {
            foreach (var traderId in traderUnlockedById.OrderBy(static t => t, StringComparer.OrdinalIgnoreCase))
            {
                Add("TU|");
                Add(traderId);
                Add(";");
            }
        }

        if (unlockedProductionRecipeIds is { Count: > 0 })
        {
            foreach (var recipeId in unlockedProductionRecipeIds.OrderBy(static r => r, StringComparer.OrdinalIgnoreCase))
            {
                Add("UPR|");
                Add(recipeId);
                Add(";");
            }
        }

        if (activeCraftToolsByTpl is { Count: > 0 })
        {
            foreach (var tool in activeCraftToolsByTpl.OrderBy(static t => t.Key, StringComparer.OrdinalIgnoreCase))
            {
                Add("ACT|");
                Add(tool.Key);
                Add("|");
                Add(tool.Value.ToString(CultureInfo.InvariantCulture));
                Add(";");
            }
        }

        if (functionalTotalByTpl is { Count: > 0 })
        {
            foreach (var item in functionalTotalByTpl.OrderBy(static t => t.Key, StringComparer.OrdinalIgnoreCase))
            {
                Add("FT|");
                Add(item.Key ?? string.Empty);
                Add("|");
                Add(item.Value.ToString(CultureInfo.InvariantCulture));
                Add(";");
            }
        }

        if (functionalFirByTpl is { Count: > 0 })
        {
            foreach (var item in functionalFirByTpl.OrderBy(static t => t.Key, StringComparer.OrdinalIgnoreCase))
            {
                Add("FF|");
                Add(item.Key ?? string.Empty);
                Add("|");
                Add(item.Value.ToString(CultureInfo.InvariantCulture));
                Add(";");
            }
        }

        return ComputeHash(hashInput);
    }

    private static string ComputeCatalogVersion(IReadOnlyList<HideoutAreaDefinition> definitions)
    {
        var hashInput = new StringBuilder(8 * 1024);
        foreach (var definition in definitions.OrderBy(x => x.Type))
        {
            hashInput.Append("D|")
                .Append(definition.Type.ToString(CultureInfo.InvariantCulture))
                .Append('|')
                .Append(definition.MaxLevel.ToString(CultureInfo.InvariantCulture))
                .Append('|')
                .Append(definition.ParentAreaId ?? string.Empty)
                .Append('|')
                .Append(definition.NeedsFuel ? '1' : '0')
                .Append('|');
            foreach (var stage in definition.Stages.OrderBy(x => x.Key))
            {
                hashInput.Append(stage.Key.ToString(CultureInfo.InvariantCulture));
                if (stage.Value.ConstructionTimeSeconds.HasValue)
                {
                    hashInput.Append('@')
                        .Append(stage.Value.ConstructionTimeSeconds.Value.ToString(CultureInfo.InvariantCulture));
                }

                hashInput.Append(':');
                foreach (var requirement in stage.Value.Requirements)
                {
                    hashInput.Append(requirement.Kind ?? string.Empty)
                        .Append('=')
                        .Append(requirement.Payload.GetRawText())
                        .Append(',');
                }

                hashInput.Append(';');
            }

            hashInput.Append(';');
        }

        return ComputeHash(hashInput);
    }

    private static string ComputeHash(StringBuilder hashInput)
        => Sha256Hex.Compute(hashInput.ToString());

    private static IEnumerable<string> ReadTokens(JsonElement payload, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (!TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(payload, key, out var value)) continue;
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in value.EnumerateArray())
                {
                    if (entry.ValueKind == JsonValueKind.String && entry.GetString()?.Trim() is { Length: > 0 } token)
                        yield return token;
                }
            }
            else if (value.ValueKind == JsonValueKind.String && value.GetString()?.Trim() is { Length: > 0 } text)
            {
                yield return text;
            }
        }
    }

    internal IReadOnlyList<HideoutRequirementDto> EvaluateRequirements(
        IReadOnlyList<HideoutRequirementRaw> raws,
        IReadOnlyDictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)> areaStateByType,
        IReadOnlyDictionary<string, int> traderLoyaltyById,
        IReadOnlyDictionary<string, int> skillXpById,
        IReadOnlyDictionary<string, int> totalByTpl,
        IReadOnlyDictionary<string, int> firByTpl,
        IReadOnlySet<string>? completedTaskIds = null,
        IReadOnlySet<string>? traderUnlockedById = null,
        TaskTreeIndexResponseDto? tree = null, int prestigeLevel = 0, string? edition = null)
    {
        var activeLocale = _display.ActiveLocaleCode;
        var list = new List<HideoutRequirementDto>(raws.Count);
        foreach (var raw in raws)
        {
            var kind = (raw.Kind ?? string.Empty).Trim();
            if (kind.Length == 0)
            {
                kind = "Unknown";
            }

            if (kind.Equals("Area", StringComparison.OrdinalIgnoreCase))
            {
                var areaType = HideoutCatalogFileService.TryGetInt(raw.Payload, "areaType");
                var requiredLevel = ProfileValueReader.GetInt(raw.Payload, "requiredLevel");
                if (areaType is null || requiredLevel is null)
                {
                    list.Add(new HideoutRequirementDto("Area", ServerPhraseCatalog.Get(activeLocale, "hideout.area_upgrade_fallback"), null, null, false, false));
                    continue;
                }

                var current = areaStateByType.TryGetValue(areaType.Value, out var state) ? state.Level : 0;
                list.Add(new HideoutRequirementDto(
                    Kind: "Area",
                    Display: ServerPhraseCatalog.Format(activeLocale, "hideout.area_level", _hideoutLocale.GetAreaName(areaType.Value), requiredLevel.Value),
                    Required: requiredLevel.Value,
                    Current: current,
                    IsMet: current >= requiredLevel.Value,
                    RequiresFoundInRaid: false,
                    AreaType: areaType.Value));
                continue;
            }

            if (kind.Equals("PrestigeLevel", StringComparison.OrdinalIgnoreCase))
            {
                var required = ProfileValueReader.GetInt(raw.Payload, "value", "requiredLevel", "prestigeLevel");
                var met = required.HasValue && TaskLiveProgress.Evaluate(prestigeLevel, required.Value,
                    ProfileValueReader.GetString(raw.Payload, "compareMethod")).IsComplete;
                list.Add(new HideoutRequirementDto(kind, "Prestige level", required, prestigeLevel, met, false));
                continue;
            }

            if (kind.Equals("GameVersion", StringComparison.OrdinalIgnoreCase))
            {
                var versions = ReadTokens(raw.Payload, "gameVersions", "gameVersion", "target", "value").ToArray();
                var met = !string.IsNullOrWhiteSpace(edition) && versions.Any(version => string.Equals(edition,
                    HideoutProductionCatalogFileService.NormalizeEdition(version), StringComparison.OrdinalIgnoreCase));
                list.Add(new HideoutRequirementDto(kind, $"Game edition {string.Join(", ", versions)}".Trim(), null, null, met, false));
                continue;
            }

            if (kind.Equals("Item", StringComparison.OrdinalIgnoreCase) || kind.Equals("HasItem", StringComparison.OrdinalIgnoreCase))
            {
                var tpl = ReadTokens(raw.Payload, "templateId", "target").FirstOrDefault() ?? string.Empty;
                var required = ProfileValueReader.GetInt(raw.Payload, "count", "value")
                    ?? (kind.Equals("HasItem", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
                var requiresFir = ProfileValueReader.GetBool(
                    raw.Payload,
                    "isSpawnedInSession",
                    "onlyFoundInRaid") ?? false;
                var sourceCounts = requiresFir ? firByTpl : totalByTpl;
                var current = (!string.IsNullOrWhiteSpace(tpl) && sourceCounts.TryGetValue(tpl, out var count)) ? count : 0;
                list.Add(new HideoutRequirementDto(
                    Kind: "Item",
                    Display: string.IsNullOrWhiteSpace(tpl) ? ServerPhraseCatalog.Get(activeLocale, "hideout.item_fallback") : _display.ItemNameOrTpl(tpl),
                    Required: required,
                    Current: current,
                    IsMet: current >= required,
                    RequiresFoundInRaid: requiresFir,
                    TemplateId: string.IsNullOrWhiteSpace(tpl) ? null : tpl));
                continue;
            }

            if (kind.Equals("TraderLoyalty", StringComparison.OrdinalIgnoreCase))
            {
                var traderId = ProfileValueReader.GetString(raw.Payload, "traderId") ?? string.Empty;
                var required = ProfileValueReader.GetInt(raw.Payload, "loyaltyLevel") ?? 0;
                var current = traderLoyaltyById.TryGetValue(traderId, out var loyalty) ? loyalty : 0;
                var traderName = ResolveTraderDisplayName(traderId);
                list.Add(new HideoutRequirementDto(
                    Kind: "TraderLoyalty",
                    Display: $"{traderName} LL{required}",
                    Required: required,
                    Current: current,
                    IsMet: current >= required,
                    RequiresFoundInRaid: false));
                continue;
            }

            if (kind.Equals("Skill", StringComparison.OrdinalIgnoreCase))
            {
                var skillId = ProfileValueReader.GetString(raw.Payload, "skillName", "target") ?? string.Empty;
                var required = ProfileValueReader.GetInt(raw.Payload, "skillLevel", "value") ?? 0;
                var currentXp = skillXpById.TryGetValue(skillId, out var xp) ? xp : 0;
                var current = SkillProgressMath.LevelFromTotalXp(currentXp);
                list.Add(new HideoutRequirementDto(
                    Kind: "Skill",
                    Display: ServerPhraseCatalog.Format(activeLocale, "hideout.skill_level", _skillDisplayNames.Resolve(skillId), required),
                    Required: required,
                    Current: current,
                    IsMet: current >= required,
                    RequiresFoundInRaid: false));
                continue;
            }

            if (kind.Equals("QuestComplete", StringComparison.OrdinalIgnoreCase))
            {
                var taskId = (ProfileValueReader.GetString(raw.Payload, "questId") ?? string.Empty).Trim();
                var isMet = !string.IsNullOrWhiteSpace(taskId)
                    && completedTaskIds is not null
                    && completedTaskIds.Contains(taskId);
                list.Add(new HideoutRequirementDto(
                    Kind: "TaskComplete",
                    Display: ResolveTaskDisplayName(taskId, activeLocale, tree),
                    Required: null,
                    Current: null,
                    IsMet: isMet,
                    RequiresFoundInRaid: false));
                continue;
            }

            if (kind.Equals("TraderUnlock", StringComparison.OrdinalIgnoreCase))
            {
                var traderId = (ProfileValueReader.GetString(raw.Payload, "traderId") ?? string.Empty).Trim();
                var isMet = !string.IsNullOrWhiteSpace(traderId)
                    && traderUnlockedById is not null
                    && traderUnlockedById.Contains(traderId);
                var display = ResolveTraderDisplayName(traderId);
                list.Add(new HideoutRequirementDto(
                    Kind: "TraderUnlock",
                    Display: display,
                    Required: null,
                    Current: null,
                    IsMet: isMet,
                    RequiresFoundInRaid: false));
                continue;
            }

            list.Add(new HideoutRequirementDto(kind, kind, null, null, false, false));
        }

        return list;
    }

    private string ResolveTraderDisplayName(string traderId)
    {
        if (string.IsNullOrWhiteSpace(traderId))
        {
            return ServerPhraseCatalog.Get(_display.ActiveLocaleCode, "trader.unknown");
        }

        var trimmed = traderId.Trim();
        var resolved = _display.TraderNameOrId(trimmed);
        if (!string.IsNullOrWhiteSpace(resolved)
            && !string.Equals(resolved, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return resolved;
        }

        return _display.TryGetGlobalLocaleValue($"{trimmed} Nickname", out var nick)
            && !string.IsNullOrWhiteSpace(nick)
            ? nick.Trim()
            : trimmed;
    }

    private static string ComputeHideoutFirPolicy(IReadOnlyList<HideoutAreaDefinition> definitions)
    {
        var firCount = 0;
        var nonFirCount = 0;

        foreach (var def in definitions)
        {
            foreach (var stage in def.Stages.Values)
            {
                foreach (var req in stage.Requirements)
                {
                    if (!string.Equals(req.Kind?.Trim(), "Item", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var tpl = (ProfileValueReader.GetString(req.Payload, "templateId") ?? string.Empty).Trim();
                    if (string.IsNullOrWhiteSpace(tpl) || CurrencyTemplateIds.Contains(tpl))
                    {
                        continue;
                    }

                    var requiresFir = ProfileValueReader.GetBool(
                        req.Payload,
                        "isSpawnedInSession",
                        "onlyFoundInRaid") ?? false;
                    if (requiresFir)
                    {
                        firCount++;
                    }
                    else
                    {
                        nonFirCount++;
                    }
                }
            }
        }

        if (firCount > 0 && nonFirCount == 0)
        {
            return "all_fir";
        }

        if (firCount > 0 && nonFirCount > 0)
        {
            return "mixed";
        }

        return "non_fir";
    }

    private IReadOnlyList<HideoutCraftRecipeDto> BuildCraftRecipes(
        IReadOnlyList<HideoutProductionRecipeDefinition> recipes,
        IReadOnlyDictionary<string, int> totalByTpl,
        IReadOnlyDictionary<string, int> firByTpl,
        IReadOnlySet<string>? unlockedRecipeIds = null,
        IReadOnlyDictionary<string, int>? activeCraftToolsByTpl = null,
        string? profileEdition = null,
        IReadOnlyDictionary<string, int>? functionalTotalByTpl = null,
        IReadOnlyDictionary<string, int>? functionalFirByTpl = null)
    {
        var list = new List<HideoutCraftRecipeDto>();

        foreach (var recipe in recipes)
        {
            var isUnlocked = !recipe.IsLocked
                || (unlockedRecipeIds is not null && unlockedRecipeIds.Contains(recipe.RecipeId));
            if (!string.Equals(recipe.Section, "recipes", StringComparison.OrdinalIgnoreCase)
                || recipe.Continuous
                || NorvinskGreenhouseBridge.IsSyntheticGymRecipe(recipe.AreaType, recipe.RecipeId)
                || (!string.IsNullOrWhiteSpace(profileEdition)
                    && recipe.AllowedEditions is { Count: > 0 } editions
                    && !editions.Contains(profileEdition, StringComparer.OrdinalIgnoreCase))
                || !isUnlocked
                || !recipe.AreaType.HasValue
                || string.IsNullOrWhiteSpace(recipe.EndProductTpl))
            {
                continue;
            }

            var endProductTpl = recipe.EndProductTpl.Trim();
            if (!MongoId.IsValidMongoId(endProductTpl))
            {
                continue;
            }

            var ingredients = new List<HideoutCraftIngredientDto>();
            foreach (var req in recipe.Requirements)
            {
                var isTool = string.Equals(req.Kind, "Tool", StringComparison.OrdinalIgnoreCase);
                var isItem = string.Equals(req.Kind, "Item", StringComparison.OrdinalIgnoreCase);
                if (!isTool && !isItem)
                {
                    continue;
                }

                var tpl = (ProfileValueReader.GetString(req.Payload, "templateId") ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(tpl))
                {
                    continue;
                }

                var count = isTool
                    ? 1
                    : Math.Max(1, ProfileValueReader.GetInt(req.Payload, "count") ?? 1);
                var requiresFir = !isTool && (ProfileValueReader.GetBool(
                    req.Payload,
                    "isSpawnedInSession",
                    "onlyFoundInRaid") ?? false);
                var requiresFunctional = !isTool && (ProfileValueReader.GetBool(req.Payload, "isFunctional") ?? false);
                var sourceCounts = requiresFunctional
                    ? (requiresFir ? (functionalFirByTpl ?? firByTpl) : (functionalTotalByTpl ?? totalByTpl))
                    : (requiresFir ? firByTpl : totalByTpl);
                var inStashCount = sourceCounts.TryGetValue(tpl, out var stashCount) ? stashCount : 0;
                var inActiveCraftCount = isTool && activeCraftToolsByTpl is not null
                    && activeCraftToolsByTpl.TryGetValue(tpl, out var toolCount)
                    ? toolCount
                    : 0;
                var ownedCount = (int)Math.Min(int.MaxValue, (long)inStashCount + inActiveCraftCount);

                ingredients.Add(new HideoutCraftIngredientDto(
                    TemplateId: tpl,
                    Label: _display.ItemNameOrTpl(tpl),
                    Count: count,
                    IsTool: isTool,
                    RequiresFoundInRaid: requiresFir,
                    InStashCount: ownedCount,
                    InActiveCraftCount: inActiveCraftCount));
            }

            var areaType = recipe.AreaType.Value;
            list.Add(new HideoutCraftRecipeDto(
                RecipeId: recipe.RecipeId,
                AreaType: areaType,
                AreaName: _hideoutLocale.GetAreaName(areaType),
                RequiredAreaLevel: Math.Max(1, recipe.RequiredAreaLevel ?? 1),
                EndProductTpl: endProductTpl,
                EndProductLabel: _display.ItemNameOrTpl(endProductTpl),
                Count: Math.Max(1, recipe.Count ?? 1),
                ProductionTimeSeconds: Math.Max(0, recipe.ProductionTimeSeconds ?? 0),
                RequiredTaskIds: recipe.TaskIds,
                Ingredients: ingredients,
                IsLocked: recipe.IsLocked,
                IsUnlocked: isUnlocked));
        }

        return list;
    }

    private IReadOnlyList<HideoutActiveCraftDto> ExtractActiveCrafts(
        object? pmc,
        IReadOnlyList<HideoutProductionRecipeDefinition>? recipes,
        long nowUnix,
        IReadOnlyDictionary<int, bool>? needsFuelByAreaType = null)
    {
        var hideout = ProfileValueReader.GetObject(pmc, "Hideout", "hideout");
        var production = ProfileValueReader.GetObject(hideout, "Production", "production");
        if (production is null)
        {
            return NorvinskGreenhouseBridge.TryExtractActiveConstructionTimer(hideout, nowUnix, out var onlyGreenhouseTimer)
                && onlyGreenhouseTimer is not null
                ? [onlyGreenhouseTimer]
                : Array.Empty<HideoutActiveCraftDto>();
        }

        var isGeneratorPowered = IsGeneratorPowered(hideout);
        var speedWithoutFuel = _productionCatalog?.GeneratorSpeedWithoutFuel ?? 0.07d;
        var gpuBoostRate = _productionCatalog?.GpuBoostRate ?? 0.041225d;
        var lastUpdateUnix = ProfileValueReader.TryGetLong(hideout, "SptUpdateLastRunTimestamp", "sptUpdateLastRunTimestamp");
        var (hasBtcAreaWithSlots, installedGpuCount) = ExtractBitcoinFarmGpuState(hideout);
        var hasActiveWaterFilter = HasActiveWaterFilter(hideout);
        var eliteBtcBonus = HasEliteHideoutManagement(pmc) ? 2 : 0;

        Dictionary<string, HideoutProductionRecipeDefinition>? recipesById = null;
        if (recipes is { Count: > 0 })
        {
            recipesById = new Dictionary<string, HideoutProductionRecipeDefinition>(recipes.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var recipe in recipes)
            {
                if (!string.IsNullOrWhiteSpace(recipe.RecipeId))
                {
                    recipesById.TryAdd(recipe.RecipeId.Trim(), recipe);
                }
            }
        }

        var list = new List<HideoutActiveCraftDto>();
        foreach (var (entryKey, entryValue) in ProfileValueReader.EnumerateKeyValuePairs(production))
        {
            if (entryValue is null)
            {
                continue;
            }

            var recipeId = ProfileValueReader.GetString(entryValue, "RecipeId", "recipeId")?.Trim();
            if (string.IsNullOrWhiteSpace(recipeId))
            {
                recipeId = entryKey.Trim();
            }

            if (string.IsNullOrWhiteSpace(recipeId))
            {
                continue;
            }

            var rawStartTimestamp = ProfileValueReader.TryGetLong(entryValue, "StartTimestamp", "startTimestamp", "StartTime", "startTime");
            long? startTimestampUnix = rawStartTimestamp is > 0 ? rawStartTimestamp.Value : null;

            var rawProductionTime = ProfileValueReader.TryGetDouble(entryValue, "ProductionTime", "productionTime");
            var rawProgress = ProfileValueReader.TryGetDouble(entryValue, "Progress", "progress");
            var interrupted = ProfileValueReader.TryGetBool(entryValue, "Interrupted", "interrupted");
            var needFuelForAllProductionTime = ProfileValueReader.TryGetBool(
                entryValue, "NeedFuelForAllProductionTime", "needFuelForAllProductionTime");

            var inProgress = ProfileValueReader.TryGetBool(entryValue, "InProgress", "inProgress");
            var availableForFinish = ProfileValueReader.TryGetBool(entryValue, "AvailableForFinish", "availableForFinish");
            var sptIsComplete = ProfileValueReader.TryGetBool(entryValue, "SptIsComplete", "sptIsComplete");
            var sptIsScavCase = ProfileValueReader.TryGetBool(entryValue, "SptIsScavCase", "sptIsScavCase");
            var sptIsCultistCircle = ProfileValueReader.TryGetBool(entryValue, "SptIsCultistCircle", "sptIsCultistCircle");
            var sptIsContinuous = ProfileValueReader.TryGetBool(entryValue, "SptIsContinuous", "sptIsContinuous");

            HideoutProductionRecipeDefinition? matchedRecipe = null;
            recipesById?.TryGetValue(recipeId, out matchedRecipe);
            needFuelForAllProductionTime ??= matchedRecipe?.NeedFuelForAllProductionTime;

            var isScavCase = sptIsScavCase == true
                || string.Equals(matchedRecipe?.Section, "scavRecipes", StringComparison.OrdinalIgnoreCase);
            var isCultistCircle = sptIsCultistCircle == true
                || string.Equals(matchedRecipe?.Section, "cultistRecipes", StringComparison.OrdinalIgnoreCase);
            var isContinuous = sptIsContinuous == true || matchedRecipe?.Continuous == true;

            var areaType = matchedRecipe?.AreaType;
            if (!areaType.HasValue)
            {
                if (isScavCase)
                {
                    areaType = (int)HideoutAreas.ScavCase;
                }
                else if (isCultistCircle)
                {
                    areaType = (int)HideoutAreas.CircleOfCultists;
                }
                else if (string.Equals(recipeId, BitcoinFarmRecipeId, StringComparison.OrdinalIgnoreCase))
                {
                    areaType = (int)HideoutAreas.BitcoinFarm;
                }
                else if (string.Equals(recipeId, WaterCollectorRecipeId, StringComparison.OrdinalIgnoreCase))
                {
                    areaType = (int)HideoutAreas.WaterCollector;
                }
            }

            var isBitcoinFarm = string.Equals(recipeId, BitcoinFarmRecipeId, StringComparison.OrdinalIgnoreCase)
                || areaType == (int)HideoutAreas.BitcoinFarm;
            var isWaterCollector = string.Equals(recipeId, WaterCollectorRecipeId, StringComparison.OrdinalIgnoreCase)
                || areaType == (int)HideoutAreas.WaterCollector;

            int productionTimeSeconds;
            if ((isBitcoinFarm || isWaterCollector) && matchedRecipe?.ProductionTimeSeconds is > 0)
            {
                productionTimeSeconds = matchedRecipe.ProductionTimeSeconds.Value;
            }
            else
            {
                productionTimeSeconds = rawProductionTime is > 0 && double.IsFinite(rawProductionTime.Value)
                    ? (int)Math.Round(Math.Min(rawProductionTime.Value, int.MaxValue), MidpointRounding.AwayFromZero)
                    : 0;
            }

            var (firstProductTpl, firstProductCount, productsCount) = ReadProducts(
                ProfileValueReader.GetObject(entryValue, "Products", "products"));

            var alreadyFinished = sptIsComplete == true || availableForFinish == true;
            var areaNeedsFuel = !areaType.HasValue
                || needsFuelByAreaType is null
                || !needsFuelByAreaType.TryGetValue(areaType.Value, out var nf)
                || nf;
            var runsWithoutGenerator = isScavCase
                || isCultistCircle
                || (!areaNeedsFuel && needFuelForAllProductionTime != true);

            bool isPaused;
            if (isBitcoinFarm)
            {
                var baseLimit = matchedRecipe?.ProductionLimitCount is > 0
                    ? matchedRecipe.ProductionLimitCount.Value
                    : 3;
                var maxBtcSlots = Math.Max(1, baseLimit + eliteBtcBonus);
                isPaused = !alreadyFinished
                    && (interrupted == true
                        || !isGeneratorPowered
                        || (hasBtcAreaWithSlots && installedGpuCount <= 0)
                        || productsCount >= maxBtcSlots);
            }
            else
            {
                isPaused = !alreadyFinished
                    && (interrupted == true
                        || (isWaterCollector && !hasActiveWaterFilter)
                        || (!runsWithoutGenerator
                            && !isGeneratorPowered
                            && (needFuelForAllProductionTime == true || speedWithoutFuel <= 0d)));
            }

            var clampedProgress = rawProgress.HasValue && double.IsFinite(rawProgress.Value) && rawProgress.Value > 0d
                ? Math.Min(rawProgress.Value, productionTimeSeconds)
                : 0d;
            var progressSeconds = (int)Math.Round(clampedProgress, MidpointRounding.AwayFromZero);
            var remainingSeconds = productionTimeSeconds > 0
                ? Math.Max(0, productionTimeSeconds - progressSeconds)
                : 0;

            long? completeTimeUnix = null;
            if (!isPaused)
            {
                if (productionTimeSeconds == 0 && inProgress != false)
                {
                    completeTimeUnix = startTimestampUnix ?? nowUnix;
                }
                else if (productionTimeSeconds > 0)
                {
                    if (alreadyFinished)
                    {
                        completeTimeUnix = startTimestampUnix is > 0
                            ? startTimestampUnix.Value + productionTimeSeconds
                            : startTimestampUnix;
                    }
                    else
                    {
                        // Progress is elapsed craft time at the last SPT tick. Without a
                        // tick timestamp, start + progress also covers a fresh craft.
                        var anchorUnix = lastUpdateUnix is > 0
                            ? Math.Max(startTimestampUnix ?? 0, lastUpdateUnix.Value)
                            : startTimestampUnix + progressSeconds;
                        long wallRemainingSeconds;
                        if (isBitcoinFarm)
                        {
                            var btcRate = 1.0d + Math.Max(0, installedGpuCount - 1) * gpuBoostRate;
                            wallRemainingSeconds = long.CreateSaturating(Math.Ceiling(remainingSeconds / btcRate));
                        }
                        else if (!runsWithoutGenerator && !isGeneratorPowered && needFuelForAllProductionTime != true)
                        {
                            wallRemainingSeconds = long.CreateSaturating(Math.Ceiling(remainingSeconds / speedWithoutFuel));
                        }
                        else
                        {
                            wallRemainingSeconds = remainingSeconds;
                        }

                        if (anchorUnix is { } anchor)
                        {
                            completeTimeUnix = anchor + Math.Min(wallRemainingSeconds, long.MaxValue - anchor);
                        }
                    }
                }
            }

            var isReadyToCollect = (isBitcoinFarm && productsCount > 0)
                || alreadyFinished
                || (!isPaused && productionTimeSeconds == 0 && inProgress != false)
                || (completeTimeUnix is { } deadline && nowUnix >= deadline && inProgress != false);

            if (inProgress != true && !isReadyToCollect && sptIsComplete.HasValue)
            {
                continue;
            }

            var effectiveAreaType = areaType;
            var areaName = areaType.HasValue
                ? _hideoutLocale.GetAreaName(areaType.Value)
                : string.Empty;
            if (NorvinskGreenhouseBridge.TryFormatActiveStationLabel(areaType, recipeId, out var greenhouseStation))
            {
                areaName = greenhouseStation;
                effectiveAreaType = null;
            }

            var recipeProductTpl = !string.IsNullOrWhiteSpace(matchedRecipe?.EndProductTpl)
                ? matchedRecipe.EndProductTpl.Trim()
                : null;

            var endProductTpl = recipeProductTpl ?? firstProductTpl;

            string productLabel;
            if (!string.IsNullOrWhiteSpace(endProductTpl))
            {
                productLabel = _display.ItemNameOrTpl(endProductTpl);
            }
            else if (isScavCase)
            {
                productLabel = _hideoutLocale.GetAreaName((int)HideoutAreas.ScavCase);
            }
            else if (isCultistCircle)
            {
                productLabel = _hideoutLocale.GetAreaName((int)HideoutAreas.CircleOfCultists);
            }
            else if (!string.IsNullOrWhiteSpace(areaName))
            {
                productLabel = areaName;
            }
            else
            {
                productLabel = recipeId;
            }

            var count = isBitcoinFarm && productsCount > 0
                ? productsCount
                : recipeProductTpl is not null
                    ? Math.Max(1, matchedRecipe!.Count ?? 1)
                    : firstProductTpl is not null
                        ? Math.Max(1, firstProductCount)
                        : 1;

            list.Add(new HideoutActiveCraftDto(
                RecipeId: recipeId,
                AreaType: effectiveAreaType,
                AreaName: areaName,
                EndProductTpl: endProductTpl,
                ProductLabel: productLabel,
                Count: count,
                StartTimestampUnix: startTimestampUnix,
                ProductionTimeSeconds: productionTimeSeconds,
                CompleteTimeUnix: completeTimeUnix,
                IsReadyToCollect: isReadyToCollect,
                IsContinuous: isContinuous,
                IsScavCase: isScavCase,
                IsCultistCircle: isCultistCircle,
                IsPaused: isPaused,
                RemainingSeconds: isPaused && productionTimeSeconds > 0 ? remainingSeconds : null));
        }

        if (NorvinskGreenhouseBridge.TryExtractActiveConstructionTimer(hideout, nowUnix, out var greenhouseTimer)
            && greenhouseTimer is not null)
        {
            list.Add(greenhouseTimer);
        }

        return list
            .OrderBy(static c => c.AreaType ?? int.MaxValue)
            .ThenBy(static c => c.StartTimestampUnix ?? long.MaxValue)
            .ThenBy(static c => c.RecipeId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static (string? TemplateId, int Count, int ProductsCount) ReadProducts(object? productsObj)
    {
        if (productsObj is not IEnumerable enumerable)
        {
            return (null, 1, 0);
        }

        string? firstTpl = null;
        var firstCount = 1;
        var totalProducts = 0;

        foreach (var product in enumerable)
        {
            if (product is null)
            {
                continue;
            }

            totalProducts++;
            if (firstTpl is not null)
            {
                continue;
            }

            var tpl = ProfileValueReader.GetString(product, "Template", "_tpl", "Tpl", "tpl")?.Trim();
            if (string.IsNullOrWhiteSpace(tpl))
            {
                continue;
            }

            var upd = ProfileValueReader.GetObject(product, "upd", "Upd", "UPD");
            var stack = ProfileValueReader.TryGetInt(upd, "StackObjectsCount", "stackObjectsCount") ?? 1;
            firstTpl = tpl;
            firstCount = Math.Max(1, stack);
        }

        return (firstTpl, firstCount, totalProducts);
    }

    private static (bool HasAreaWithSlots, int InstalledGpuCount) ExtractBitcoinFarmGpuState(object? hideout)
    {
        var areas = ProfileValueReader.GetObject(hideout, "Areas", "areas");
        if (areas is not IEnumerable enumerable)
        {
            return (false, 0);
        }

        object? btcArea = null;
        foreach (var area in enumerable)
        {
            if (ProfileValueReader.TryGetInt(area, "type", "Type") == (int)HideoutAreas.BitcoinFarm)
            {
                btcArea = area;
                break;
            }
        }

        if (btcArea is null)
        {
            return (false, 0);
        }

        var slotsObj = ProfileValueReader.GetObject(btcArea, "Slots", "slots");
        if (slotsObj is not IEnumerable slots)
        {
            return (false, 0);
        }

        var gpuCount = 0;
        foreach (var slot in slots)
        {
            if (slot is null)
            {
                continue;
            }

            var itemsObj = ProfileValueReader.GetObject(slot, "Items", "items", "Item", "item");
            if (HasAnyNonNullItem(itemsObj))
            {
                gpuCount++;
            }
        }

        return (true, gpuCount);
    }

    private static bool HasAnyNonNullItem(object? itemsObj)
    {
        if (itemsObj is null)
        {
            return false;
        }

        if (itemsObj is IEnumerable enumerable and not string)
        {
            foreach (var item in enumerable)
            {
                if (item is not null)
                {
                    return true;
                }
            }

            return false;
        }

        return true;
    }

    private static bool HasActiveWaterFilter(object? hideout)
    {
        var areas = ProfileValueReader.GetObject(hideout, "Areas", "areas");
        if (areas is not IEnumerable enumerable)
        {
            return true;
        }

        object? waterArea = null;
        foreach (var area in enumerable)
        {
            if (ProfileValueReader.TryGetInt(area, "type", "Type") == (int)HideoutAreas.WaterCollector)
            {
                waterArea = area;
                break;
            }
        }

        if (waterArea is null)
        {
            return true;
        }

        var level = ProfileValueReader.TryGetInt(waterArea, "Level", "level");
        if (level is < 3)
        {
            return false;
        }

        var slotsObj = ProfileValueReader.GetObject(waterArea, "Slots", "slots");
        if (slotsObj is not IEnumerable slots)
        {
            return true;
        }

        foreach (var slot in slots)
        {
            if (slot is null)
            {
                continue;
            }

            var itemsObj = ProfileValueReader.GetObject(slot, "Items", "items", "Item", "item");
            if (itemsObj is null)
            {
                continue;
            }

            if (itemsObj is IEnumerable slotItems and not string)
            {
                foreach (var filterItem in slotItems)
                {
                    if (IsFilterItemActive(filterItem))
                    {
                        return true;
                    }
                }
            }
            else if (IsFilterItemActive(itemsObj))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsFilterItemActive(object? filterItem)
    {
        if (filterItem is null)
        {
            return false;
        }

        var upd = ProfileValueReader.GetObject(filterItem, "Upd", "upd");
        var resource = ProfileValueReader.GetObject(upd, "Resource", "resource");
        if (resource is null)
        {
            return true;
        }

        var value = ProfileValueReader.TryGetDouble(resource, "Value", "value");
        return value is null or > 0d;
    }

    private static bool HasEliteHideoutManagement(object? pmc)
    {
        var skills = ProfileValueReader.GetObject(pmc, "Skills", "skills");
        var common = ProfileValueReader.GetObject(skills, "Common", "common");
        if (common is not IEnumerable enumerable)
        {
            return false;
        }

        foreach (var skill in enumerable)
        {
            if (skill is null)
            {
                continue;
            }

            var id = ProfileValueReader.GetString(skill, "Id", "id")?.Trim();
            if (!string.Equals(id, "HideoutManagement", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var progress = ProfileValueReader.TryGetDouble(skill, "Progress", "progress");
            return progress is >= 5100d;
        }

        return false;
    }

    private static IReadOnlyDictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)> ExtractAreaStates(object? pmc)
    {
        var map = new Dictionary<int, (int, bool, long?)>();
        var areas = ProfileValueReader.GetObject(ProfileValueReader.GetObject(pmc, "Hideout"), "Areas");
        if (areas is not IEnumerable enumerable)
        {
            return map;
        }

        foreach (var area in enumerable)
        {
            var type = ProfileValueReader.TryGetInt(area, "type", "Type");
            if (type is null)
            {
                continue;
            }

            var rawCompleteTime = ProfileValueReader.TryGetLong(area, "completeTime", "CompleteTime");
            long? completeTimeUnix = rawCompleteTime is > 0 ? rawCompleteTime.Value : null;

            map[type.Value] = (
                ProfileValueReader.TryGetInt(area, "level", "Level") ?? 0,
                ProfileValueReader.TryGetBool(area, "constructing", "Constructing") ?? false,
                completeTimeUnix);
        }

        return map;
    }

    private static (FrozenSet<string> Ids, FrozenSet<string> FunctionalIds) GetRelevantTemplateIds(
        IReadOnlyList<HideoutAreaDefinition> definitions,
        string catalogVersion,
        IReadOnlyList<HideoutProductionRecipeDefinition>? recipes,
        string productionVersion)
    {
        lock (TemplateGate)
        {
            var existingIdx = s_templates.FindIndex(entry => entry.Catalog == catalogVersion && entry.Production == productionVersion);
            if (existingIdx >= 0)
            {
                var cached = s_templates[existingIdx];
                if (existingIdx != s_templates.Count - 1)
                {
                    s_templates.RemoveAt(existingIdx);
                    s_templates.Add(cached);
                }

                return (cached.Ids, cached.FunctionalIds);
            }

            var stageInputs = definitions.SelectMany(static area => area.Stages.Values)
                .SelectMany(static stage => stage.Requirements)
                .SelectMany(static requirement => ReadTokens(requirement.Payload, "templateId", "target"));
            var craftReqs = (recipes ?? []).SelectMany(static recipe => recipe.Requirements).ToArray();
            var craftInputs = craftReqs.SelectMany(static requirement => ReadTokens(requirement.Payload, "templateId"));
            var ids = stageInputs.Concat(craftInputs)
                .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
            var functionalIds = craftReqs
                .Where(static req => string.Equals(req.Kind, "Item", StringComparison.OrdinalIgnoreCase)
                    && ProfileValueReader.GetBool(req.Payload, "isFunctional") == true)
                .Select(static req => ProfileValueReader.GetString(req.Payload, "templateId")?.Trim())
                .OfType<string>()
                .Where(static id => id.Length > 0)
                .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
            if (s_templates.Count >= MaxTemplateCacheEntries)
            {
                s_templates.RemoveAt(0);
            }

            s_templates.Add((catalogVersion, productionVersion, ids, functionalIds));
            return (ids, functionalIds);
        }
    }

    private static (IReadOnlyDictionary<string, int> TotalByTpl, IReadOnlyDictionary<string, int> FirByTpl) CountFunctionalStacksByTpl(
        ParsedPmcInventory inventory,
        FrozenSet<string> functionalTemplateIds,
        SptItemTemplateCatalog? itemTemplateCatalog)
    {
        var totalByTpl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var firByTpl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in inventory.Items)
        {
            var tpl = item.TemplateId;
            if (tpl.Length == 0 || !functionalTemplateIds.Contains(tpl))
            {
                continue;
            }

            if (!inventory.IsWithinSpendableScope(item))
            {
                continue;
            }

            if (itemTemplateCatalog is not null && !itemTemplateCatalog.IsItemFunctional(item, inventory))
            {
                continue;
            }

            var cappedStack = Math.Min(int.MaxValue, item.StackCount);
            totalByTpl.TryGetValue(tpl, out var prevTotal);
            totalByTpl[tpl] = (int)Math.Min(int.MaxValue, (long)prevTotal + cappedStack);
            if (item.FoundInRaid)
            {
                firByTpl.TryGetValue(tpl, out var prevFir);
                firByTpl[tpl] = (int)Math.Min(int.MaxValue, (long)prevFir + cappedStack);
            }
        }

        return (totalByTpl, firByTpl);
    }

    private string ResolveTaskDisplayName(string taskId, string activeLocale, TaskTreeIndexResponseDto? tree)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return ServerPhraseCatalog.Get(activeLocale, "fail.task_fallback");
        }

        var resolved = _display.TaskNameOrId(taskId, $"{taskId} name");
        if (!string.IsNullOrWhiteSpace(resolved)
            && !string.Equals(resolved, taskId, StringComparison.OrdinalIgnoreCase))
        {
            return resolved;
        }

        if (tree is not null)
        {
            foreach (var trader in tree.Traders)
            {
                foreach (var task in trader.Tasks)
                {
                    if (!string.Equals(task.TaskId, taskId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(task.Title))
                    {
                        return task.Title!;
                    }

                    if (!string.IsNullOrWhiteSpace(task.TaskName))
                    {
                        return task.TaskName;
                    }
                }
            }
        }

        return taskId;
    }

    private static HideoutGeneratorStatusDto? ExtractGeneratorStatus(
        object? hideout,
        IReadOnlyDictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)> areaStateByType)
    {
        var areas = ProfileValueReader.GetObject(hideout, "Areas", "areas");
        object? generatorArea = null;
        if (areas is IEnumerable enumerable)
        {
            foreach (var area in enumerable)
            {
                var type = ProfileValueReader.TryGetInt(area, "type", "Type");
                if (type == (int)HideoutAreas.Generator)
                {
                    generatorArea = area;
                    break;
                }
            }
        }

        if (generatorArea is null)
        {
            return areaStateByType.TryGetValue((int)HideoutAreas.Generator, out var fallbackState)
                ? new HideoutGeneratorStatusDto(fallbackState.Level, false, 0, Math.Min(6, fallbackState.Level * 2))
                : null;
        }

        var level = ProfileValueReader.TryGetInt(generatorArea, "Level", "level")
            ?? (areaStateByType.TryGetValue((int)HideoutAreas.Generator, out var s) ? s.Level : 0);
        var activeFlag = ProfileValueReader.TryGetBool(generatorArea, "Active", "active") ?? false;
        var slotsObj = ProfileValueReader.GetObject(generatorArea, "Slots", "slots");

        var totalSlots = 0;
        var filledSlots = 0;
        var totalFuelUnits = 0d;
        var totalCapacityUnits = 0d;

        if (slotsObj is IEnumerable slots)
        {
            foreach (var slot in slots)
            {
                if (slot is null) continue;
                totalSlots++;
                var itemsObj = ProfileValueReader.GetObject(slot, "Items", "items", "Item", "item");
                if (itemsObj is not IEnumerable slotItems) continue;

                foreach (var fuelItem in slotItems)
                {
                    if (fuelItem is null) continue;
                    var tpl = ProfileValueReader.GetString(fuelItem, "Template", "_tpl", "Tpl", "tpl")?.Trim();
                    // Expeditionary fuel tank (blue) = 60, Metal fuel tank (grey) = 100
                    var maxCap = string.Equals(tpl, "5d1b371186f774253763a656", StringComparison.OrdinalIgnoreCase)
                        ? 60d
                        : 100d;
                    var upd = ProfileValueReader.GetObject(fuelItem, "Upd", "upd");
                    var resource = ProfileValueReader.GetObject(upd, "Resource", "resource");
                    var remaining = resource is null
                        ? maxCap
                        : Math.Max(0d, ProfileValueReader.TryGetDouble(resource, "Value", "value") ?? 0d);
                    totalCapacityUnits += maxCap;
                    if (remaining > 0d)
                    {
                        filledSlots++;
                        totalFuelUnits += Math.Min(remaining, maxCap);
                    }
                    break;
                }
            }
        }

        if (totalSlots == 0 && level > 0)
        {
            totalSlots = Math.Min(6, level * 2);
        }

        var isPowered = level > 0 && activeFlag && (totalSlots == 0 || filledSlots > 0);
        int? fuelPercent = totalCapacityUnits > 0d
            ? (int)Math.Clamp(Math.Round((totalFuelUnits / totalCapacityUnits) * 100d), 0d, 100d)
            : (level > 0 ? 0 : null);

        // EFT base generator burn rate is ~0.0013194444 units/sec (100 units ~= 21h 3m); Solar Power Lv.1 halves burn rate.
        int? fuelSeconds = null;
        if (totalFuelUnits > 0d)
        {
            var hasSolar = areaStateByType.TryGetValue((int)HideoutAreas.SolarPower, out var solar) && solar.Level >= 1;
            var burnRatePerSec = hasSolar ? 0.0006597222d : 0.0013194444d;
            fuelSeconds = (int)Math.Max(0d, Math.Round(totalFuelUnits / burnRatePerSec));
        }

        return new HideoutGeneratorStatusDto(
            Level: level,
            IsActive: isPowered,
            FuelSlotsFilled: filledSlots,
            FuelSlotsTotal: totalSlots,
            FuelRemainingPercent: fuelPercent,
            FuelRemainingSeconds: fuelSeconds);
    }

    private static bool IsGeneratorPowered(object? hideout)
    {
        var areas = ProfileValueReader.GetObject(hideout, "Areas", "areas");
        if (areas is not IEnumerable enumerable)
        {
            return true;
        }

        object? generatorArea = null;
        foreach (var area in enumerable)
        {
            var type = ProfileValueReader.TryGetInt(area, "type", "Type");
            if (type == (int)HideoutAreas.Generator)
            {
                generatorArea = area;
                break;
            }
        }

        if (generatorArea is null)
        {
            return true;
        }

        var level = ProfileValueReader.TryGetInt(generatorArea, "Level", "level");
        if (level is <= 0)
        {
            return false;
        }

        var active = ProfileValueReader.TryGetBool(generatorArea, "Active", "active");
        if (active == false)
        {
            return false;
        }

        var slotsObj = ProfileValueReader.GetObject(generatorArea, "Slots", "slots");
        if (slotsObj is IEnumerable slots)
        {
            var hasFuel = false;
            foreach (var slot in slots)
            {
                if (slot is null)
                {
                    continue;
                }

                var itemsObj = ProfileValueReader.GetObject(slot, "Items", "items", "Item", "item");
                if (itemsObj is not IEnumerable slotItems)
                {
                    continue;
                }

                foreach (var fuelItem in slotItems)
                {
                    if (fuelItem is null)
                    {
                        continue;
                    }

                    var upd = ProfileValueReader.GetObject(fuelItem, "Upd", "upd");
                    var resource = ProfileValueReader.GetObject(upd, "Resource", "resource");
                    if (resource is null)
                    {
                        hasFuel = true;
                        break;
                    }

                    var value = ProfileValueReader.TryGetDouble(resource, "Value", "value");
                    if (value is > 0d)
                    {
                        hasFuel = true;
                        break;
                    }
                }

                if (hasFuel)
                {
                    break;
                }
            }

            if (!hasFuel)
            {
                return false;
            }
        }

        return active ?? true;
    }

    private static IReadOnlyDictionary<string, int> ExtractActiveCraftToolsByTpl(
        object? pmc,
        FrozenSet<string> relevantIds)
    {
        var hideout = ProfileValueReader.GetObject(pmc, "Hideout", "hideout");
        var production = ProfileValueReader.GetObject(hideout, "Production", "production");
        var toolCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (production is null)
        {
            return toolCounts;
        }

        foreach (var (_, entryValue) in ProfileValueReader.EnumerateKeyValuePairs(production))
        {
            if (entryValue is null)
            {
                continue;
            }

            var inProgress = ProfileValueReader.TryGetBool(entryValue, "InProgress", "inProgress");
            var availableForFinish = ProfileValueReader.TryGetBool(entryValue, "AvailableForFinish", "availableForFinish");
            var sptIsComplete = ProfileValueReader.TryGetBool(entryValue, "SptIsComplete", "sptIsComplete");
            if (inProgress != true && sptIsComplete != true && availableForFinish != true && sptIsComplete.HasValue)
            {
                continue;
            }

            var toolsObj = ProfileValueReader.GetObject(entryValue, "SptRequiredTools", "sptRequiredTools");
            if (toolsObj is not IEnumerable tools)
            {
                continue;
            }

            foreach (var tool in tools)
            {
                if (tool is null)
                {
                    continue;
                }

                var tpl = PmcProfileReader.GetTemplateId(tool);
                if (tpl.Length == 0 || !relevantIds.Contains(tpl))
                {
                    continue;
                }

                var (stack, _) = PmcProfileReader.ReadStack(ProfileValueReader.GetObject(tool, "Upd", "upd"));
                var cappedStack = Math.Min(int.MaxValue, stack);
                toolCounts.TryGetValue(tpl, out var current);
                toolCounts[tpl] = (int)Math.Min(int.MaxValue, (long)current + cappedStack);
            }
        }

        return toolCounts;
    }

    private static IReadOnlySet<string> ExtractCompletedTaskIds(object? pmc)
    {
        var completed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tasksObj = ProfileValueReader.GetObject(pmc, "Quests", "quests");
        if (tasksObj is not IEnumerable tasks)
        {
            return completed;
        }

        foreach (var task in tasks)
        {
            if (task is null)
            {
                continue;
            }

            var qid = ProfileValueReader.GetString(task, "QId", "qId", "Id", "_id")?.Trim();
            if (string.IsNullOrWhiteSpace(qid))
            {
                continue;
            }

            var statusObj = ProfileValueReader.GetObject(task, "Status", "status");
            if (statusObj is null)
            {
                continue;
            }

            var isSuccess = (statusObj is Enum e && Convert.ToInt32(e, CultureInfo.InvariantCulture) == (int)TaskStatus.Success)
                || (int.TryParse(statusObj.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric)
                    && numeric == (int)TaskStatus.Success)
                || string.Equals(statusObj.ToString(), nameof(TaskStatus.Success), StringComparison.OrdinalIgnoreCase);

            if (isSuccess)
            {
                completed.Add(qid);
            }
        }

        return completed;
    }

    private IReadOnlySet<string> ExtractTraderUnlockedIds(object? pmc)
    {
        var unlockedTraders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var disabledTraders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var traders = ProfileValueReader.GetObject(pmc, "TradersInfo", "tradersInfo");
        foreach (var (key, value) in ProfileValueReader.EnumerateKeyValuePairs(traders))
        {
            if (string.IsNullOrWhiteSpace(key) || value is null)
            {
                continue;
            }

            var trimmedKey = key.Trim();
            if (ProfileValueReader.TryGetBool(value, "Disabled", "disabled") == true)
            {
                disabledTraders.Add(trimmedKey);
            }

            if (ProfileValueReader.TryGetBool(value, "Unlocked", "unlocked") == true)
            {
                unlockedTraders.Add(trimmedKey);
            }
        }

        if (_tradersTable is not null)
        {
            foreach (var (traderId, trader) in _tradersTable)
            {
                if (trader?.Base?.UnlockedByDefault != true)
                {
                    continue;
                }

                var id = traderId.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(id) && !disabledTraders.Contains(id))
                {
                    unlockedTraders.Add(id);
                }
            }
        }

        return unlockedTraders;
    }

    private static IReadOnlySet<string> ExtractUnlockedProductionRecipeIds(object? pmc)
    {
        var unlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unlockedInfo = ProfileValueReader.GetObject(pmc, "UnlockedInfo", "unlockedInfo");
        var recipesObj = ProfileValueReader.GetObject(unlockedInfo, "UnlockedProductionRecipe", "unlockedProductionRecipe");
        if (recipesObj is not IEnumerable recipes)
        {
            return unlocked;
        }

        foreach (var entry in recipes)
        {
            var id = entry?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(id))
            {
                unlocked.Add(id);
            }
        }

        return unlocked;
    }

    internal sealed class PreparedHideoutProgressSnapshot
    {
        internal PreparedHideoutProgressSnapshot(
            IReadOnlyList<HideoutAreaDefinition> definitions,
            IReadOnlyDictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)> areaStateByType,
            IReadOnlyDictionary<string, int> totalByTpl,
            IReadOnlyDictionary<string, int> firByTpl,
            IReadOnlyDictionary<string, int> traderLoyaltyById,
            IReadOnlyDictionary<string, int> skillXpById,
            IReadOnlyList<HideoutProductionRecipeDefinition>? recipes,
            IReadOnlyList<HideoutActiveCraftDto> activeCrafts,
            HideoutProgressVersionResponseDto version,
            IReadOnlySet<string>? completedTaskIds = null,
            IReadOnlySet<string>? traderUnlockedById = null,
            IReadOnlySet<string>? unlockedRecipeIds = null,
            IReadOnlyDictionary<string, int>? activeCraftToolsByTpl = null,
            string? profileEdition = null,
            TaskTreeIndexResponseDto? tree = null,
            IReadOnlyDictionary<string, int>? functionalTotalByTpl = null,
            IReadOnlyDictionary<string, int>? functionalFirByTpl = null,
            HideoutGeneratorStatusDto? generator = null,
            string? productionCatalogVersion = null)
        {
            Definitions = definitions;
            AreaStateByType = areaStateByType;
            TotalByTpl = totalByTpl;
            FirByTpl = firByTpl;
            TraderLoyaltyById = traderLoyaltyById;
            SkillXpById = skillXpById;
            Recipes = recipes;
            ActiveCrafts = activeCrafts;
            Version = version;
            CompletedTaskIds = completedTaskIds ?? EmptyStringSet;
            TraderUnlockedById = traderUnlockedById ?? EmptyStringSet;
            UnlockedRecipeIds = unlockedRecipeIds ?? EmptyStringSet;
            ActiveCraftToolsByTpl = activeCraftToolsByTpl ?? EmptyCounts;
            ProfileEdition = profileEdition;
            Tree = tree;
            FunctionalTotalByTpl = functionalTotalByTpl;
            FunctionalFirByTpl = functionalFirByTpl;
            Generator = generator;
            ProductionCatalogVersion = productionCatalogVersion ?? string.Empty;
        }

        private static readonly IReadOnlySet<string> EmptyStringSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly IReadOnlyDictionary<string, int> EmptyCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        internal IReadOnlyList<HideoutAreaDefinition> Definitions { get; }

        internal IReadOnlyDictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)> AreaStateByType { get; }

        internal IReadOnlyDictionary<string, int> TotalByTpl { get; }

        internal IReadOnlyDictionary<string, int> FirByTpl { get; }

        internal IReadOnlyDictionary<string, int> TraderLoyaltyById { get; }

        internal IReadOnlyDictionary<string, int> SkillXpById { get; }

        internal IReadOnlyList<HideoutProductionRecipeDefinition>? Recipes { get; }

        internal IReadOnlyList<HideoutActiveCraftDto> ActiveCrafts { get; }

        internal HideoutProgressVersionResponseDto Version { get; }

        internal IReadOnlySet<string> CompletedTaskIds { get; }

        internal IReadOnlySet<string> TraderUnlockedById { get; }

        internal IReadOnlySet<string> UnlockedRecipeIds { get; }

        internal IReadOnlyDictionary<string, int> ActiveCraftToolsByTpl { get; }

        internal string? ProfileEdition { get; }

        internal TaskTreeIndexResponseDto? Tree { get; }

        internal IReadOnlyDictionary<string, int>? FunctionalTotalByTpl { get; }

        internal IReadOnlyDictionary<string, int>? FunctionalFirByTpl { get; }

        internal HideoutGeneratorStatusDto? Generator { get; }

        internal string ProductionCatalogVersion { get; }
    }
}
