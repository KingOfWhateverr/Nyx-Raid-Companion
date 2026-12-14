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
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Servers;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Hideout;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileHideoutProgressSnapshotProvider
{
    private const string ApiVersion = RaidBoardVersions.ApiVersion;
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);
    private static readonly FrozenSet<string> CurrencyTemplateIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "5449016a4bdc2d6f028b456f", // Roubles
        "5696686a4bdc2da3298b456a", // Dollars
        "569668774bdc2da2298b4568", // Euros
        "59faff1d86f7746c51718c9c", // Physical Bitcoin
        "5d235b4d86f7742e017bc88a", // GP coin
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly object TemplateGate = new();
    private static (string Catalog, string Production, FrozenSet<string> Ids)? s_templates;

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
        SaveServer? saveServer = null)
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
    }

    internal static void InvalidateStaticCache()
    {
        lock (TemplateGate)
        {
            s_templates = null;
        }
    }

    public HideoutProgressVersionResponseDto BuildVersion(string? requestedProfileId = null)
    {
        return BuildVersion(PrepareSnapshot(requestedProfileId));
    }

    internal HideoutProgressVersionResponseDto BuildVersion(
        SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto tree)
        => BuildVersion(PrepareSnapshot(resolved));

    internal PreparedHideoutProgressSnapshot PrepareSnapshot(string? requestedProfileId = null)
        => PrepareSnapshot(new SelectedPmcProfileResult(_profileResolver.Resolve(requestedProfileId)));

    private PreparedHideoutProgressSnapshot PrepareSnapshot(SelectedPmcProfileResult resolved)
    {
        var localeCode = _display.ActiveLocaleCode;
        var profileEdition = ResolveProfileEdition(resolved);
        return _snapshotCache.GetOrCreate(
            $"hideout:{localeCode}",
            resolved.ProfileId,
            SnapshotCacheLifetime,
            () => PrepareSnapshotCore(resolved, localeCode, profileEdition),
            cached => string.Equals(cached.Version.Profile.Side, resolved.Profile.Side, StringComparison.OrdinalIgnoreCase)
                && string.Equals(cached.ProfileEdition, profileEdition, StringComparison.OrdinalIgnoreCase));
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
        SelectedPmcProfileResult resolved, string localeCode, string? profileEdition)
    {
        var pmc = resolved.PmcData;
        var profile = resolved.ProfileWithoutExperience;
        var definitions = _db.LoadPlayerFacingAreas(out var catalogVersion);
        var areaStateByType = ExtractAreaStates(pmc);
        var (traderLoyaltyById, traderStandingById) = PmcProfileReader.ExtractTraderProgress(pmc);
        var traderUnlockedById = ExtractTraderUnlockedIds(pmc);
        var completedTaskIds = ExtractCompletedTaskIds(pmc);
        var unlockedRecipeIds = ExtractUnlockedProductionRecipeIds(pmc);
        var skillXpById = resolved.SkillXp;
        var productionCatalogVersion = string.Empty;
        var recipes = _productionCatalog is not null
            ? _productionCatalog.LoadRecipes(out productionCatalogVersion)
            : null;
        var relevantIds = GetRelevantTemplateIds(definitions, catalogVersion, recipes, productionCatalogVersion);
        var inventory = resolved.GetInventory();
        var (allowedRoots, excludedRoots) = ExtractSpendableInventoryScope(inventory);
        var (totalByTpl, firByTpl) = _fir.CountStacksByTpl(inventory, relevantIds, allowedRoots, excludedRoots);
        var activeCraftToolsByTpl = ExtractActiveCraftToolsByTpl(pmc, relevantIds);
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var activeCrafts = ExtractActiveCrafts(pmc, recipes, nowUnix);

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
            profileEdition);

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
            profileEdition);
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
                        prepared.TraderUnlockedById),
                    ConstructionTimeSeconds: stage.ConstructionTimeSeconds));
            }

            long? completeTimeUnix = isConstructing && state.CompleteTimeUnix is > 0
                ? state.CompleteTimeUnix.Value
                : null;
            var nextStage = upcomingStages.FirstOrDefault();
            var canUpgradeNow = !isConstructing
                && nextStage is not null
                && nextStage.Requirements.Count > 0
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
                prepared.ProfileEdition)
            : null;

        return new HideoutProgressResponseDto(
            ApiVersion: prepared.Version.ApiVersion,
            HideoutVersion: prepared.Version.HideoutVersion,
            GeneratedAtUtc: prepared.Version.GeneratedAtUtc,
            Profile: prepared.Version.Profile,
            Areas: areas,
            HideoutFirPolicy: hideoutFirPolicy,
            CraftRecipes: craftRecipes,
            ActiveCrafts: prepared.ActiveCrafts);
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
        string? profileEdition = null)
    {
        var canonical = new StringBuilder(8 * 1024);

        void Add(string value)
        {
            canonical.Append(value);
        }

        Add("L|");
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

        return HashCanonical(canonical);
    }

    private static string ComputeCatalogVersion(IReadOnlyList<HideoutAreaDefinition> definitions)
    {
        var canonical = new StringBuilder(8 * 1024);
        foreach (var definition in definitions.OrderBy(x => x.Type))
        {
            canonical.Append("D|")
                .Append(definition.Type.ToString(CultureInfo.InvariantCulture))
                .Append('|')
                .Append(definition.MaxLevel.ToString(CultureInfo.InvariantCulture))
                .Append('|')
                .Append(definition.ParentAreaId ?? string.Empty)
                .Append('|');
            foreach (var stage in definition.Stages.OrderBy(x => x.Key))
            {
                canonical.Append(stage.Key.ToString(CultureInfo.InvariantCulture));
                if (stage.Value.ConstructionTimeSeconds.HasValue)
                {
                    canonical.Append('@')
                        .Append(stage.Value.ConstructionTimeSeconds.Value.ToString(CultureInfo.InvariantCulture));
                }

                canonical.Append(':');
                foreach (var requirement in stage.Value.Requirements)
                {
                    canonical.Append(requirement.Kind ?? string.Empty)
                        .Append('=')
                        .Append(requirement.Payload.GetRawText())
                        .Append(',');
                }

                canonical.Append(';');
            }

            canonical.Append(';');
        }

        return HashCanonical(canonical);
    }

    private static string HashCanonical(StringBuilder canonical)
        => Sha256Hex.Compute(canonical.ToString());

    private IReadOnlyList<HideoutRequirementDto> EvaluateRequirements(
        IReadOnlyList<HideoutRequirementRaw> raws,
        IReadOnlyDictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)> areaStateByType,
        IReadOnlyDictionary<string, int> traderLoyaltyById,
        IReadOnlyDictionary<string, int> skillXpById,
        IReadOnlyDictionary<string, int> totalByTpl,
        IReadOnlyDictionary<string, int> firByTpl,
        IReadOnlySet<string>? completedTaskIds = null,
        IReadOnlySet<string>? traderUnlockedById = null)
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
                var areaType = ProfileValueReader.GetInt(raw.Payload, "areaType");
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

            if (kind.Equals("Item", StringComparison.OrdinalIgnoreCase))
            {
                var tpl = (ProfileValueReader.GetString(raw.Payload, "templateId") ?? string.Empty).Trim();
                var required = ProfileValueReader.GetInt(raw.Payload, "count") ?? 0;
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
                    Display: ResolveTaskDisplayName(taskId, activeLocale),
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
        string? profileEdition = null)
    {
        var list = new List<HideoutCraftRecipeDto>();

        foreach (var recipe in recipes)
        {
            var isUnlocked = !recipe.IsLocked
                || (unlockedRecipeIds is not null && unlockedRecipeIds.Contains(recipe.RecipeId));
            if (!string.Equals(recipe.Section, "recipes", StringComparison.OrdinalIgnoreCase)
                || recipe.Continuous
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
                var sourceCounts = requiresFir ? firByTpl : totalByTpl;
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
        long nowUnix)
    {
        var hideout = ProfileValueReader.GetObject(pmc, "Hideout", "hideout");
        var production = ProfileValueReader.GetObject(hideout, "Production", "production");
        if (production is null)
        {
            return Array.Empty<HideoutActiveCraftDto>();
        }

        var isGeneratorPowered = IsGeneratorPowered(hideout);
        var speedWithoutFuel = _productionCatalog?.GeneratorSpeedWithoutFuel ?? 0.07d;
        var lastUpdateUnix = ProfileValueReader.TryGetLong(hideout, "SptUpdateLastRunTimestamp", "sptUpdateLastRunTimestamp");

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
            var productionTimeSeconds = rawProductionTime is > 0 && double.IsFinite(rawProductionTime.Value)
                ? (int)Math.Round(Math.Min(rawProductionTime.Value, int.MaxValue), MidpointRounding.AwayFromZero)
                : 0;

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

            var alreadyFinished = sptIsComplete == true || availableForFinish == true;
            var runsWithoutGenerator = isScavCase || isCultistCircle;
            var isPaused = !alreadyFinished
                && (interrupted == true
                    || (!runsWithoutGenerator && !isGeneratorPowered && needFuelForAllProductionTime == true));

            var clampedProgress = rawProgress.HasValue && double.IsFinite(rawProgress.Value) && rawProgress.Value > 0d
                ? Math.Min(rawProgress.Value, productionTimeSeconds)
                : 0d;
            var progressSeconds = (int)Math.Round(clampedProgress, MidpointRounding.AwayFromZero);
            var remainingSeconds = productionTimeSeconds > 0
                ? Math.Max(0, productionTimeSeconds - progressSeconds)
                : 0;

            long? completeTimeUnix = null;
            if (!isPaused && productionTimeSeconds > 0)
            {
                if (alreadyFinished)
                {
                    completeTimeUnix = startTimestampUnix + remainingSeconds;
                }
                else
                {
                    // Progress is elapsed craft time at the last SPT tick. Without a
                    // tick timestamp, start + progress also covers a fresh craft.
                    var anchorUnix = lastUpdateUnix is > 0
                        ? Math.Max(startTimestampUnix ?? 0, lastUpdateUnix.Value)
                        : startTimestampUnix + progressSeconds;
                    var wallRemainingSeconds = !runsWithoutGenerator && !isGeneratorPowered && needFuelForAllProductionTime == false
                        ? long.CreateSaturating(Math.Ceiling(remainingSeconds / speedWithoutFuel))
                        : remainingSeconds;
                    if (anchorUnix is { } anchor)
                    {
                        completeTimeUnix = anchor + Math.Min(wallRemainingSeconds, long.MaxValue - anchor);
                    }
                }
            }

            var isReadyToCollect = alreadyFinished || (completeTimeUnix is { } deadline && nowUnix >= deadline && inProgress != false);

            if (inProgress != true && !isReadyToCollect && sptIsComplete.HasValue)
            {
                continue;
            }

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
            }

            var areaName = areaType.HasValue
                ? _hideoutLocale.GetAreaName(areaType.Value)
                : string.Empty;

            var (firstProductTpl, firstProductCount) = ReadFirstProduct(
                ProfileValueReader.GetObject(entryValue, "Products", "products"));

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

            var count = recipeProductTpl is not null
                ? Math.Max(1, matchedRecipe!.Count ?? 1)
                : firstProductTpl is not null
                    ? Math.Max(1, firstProductCount)
                    : 1;

            list.Add(new HideoutActiveCraftDto(
                RecipeId: recipeId,
                AreaType: areaType,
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

        return list
            .OrderBy(static c => c.AreaType ?? int.MaxValue)
            .ThenBy(static c => c.StartTimestampUnix ?? long.MaxValue)
            .ThenBy(static c => c.RecipeId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static (string? TemplateId, int Count) ReadFirstProduct(object? productsObj)
    {
        if (productsObj is not IEnumerable enumerable)
        {
            return (null, 1);
        }

        foreach (var product in enumerable)
        {
            if (product is null)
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
            return (tpl, Math.Max(1, stack));
        }

        return (null, 1);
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

    private static FrozenSet<string> GetRelevantTemplateIds(
        IReadOnlyList<HideoutAreaDefinition> definitions,
        string catalogVersion,
        IReadOnlyList<HideoutProductionRecipeDefinition>? recipes,
        string productionVersion)
    {
        lock (TemplateGate)
        {
            if (s_templates is { } cached && cached.Catalog == catalogVersion && cached.Production == productionVersion)
            {
                return cached.Ids;
            }

            var stageInputs = definitions.SelectMany(static area => area.Stages.Values)
                .SelectMany(static stage => stage.Requirements)
                .Select(static requirement => requirement.Payload);
            var craftInputs = (recipes ?? []).SelectMany(static recipe => recipe.Requirements)
                .Select(static requirement => requirement.Payload);
            var ids = stageInputs.Concat(craftInputs)
                .Select(static payload => ProfileValueReader.GetString(payload, "templateId")?.Trim())
                .OfType<string>()
                .Where(static id => id.Length > 0)
                .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
            s_templates = (catalogVersion, productionVersion, ids);
            return ids;
        }
    }

    private string ResolveTaskDisplayName(string taskId, string activeLocale)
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

        if (_taskIndexProvider is not null && _taskIndexProvider.TryGetCachedTree(out var tree))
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

        var active = ProfileValueReader.TryGetBool(generatorArea, "Active", "active");
        if (active == false)
        {
            return false;
        }

        var slotsObj = ProfileValueReader.GetObject(generatorArea, "Slots", "slots");
        if (slotsObj is IEnumerable slots)
        {
            var slotCount = 0;
            var hasFuel = false;
            foreach (var slot in slots)
            {
                if (slot is null)
                {
                    continue;
                }

                slotCount++;
                var itemsObj = ProfileValueReader.GetObject(slot, "Items", "items");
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

            if (slotCount > 0 && !hasFuel)
            {
                return false;
            }
        }

        return active ?? true;
    }

    private static (IReadOnlySet<string>? AllowedRoots, IReadOnlySet<string>? ExcludedRoots) ExtractSpendableInventoryScope(
        ParsedPmcInventory inventory)
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (inventory.StashRootId is { } stashId)
        {
            allowed.Add(stashId);
        }

        if (inventory.SortingTableRootId is { } sortingTableId)
        {
            allowed.Add(sortingTableId);
        }

        var excluded = new HashSet<string>(inventory.HideoutStashRootIds ?? (IEnumerable<string>)[], StringComparer.OrdinalIgnoreCase);
        if (inventory.EquipmentRootId is { } equipmentId)
        {
            excluded.Add(equipmentId);
        }

        if (inventory.TaskRaidRootId is { } taskRaidId)
        {
            excluded.Add(taskRaidId);
        }

        if (inventory.TaskStashRootId is { } taskStashId)
        {
            excluded.Add(taskStashId);
        }

        return (allowed.Count > 0 ? allowed : null, excluded.Count > 0 ? excluded : null);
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

    private static IReadOnlySet<string> ExtractTraderUnlockedIds(object? pmc)
    {
        var unlockedTraders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var traders = ProfileValueReader.GetObject(pmc, "TradersInfo", "tradersInfo");
        foreach (var (key, value) in ProfileValueReader.EnumerateKeyValuePairs(traders))
        {
            if (string.IsNullOrWhiteSpace(key) || value is null)
            {
                continue;
            }

            if (ProfileValueReader.TryGetBool(value, "Unlocked", "unlocked") == true)
            {
                unlockedTraders.Add(key.Trim());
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
            string? profileEdition = null)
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
    }
}
