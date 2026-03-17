using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Skills;
using NyxsQuestTracker.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;

namespace NyxsQuestTracker.Server.Hideout;

/// <summary>
/// Builds hideout progress snapshots for the Progress -> Hideout tab.
/// </summary>
[Injectable]
public sealed class ProfileHideoutProgressSnapshotProvider
{
    private readonly ProfileHelper _profileHelper;
    private readonly SelectedProfileStore _selection;
    private readonly HideoutCatalogFileService _db;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SptDisplayNameResolver _display;
    private readonly FirInventoryCounter _fir;
    private readonly SkillDisplayNameResolver _skillDisplayNames;

    public ProfileHideoutProgressSnapshotProvider(
        ProfileHelper profileHelper,
        SelectedProfileStore selection,
        HideoutCatalogFileService db,
        HideoutLocaleResolver hideoutLocale,
        SptDisplayNameResolver display,
        FirInventoryCounter fir,
        SkillDisplayNameResolver skillDisplayNames)
    {
        _profileHelper = profileHelper;
        _selection = selection;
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
        var (_, pmc) = SelectProfile(requestedProfileId);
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
                var areaType = TryGetInt(raw.Payload, "areaType");
                var requiredLevel = TryGetInt(raw.Payload, "requiredLevel");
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
                var tpl = TryGetString(raw.Payload, "templateId") ?? string.Empty;
                var required = TryGetInt(raw.Payload, "count") ?? 0;
                var current = (!string.IsNullOrWhiteSpace(tpl) && firByTpl.TryGetValue(tpl, out var count)) ? count : 0;
                list.Add(new HideoutRequirementDto(
                    Kind: "Item",
                    Display: string.IsNullOrWhiteSpace(tpl) ? "Item" : _display.ItemNameOrTpl(tpl),
                    Required: required,
                    Current: current,
                    IsMet: current >= required,
                    RequiresFoundInRaid: TryGetBool(raw.Payload, "onlyFoundInRaid") ?? true));
                continue;
            }

            if (kind.Equals("TraderLoyalty", StringComparison.OrdinalIgnoreCase))
            {
                var traderId = TryGetString(raw.Payload, "traderId") ?? string.Empty;
                var required = TryGetInt(raw.Payload, "loyaltyLevel") ?? 0;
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
                var skillId = TryGetString(raw.Payload, "skillName") ?? TryGetString(raw.Payload, "target") ?? string.Empty;
                var required = TryGetInt(raw.Payload, "skillLevel") ?? TryGetInt(raw.Payload, "value") ?? 0;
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

    private (string ProfileId, object? Pmc) SelectProfile(string? requestedProfileId)
    {
        var profiles = _profileHelper.GetProfiles()!;
        if (profiles.Count == 0)
        {
            return (string.Empty, null);
        }

        var preferredId = !string.IsNullOrWhiteSpace(requestedProfileId)
            ? requestedProfileId
            : _selection.TryGetSelectedProfileId();

        if (!string.IsNullOrWhiteSpace(preferredId))
        {
            var match = profiles.FirstOrDefault(p => string.Equals(p.Key!.ToString(), preferredId, StringComparison.OrdinalIgnoreCase));
            if (match.Value is not null)
            {
                if (!string.IsNullOrWhiteSpace(requestedProfileId))
                {
                    _selection.SaveSelectedProfileId(match.Key!.ToString());
                }

                return (match.Key!.ToString(), match.Value!.CharacterData?.PmcData);
            }
        }

        var selected = profiles.OrderBy(p => p.Key!.ToString(), StringComparer.OrdinalIgnoreCase).First();
        return (selected.Key!.ToString(), selected.Value!.CharacterData?.PmcData);
    }

    private static IDictionary<int, (int Level, bool IsConstructing)> ExtractAreaStates(object? pmc)
    {
        var map = new Dictionary<int, (int, bool)>();
        var hideout = GetObject(pmc, "Hideout");
        var areas = GetObject(hideout, "Areas");
        if (areas is not IEnumerable enumerable)
        {
            return map;
        }

        foreach (var area in enumerable)
        {
            var type = GetInt(area, "type") ?? GetInt(area, "Type");
            if (type is null)
            {
                continue;
            }

            map[type.Value] = (
                GetInt(area, "level") ?? GetInt(area, "Level") ?? 0,
                GetBool(area, "constructing") ?? GetBool(area, "Constructing") ?? false);
        }

        return map;
    }

    private static object? GetInventoryItems(object? pmc)
        => GetObject(GetObject(pmc, "Inventory"), "Items");

    private static bool TryGetTraderLoyaltyLevel(object? pmc, string traderId, out int loyaltyLevel)
    {
        loyaltyLevel = 0;
        if (string.IsNullOrWhiteSpace(traderId) || pmc is null)
        {
            return false;
        }

        var traders = GetObject(pmc, "TradersInfo");
        if (traders is not IDictionary dict)
        {
            return false;
        }

        foreach (DictionaryEntry entry in dict)
        {
            if (!string.Equals(entry.Key?.ToString(), traderId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            loyaltyLevel = GetInt(entry.Value, "LoyaltyLevel") ?? GetInt(entry.Value, "loyaltyLevel") ?? GetInt(entry.Value, "loyalty_level") ?? 0;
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

        var skills = GetObject(pmc, "Skills");
        var common = GetObject(skills, "Common");
        if (common is not IEnumerable enumerable)
        {
            return false;
        }

        foreach (var skill in enumerable)
        {
            var id = GetString(skill, "Id") ?? GetString(skill, "Name") ?? GetString(skill, "name") ?? string.Empty;
            if (!string.Equals(id, skillId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var progress = GetDouble(skill, "Progress") ?? 0d;
            level = SkillProgressMath.LevelFromTotalXp((int)Math.Round(progress, MidpointRounding.AwayFromZero));
            return true;
        }

        return false;
    }

    private static int? TryGetInt(JsonElement element, string prop)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(prop, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)
            ? number
            : null;
    }

    private static bool? TryGetBool(JsonElement element, string prop)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(prop, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (value.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number != 0;
        }

        return value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var parsed)
            ? parsed
            : null;
    }

    private static string? TryGetString(JsonElement element, string prop)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(prop, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    private static object? GetObject(object? obj, string propName)
        => obj?.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase)?.GetValue(obj);

    private static string? GetString(object? obj, string propName)
        => GetObject(obj, propName)?.ToString();

    private static int? GetInt(object? obj, string propName)
    {
        var value = GetObject(obj, propName);
        if (value is null)
        {
            return null;
        }

        if (value is int i)
        {
            return i;
        }

        return int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    private static bool? GetBool(object? obj, string propName)
    {
        var value = GetObject(obj, propName);
        if (value is null)
        {
            return null;
        }

        if (value is bool b)
        {
            return b;
        }

        return bool.TryParse(value.ToString(), out var parsed) ? parsed : null;
    }

    private static double? GetDouble(object? obj, string propName)
    {
        var value = GetObject(obj, propName);
        if (value is null)
        {
            return null;
        }

        if (value is double d)
        {
            return d;
        }

        if (value is float f)
        {
            return f;
        }

        if (value is int i)
        {
            return i;
        }

        return double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }
}
