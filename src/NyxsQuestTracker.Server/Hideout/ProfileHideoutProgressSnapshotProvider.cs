using System;
using System.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Skills;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums.Hideout;

namespace NyxsQuestTracker.Server.Hideout;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileHideoutProgressSnapshotProvider
{
    private const string ApiVersion = "1";
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);
    private static readonly FrozenSet<string> CurrencyTemplateIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "5449016a4bdc2d6f028b456f", // Roubles
        "5696686a4bdc2da3298b456a", // Dollars
        "569668774bdc2da2298b4568", // Euros
        "59faff1d86f7746c51718c9c", // Physical Bitcoin
        "5d235b4d86f7742e017bc88a", // GP coin
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly HideoutCatalogFileService _db;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SptDisplayNameResolver _display;
    private readonly FirInventoryCounter _fir;
    private readonly SkillDisplayNameResolver _skillDisplayNames;
    private readonly QuestBoardSnapshotCache _snapshotCache;
    private readonly HideoutProductionCatalogFileService? _productionCatalog;

    public ProfileHideoutProgressSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        HideoutCatalogFileService db,
        HideoutLocaleResolver hideoutLocale,
        SptDisplayNameResolver display,
        FirInventoryCounter fir,
        SkillDisplayNameResolver skillDisplayNames,
        QuestBoardSnapshotCache snapshotCache,
        HideoutProductionCatalogFileService? productionCatalog = null)
    {
        _profileResolver = profileResolver;
        _db = db;
        _hideoutLocale = hideoutLocale;
        _display = display;
        _fir = fir;
        _skillDisplayNames = skillDisplayNames;
        _snapshotCache = snapshotCache;
        _productionCatalog = productionCatalog;
    }

    public HideoutProgressVersionResponseDto BuildVersion(string? requestedProfileId = null)
    {
        return BuildVersion(PrepareSnapshot(requestedProfileId));
    }

    internal PreparedHideoutProgressSnapshot PrepareSnapshot(string? requestedProfileId = null)
    {
        var (profileId, pmc, profile) = ResolveProfile(requestedProfileId);
        var localeCode = _display.ActiveLocaleCode;
        return _snapshotCache.GetOrCreate(
            $"hideout:{localeCode}",
            profileId,
            SnapshotCacheLifetime,
            () => PrepareSnapshotCore(pmc, profile, localeCode));
    }

    private PreparedHideoutProgressSnapshot PrepareSnapshotCore(object? pmc, QuestStatusProfileDto profile, string localeCode)
    {
        var definitions = SelectPlayerFacingAreas(_db.LoadAreas(out var catalogVersion));
        var areaStateByType = ExtractAreaStates(pmc);
        var (totalByTpl, firByTpl) = _fir.CountStacksByTpl(GetInventoryItems(pmc));
        var (traderLoyaltyById, traderStandingById) = ExtractTraderProgress(pmc);
        var skillXpById = ExtractSkillXp(pmc);
        var productionCatalogVersion = string.Empty;
        var recipes = _productionCatalog is not null
            ? _productionCatalog.LoadRecipes(out productionCatalogVersion)
            : null;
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
            activeCrafts);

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
            versionResponse);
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
                        firByTpl),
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
            ? BuildCraftRecipes(prepared.Recipes, totalByTpl, firByTpl)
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

    private (string ProfileId, object? Pmc, QuestStatusProfileDto Profile) ResolveProfile(string? requestedProfileId)
    {
        var (profileId, pmc) = _profileResolver.Resolve(requestedProfileId);
        var info = ProfileValueReader.GetObject(pmc, "Info");
        return (
            ProfileId: profileId ?? string.Empty,
            Pmc: pmc,
            Profile: new QuestStatusProfileDto(
                ProfileId: profileId ?? string.Empty,
                Nickname: ProfileValueReader.GetString(info, "Nickname") ?? string.Empty,
                Side: ProfileValueReader.GetString(info, "Side") ?? string.Empty,
                Level: ProfileValueReader.GetInt(info, "Level")));
    }

    internal static string ComputeHideoutVersion(
        QuestStatusProfileDto profile,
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
        QuestStatusProfileDto profile,
        string catalogVersion,
        IReadOnlyDictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)> areaStateByType,
        IReadOnlyDictionary<string, int> firByTpl,
        IReadOnlyDictionary<string, int> traderLoyaltyById,
        IReadOnlyDictionary<string, double> traderStandingById,
        IReadOnlyDictionary<string, int> skillXpById,
        string? localeCode = null,
        IReadOnlyDictionary<string, int>? totalByTpl = null,
        string? productionCatalogVersion = null,
        IReadOnlyList<HideoutActiveCraftDto>? activeCrafts = null)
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
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()))).ToLowerInvariant();

    private IReadOnlyList<HideoutRequirementDto> EvaluateRequirements(
        IReadOnlyList<HideoutRequirementRaw> raws,
        IReadOnlyDictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)> areaStateByType,
        IReadOnlyDictionary<string, int> traderLoyaltyById,
        IReadOnlyDictionary<string, int> skillXpById,
        IReadOnlyDictionary<string, int> totalByTpl,
        IReadOnlyDictionary<string, int> firByTpl)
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
                var traderName = _display.TraderNameOrId(traderId);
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

            list.Add(new HideoutRequirementDto(kind, kind, null, null, false, false));
        }

        return list;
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
        IReadOnlyDictionary<string, int> firByTpl)
    {
        var list = new List<HideoutCraftRecipeDto>();

        foreach (var recipe in recipes)
        {
            if (!string.Equals(recipe.Section, "recipes", StringComparison.OrdinalIgnoreCase)
                || recipe.Continuous
                || recipe.IsLocked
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

                ingredients.Add(new HideoutCraftIngredientDto(
                    TemplateId: tpl,
                    Label: _display.ItemNameOrTpl(tpl),
                    Count: count,
                    IsTool: isTool,
                    RequiresFoundInRaid: requiresFir,
                    InStashCount: inStashCount));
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
                RequiredQuestIds: recipe.QuestIds,
                Ingredients: ingredients));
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

            _ = ProfileValueReader.TryGetDouble(entryValue, "Progress", "progress");

            var inProgress = ProfileValueReader.TryGetBool(entryValue, "InProgress", "inProgress");
            var availableForFinish = ProfileValueReader.TryGetBool(entryValue, "AvailableForFinish", "availableForFinish");
            var sptIsComplete = ProfileValueReader.TryGetBool(entryValue, "SptIsComplete", "sptIsComplete");
            var sptIsScavCase = ProfileValueReader.TryGetBool(entryValue, "SptIsScavCase", "sptIsScavCase");
            var sptIsCultistCircle = ProfileValueReader.TryGetBool(entryValue, "SptIsCultistCircle", "sptIsCultistCircle");
            var sptIsContinuous = ProfileValueReader.TryGetBool(entryValue, "SptIsContinuous", "sptIsContinuous");

            long? completeTimeUnix = startTimestampUnix.HasValue && productionTimeSeconds > 0
                ? startTimestampUnix.Value + productionTimeSeconds
                : null;

            var isReadyToCollect = sptIsComplete == true
                || availableForFinish == true
                || (completeTimeUnix.HasValue && nowUnix >= completeTimeUnix.Value && inProgress != false);

            if (inProgress != true && !isReadyToCollect && sptIsComplete.HasValue)
            {
                continue;
            }

            HideoutProductionRecipeDefinition? matchedRecipe = null;
            recipesById?.TryGetValue(recipeId, out matchedRecipe);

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
                IsCultistCircle: isCultistCircle));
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

    private static object? GetInventoryItems(object? pmc)
        => ProfileValueReader.GetObject(ProfileValueReader.GetObject(pmc, "Inventory"), "Items");

    private static (
        IReadOnlyDictionary<string, int> LoyaltyById,
        IReadOnlyDictionary<string, double> StandingById) ExtractTraderProgress(object? pmc)
    {
        var loyaltyById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var standingById = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var traders = ProfileValueReader.GetObject(pmc, "TradersInfo");
        foreach (var entry in ProfileValueReader.EnumerateKeyValuePairs(traders))
        {
            if (string.IsNullOrWhiteSpace(entry.Key))
            {
                continue;
            }

            var traderId = entry.Key.Trim();
            loyaltyById[traderId] = ProfileValueReader.TryGetInt(
                entry.Value,
                "LoyaltyLevel",
                "loyaltyLevel",
                "loyalty_level") ?? 0;
            standingById[traderId] = ProfileValueReader.TryGetDouble(entry.Value, "Standing", "standing") ?? 0d;
        }

        return (loyaltyById, standingById);
    }

    private static IReadOnlyDictionary<string, int> ExtractSkillXp(object? pmc)
    {
        var skillXpById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var common = ProfileValueReader.GetObject(ProfileValueReader.GetObject(pmc, "Skills"), "Common");
        if (common is not IEnumerable enumerable)
        {
            return skillXpById;
        }

        foreach (var skill in enumerable)
        {
            var id = ProfileValueReader.GetString(skill, "Id", "Name", "name") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var progress = ProfileValueReader.TryGetDouble(skill, "Progress") ?? 0d;
            skillXpById[id.Trim()] = (int)Math.Round(progress, MidpointRounding.AwayFromZero);
        }

        return skillXpById;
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
            HideoutProgressVersionResponseDto version)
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
        }

        internal IReadOnlyList<HideoutAreaDefinition> Definitions { get; }

        internal IReadOnlyDictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)> AreaStateByType { get; }

        internal IReadOnlyDictionary<string, int> TotalByTpl { get; }

        internal IReadOnlyDictionary<string, int> FirByTpl { get; }

        internal IReadOnlyDictionary<string, int> TraderLoyaltyById { get; }

        internal IReadOnlyDictionary<string, int> SkillXpById { get; }

        internal IReadOnlyList<HideoutProductionRecipeDefinition>? Recipes { get; }

        internal IReadOnlyList<HideoutActiveCraftDto> ActiveCrafts { get; }

        internal HideoutProgressVersionResponseDto Version { get; }
    }
}
