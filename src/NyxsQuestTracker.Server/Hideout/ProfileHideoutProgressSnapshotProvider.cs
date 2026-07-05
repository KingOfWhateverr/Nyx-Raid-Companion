using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Skills;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Hideout;

/// <summary>
/// Builds hideout progress snapshots for the Progress -> Hideout tab.
/// </summary>
[Injectable(InjectionType.Scoped)]
public sealed class ProfileHideoutProgressSnapshotProvider
{
    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly HideoutCatalogFileService _db;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SptDisplayNameResolver _display;
    private readonly FirInventoryCounter _fir;
    private readonly SkillDisplayNameResolver _skillDisplayNames;

    public ProfileHideoutProgressSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        HideoutCatalogFileService db,
        HideoutLocaleResolver hideoutLocale,
        SptDisplayNameResolver display,
        FirInventoryCounter fir,
        SkillDisplayNameResolver skillDisplayNames)
    {
        _profileResolver = profileResolver;
        _db = db;
        _hideoutLocale = hideoutLocale;
        _display = display;
        _fir = fir;
        _skillDisplayNames = skillDisplayNames;
    }

    /// <summary>
    /// Builds the hideout progress payload for the selected PMC profile.
    /// </summary>
    public HideoutProgressResponseDto Build(string? requestedProfileId = null)
    {
        var (_, pmc) = _profileResolver.Resolve(requestedProfileId);
        var defs = _db.LoadAreas(out _, out _);
        var areaStateByType = ExtractAreaStates(pmc);
        var firByTpl = _fir.CountFirStacksByTpl(GetInventoryItems(pmc));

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
                    Requirements: EvaluateRequirements(stage.Requirements, areaStateByType, pmc, firByTpl)));
            }

            areas.Add(new HideoutAreaProgressDto(
                Type: type,
                Name: name,
                CurrentLevel: currentLevel,
                MaxLevel: maxLevel,
                Progress01: progress01,
                IsConstructing: isConstructing,
                CurrentStageDescription: currentDesc,
                NextStage: upcomingStages.FirstOrDefault(),
                UpcomingStages: upcomingStages));
        }

        return new HideoutProgressResponseDto(areas);
    }

    private IReadOnlyList<HideoutRequirementDto> EvaluateRequirements(
        IReadOnlyList<HideoutRequirementRaw> raws,
        IDictionary<int, (int Level, bool IsConstructing)> areaStateByType,
        object? pmc,
        IReadOnlyDictionary<string, int> firByTpl)
    {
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
                    list.Add(new HideoutRequirementDto("Area", "Area upgrade", null, null, false, false));
                    continue;
                }

                var current = areaStateByType.TryGetValue(areaType.Value, out var state) ? state.Level : 0;
                list.Add(new HideoutRequirementDto(
                    Kind: "Area",
                    Display: $"{_hideoutLocale.GetAreaName(areaType.Value)} Level {requiredLevel.Value}",
                    Required: requiredLevel.Value,
                    Current: current,
                    IsMet: current >= requiredLevel.Value,
                    RequiresFoundInRaid: false));
                continue;
            }

            if (kind.Equals("Item", StringComparison.OrdinalIgnoreCase))
            {
                var tpl = ProfileValueReader.GetString(raw.Payload, "templateId") ?? string.Empty;
                var required = ProfileValueReader.GetInt(raw.Payload, "count") ?? 0;
                var current = (!string.IsNullOrWhiteSpace(tpl) && firByTpl.TryGetValue(tpl, out var count)) ? count : 0;
                list.Add(new HideoutRequirementDto(
                    Kind: "Item",
                    Display: string.IsNullOrWhiteSpace(tpl) ? "Item" : _display.ItemNameOrTpl(tpl),
                    Required: required,
                    Current: current,
                    IsMet: current >= required,
                    RequiresFoundInRaid: ProfileValueReader.GetBool(raw.Payload, "onlyFoundInRaid") ?? true));
                continue;
            }

            if (kind.Equals("TraderLoyalty", StringComparison.OrdinalIgnoreCase))
            {
                var traderId = ProfileValueReader.GetString(raw.Payload, "traderId") ?? string.Empty;
                var required = ProfileValueReader.GetInt(raw.Payload, "loyaltyLevel") ?? 0;
                var current = TryGetTraderLoyaltyLevel(pmc, traderId, out var loyalty) ? loyalty : 0;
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
                var current = TryGetSkillLevel(pmc, skillId, out var level) ? level : 0;
                list.Add(new HideoutRequirementDto(
                    Kind: "Skill",
                    Display: $"{_skillDisplayNames.Resolve(skillId)} Level {required}",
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

    private static IDictionary<int, (int Level, bool IsConstructing)> ExtractAreaStates(object? pmc)
    {
        var map = new Dictionary<int, (int, bool)>();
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

            map[type.Value] = (
                ProfileValueReader.TryGetInt(area, "level", "Level") ?? 0,
                ProfileValueReader.TryGetBool(area, "constructing", "Constructing") ?? false);
        }

        return map;
    }

    private static object? GetInventoryItems(object? pmc)
        => ProfileValueReader.GetObject(ProfileValueReader.GetObject(pmc, "Inventory"), "Items");

    private static bool TryGetTraderLoyaltyLevel(object? pmc, string traderId, out int loyaltyLevel)
    {
        loyaltyLevel = 0;
        if (string.IsNullOrWhiteSpace(traderId) || pmc is null)
        {
            return false;
        }

        var traders = ProfileValueReader.GetObject(pmc, "TradersInfo");
        foreach (var entry in ProfileValueReader.EnumerateKeyValuePairs(traders))
        {
            if (!string.Equals(entry.Key, traderId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            loyaltyLevel = ProfileValueReader.TryGetInt(entry.Value, "LoyaltyLevel", "loyaltyLevel", "loyalty_level") ?? 0;
            return true;
        }

        return false;
    }

    private static bool TryGetSkillLevel(object? pmc, string skillId, out int level)
    {
        level = 0;
        if (pmc is null || string.IsNullOrWhiteSpace(skillId))
        {
            return false;
        }

        var common = ProfileValueReader.GetObject(ProfileValueReader.GetObject(pmc, "Skills"), "Common");
        if (common is not IEnumerable enumerable)
        {
            return false;
        }

        foreach (var skill in enumerable)
        {
            var id = ProfileValueReader.GetString(skill, "Id", "Name", "name") ?? string.Empty;
            if (!string.Equals(id, skillId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var progress = ProfileValueReader.TryGetDouble(skill, "Progress") ?? 0d;
            level = SkillProgressMath.LevelFromTotalXp((int)Math.Round(progress, MidpointRounding.AwayFromZero));
            return true;
        }

        return false;
    }

}
