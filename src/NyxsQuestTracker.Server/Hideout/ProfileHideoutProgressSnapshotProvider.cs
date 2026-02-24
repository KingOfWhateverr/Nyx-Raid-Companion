using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;

using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;

namespace NyxsQuestTracker.Server.Hideout;

/// <summary>
/// Builds hideout progress snapshots for the selected profile.
/// </summary>
[Injectable]
public sealed class ProfileHideoutProgressSnapshotProvider
{
    private readonly ProfileHelper _profileHelper;
    private readonly NyxsQuestTracker.Server.Status.SelectedProfileStore _selection;
    private readonly HideoutCatalogFileService _db;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SptDisplayNameResolver _display;
    private readonly FirInventoryCounter _fir;

    /// <summary>
    /// Creates a hideout progress snapshot provider.
    /// </summary>
    /// <param name="profileHelper">SPT profile helper.</param>
    /// <param name="selection">Selected profile store.</param>
    /// <param name="db">Hideout catalog loader.</param>
    /// <param name="hideoutLocale">Hideout locale resolver.</param>
    /// <param name="display">Display-name resolver for items.</param>
    /// <param name="fir">FIR inventory counter.</param>
    public ProfileHideoutProgressSnapshotProvider(
        ProfileHelper profileHelper,
        NyxsQuestTracker.Server.Status.SelectedProfileStore selection,
        HideoutCatalogFileService db,
        HideoutLocaleResolver hideoutLocale,
        SptDisplayNameResolver display,
        FirInventoryCounter fir)
    {
        _profileHelper = profileHelper;
        _selection = selection;
        _db = db;
        _hideoutLocale = hideoutLocale;
        _display = display;
        _fir = fir;
    }

    /// <summary>
    /// Builds a hideout progress response for a requested or selected profile.
    /// </summary>
    /// <param name="requestedProfileId">Optional explicit profile id to use.</param>
    public HideoutProgressResponseDto Build(string? requestedProfileId = null)
    {
        var (profileId, pmc) = SelectProfile(requestedProfileId);

        // DB definitions.
        var defs = _db.LoadAreas(out _, out _);

        // Profile state.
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
            var progress01 = maxLevel <= 0 ? 1.0 : Math.Clamp((double)currentLevel / (double)maxLevel, 0.0, 1.0);

            var currentDesc = _hideoutLocale.GetStageDescription(type, currentLevel);

            var upcomingStages = new List<HideoutNextStageDto>();
            for (var stageLevel = currentLevel + 1; stageLevel <= maxLevel; stageLevel++)
            {
                if (!def.Stages.TryGetValue(stageLevel, out var stage))
                {
                    continue;
                }

                var stageDesc = _hideoutLocale.GetStageDescription(type, stageLevel);
                var reqs = EvaluateRequirements(
                    stage.Requirements,
                    areaStateByType,
                    pmc,
                    firByTpl);

                upcomingStages.Add(new HideoutNextStageDto(
                    Level: stageLevel,
                    Description: stageDesc,
                    Requirements: reqs));
            }

            var next = upcomingStages.FirstOrDefault();

            areas.Add(new HideoutAreaProgressDto(
                Type: type,
                Name: name,
                CurrentLevel: currentLevel,
                MaxLevel: maxLevel,
                Progress01: progress01,
                IsConstructing: isConstructing,
                CurrentStageDescription: currentDesc,
                NextStage: next,
                UpcomingStages: upcomingStages));
        }

        return new HideoutProgressResponseDto(areas);
    }

    private (string ProfileId, object? Pmc) SelectProfile(string? requestedProfileId)
    {
        var profiles = _profileHelper.GetProfiles()!;
        if (profiles.Count == 0)
        {
            return ("", null);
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

        var selected = profiles
            .OrderBy(p => p.Key!.ToString(), StringComparer.OrdinalIgnoreCase)
            .First();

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

        foreach (var a in enumerable)
        {
            if (a is null)
            {
                continue;
            }

            var type = GetInt(a, "type") ?? GetInt(a, "Type");
            var level = GetInt(a, "level") ?? GetInt(a, "Level") ?? 0;
            var constructing = GetBool(a, "constructing") ?? GetBool(a, "Constructing") ?? false;

            if (type is null)
            {
                continue;
            }

            map[type.Value] = (level, constructing);
        }

        return map;
    }

    private static object? GetInventoryItems(object? pmc)
    {
        var inv = GetObject(pmc, "Inventory");
        return GetObject(inv, "Items");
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
                    list.Add(new HideoutRequirementDto("Area", "Area", null, null, false, false));
                    continue;
                }

                var current = areaStateByType.TryGetValue(areaType.Value, out var st) ? st.Level : 0;
                var isMet = current >= requiredLevel.Value;
                var display = $"{_hideoutLocale.GetAreaName(areaType.Value)}: Level {requiredLevel.Value}";
                list.Add(new HideoutRequirementDto("Area", display, requiredLevel.Value, current, isMet, false));
                continue;
            }

            if (kind.Equals("Item", StringComparison.OrdinalIgnoreCase))
            {
                var tpl = TryGetString(raw.Payload, "templateId") ?? string.Empty;
                var required = TryGetInt(raw.Payload, "count") ?? 0;

                var current = (!string.IsNullOrWhiteSpace(tpl) && firByTpl.TryGetValue(tpl, out var c)) ? c : 0;
                var isMet = current >= required;

                var name = string.IsNullOrWhiteSpace(tpl) ? "Item" : _display.ItemShortNameOrTpl(tpl);
                var requiresFoundInRaid = TryGetBool(raw.Payload, "onlyFoundInRaid") ?? true;
                var display = $"{name}: {required}";
                list.Add(new HideoutRequirementDto("Item", display, required, current, isMet, requiresFoundInRaid));
                continue;
            }

            if (kind.Equals("TraderLoyalty", StringComparison.OrdinalIgnoreCase))
            {
                var traderId = TryGetString(raw.Payload, "traderId") ?? string.Empty;
                var required = TryGetInt(raw.Payload, "loyaltyLevel") ?? 0;
                var current = TryGetTraderLoyaltyLevel(pmc, traderId, out var lvl) ? lvl : 0;
                var isMet = current >= required;
                var display = $"Trader loyalty: {required}";
                list.Add(new HideoutRequirementDto("TraderLoyalty", display, required, current, isMet, false));
                continue;
            }

            if (kind.Equals("Skill", StringComparison.OrdinalIgnoreCase))
            {
                var skillName = TryGetString(raw.Payload, "skillName") ?? string.Empty;
                var required = TryGetInt(raw.Payload, "skillLevel") ?? 0;
                var current = TryGetSkillLevel(pmc, skillName, out var sl) ? sl : 0;
                var isMet = current >= required;
                var display = $"Skill {skillName}: Level {required}";
                list.Add(new HideoutRequirementDto("Skill", display, required, current, isMet, false));
                continue;
            }

            // Unknown requirement type: keep visible but mark unmet.
            list.Add(new HideoutRequirementDto(kind, kind, null, null, false, false));
        }

        return list;
    }

    private static bool TryGetTraderLoyaltyLevel(object? pmc, string traderId, out int loyaltyLevel)
    {
        loyaltyLevel = 0;
        if (string.IsNullOrWhiteSpace(traderId) || pmc is null)
        {
            return false;
        }

        var traders = GetObject(pmc, "TradersInfo");
        if (traders is null)
        {
            return false;
        }

        if (traders is IDictionary dict)
        {
            foreach (DictionaryEntry e in dict)
            {
                var k = e.Key?.ToString();
                if (!string.Equals(k, traderId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var v = e.Value;
                var lvl = GetInt(v, "LoyaltyLevel") ?? GetInt(v, "loyaltyLevel") ?? GetInt(v, "loyalty_level");
                if (lvl is null)
                {
                    return true;
                }

                loyaltyLevel = lvl.Value;
                return true;
            }

            return false;
        }

        return false;
    }

    private static bool TryGetSkillLevel(object? pmc, string skillName, out int level)
    {
        level = 0;
        if (pmc is null || string.IsNullOrWhiteSpace(skillName))
        {
            return false;
        }

        var skills = GetObject(pmc, "Skills");
        if (skills is null)
        {
            return false;
        }

        var common = GetObject(skills, "Common");
        if (common is not IEnumerable enumerable)
        {
            return false;
        }

        foreach (var s in enumerable)
        {
            if (s is null)
            {
                continue;
            }

            var name = GetString(s, "Id") ?? GetString(s, "Name") ?? GetString(s, "name") ?? string.Empty;
            if (!string.Equals(name, skillName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var l = GetInt(s, "Level") ?? GetInt(s, "level") ?? 0;
            level = l;
            return true;
        }

        return false;
    }

    private static int? TryGetInt(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!el.TryGetProperty(prop, out var v))
        {
            return null;
        }

        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i))
        {
            return i;
        }

        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out i))
        {
            return i;
        }

        return null;
    }

    private static bool? TryGetBool(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!el.TryGetProperty(prop, out var v))
        {
            return null;
        }

        if (v.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (v.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i))
        {
            return i != 0;
        }

        if (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private static string? TryGetString(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!el.TryGetProperty(prop, out var v))
        {
            return null;
        }

        return v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString();
    }

    private static object? GetObject(object? obj, string propName)
    {
        if (obj is null)
        {
            return null;
        }

        var t = obj.GetType();
        var p = t.GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        return p?.GetValue(obj);
    }

    private static string? GetString(object? obj, string propName)
    {
        if (obj is null)
        {
            return null;
        }

        var t = obj.GetType();
        var p = t.GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        var v = p?.GetValue(obj);
        return v?.ToString();
    }

    private static int? GetInt(object? obj, string propName)
    {
        if (obj is null)
        {
            return null;
        }

        var t = obj.GetType();
        var p = t.GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        var v = p?.GetValue(obj);
        if (v is null)
        {
            return null;
        }

        if (v is int i)
        {
            return i;
        }

        if (int.TryParse(v.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private static bool? GetBool(object? obj, string propName)
    {
        if (obj is null)
        {
            return null;
        }

        var t = obj.GetType();
        var p = t.GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        var v = p?.GetValue(obj);
        if (v is null)
        {
            return null;
        }

        if (v is bool b)
        {
            return b;
        }

        if (bool.TryParse(v.ToString(), out var parsed))
        {
            return parsed;
        }

        return null;
    }
}
