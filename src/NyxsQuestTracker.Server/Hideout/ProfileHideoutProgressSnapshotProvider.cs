using System;
using System.Collections;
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

namespace NyxsQuestTracker.Server.Hideout;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileHideoutProgressSnapshotProvider
{
    private const string ApiVersion = "1";
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly HideoutCatalogFileService _db;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SptDisplayNameResolver _display;
    private readonly FirInventoryCounter _fir;
    private readonly SkillDisplayNameResolver _skillDisplayNames;
    private readonly QuestBoardSnapshotCache _snapshotCache;

    public ProfileHideoutProgressSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        HideoutCatalogFileService db,
        HideoutLocaleResolver hideoutLocale,
        SptDisplayNameResolver display,
        FirInventoryCounter fir,
        SkillDisplayNameResolver skillDisplayNames,
        QuestBoardSnapshotCache snapshotCache)
    {
        _profileResolver = profileResolver;
        _db = db;
        _hideoutLocale = hideoutLocale;
        _display = display;
        _fir = fir;
        _skillDisplayNames = skillDisplayNames;
        _snapshotCache = snapshotCache;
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
        var firByTpl = _fir.CountFirStacksByTpl(GetInventoryItems(pmc));
        var (traderLoyaltyById, traderStandingById) = ExtractTraderProgress(pmc);
        var skillXpById = ExtractSkillXp(pmc);
        var version = ComputeHideoutVersion(
            profile,
            catalogVersion,
            areaStateByType,
            firByTpl,
            traderLoyaltyById,
            traderStandingById,
            skillXpById,
            localeCode);

        var versionResponse = new HideoutProgressVersionResponseDto(
            ApiVersion: ApiVersion,
            HideoutVersion: version,
            GeneratedAtUtc: DateTimeOffset.UtcNow.UtcDateTime.ToString("O"),
            Profile: profile);

        return new PreparedHideoutProgressSnapshot(
            definitions,
            areaStateByType,
            firByTpl,
            traderLoyaltyById,
            skillXpById,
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
                        firByTpl)));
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

        return new HideoutProgressResponseDto(
            ApiVersion: prepared.Version.ApiVersion,
            HideoutVersion: prepared.Version.HideoutVersion,
            GeneratedAtUtc: prepared.Version.GeneratedAtUtc,
            Profile: prepared.Version.Profile,
            Areas: areas);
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
        => ComputeHideoutVersion(
            profile,
            ComputeCatalogVersion(definitions),
            areaStateByType,
            firByTpl,
            traderLoyaltyById,
            traderStandingById,
            skillXpById,
            localeCode);

    private static string ComputeHideoutVersion(
        QuestStatusProfileDto profile,
        string catalogVersion,
        IReadOnlyDictionary<int, (int Level, bool IsConstructing)> areaStateByType,
        IReadOnlyDictionary<string, int> firByTpl,
        IReadOnlyDictionary<string, int> traderLoyaltyById,
        IReadOnlyDictionary<string, double> traderStandingById,
        IReadOnlyDictionary<string, int> skillXpById,
        string? localeCode = null)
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

        foreach (var area in areaStateByType.OrderBy(x => x.Key))
        {
            Add("A|");
            Add(area.Key.ToString(CultureInfo.InvariantCulture));
            Add("|");
            Add(area.Value.Level.ToString(CultureInfo.InvariantCulture));
            Add("|");
            Add(area.Value.IsConstructing ? "1" : "0");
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
                canonical.Append(stage.Key.ToString(CultureInfo.InvariantCulture)).Append(':');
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
        IReadOnlyDictionary<int, (int Level, bool IsConstructing)> areaStateByType,
        IReadOnlyDictionary<string, int> traderLoyaltyById,
        IReadOnlyDictionary<string, int> skillXpById,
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
                    Display: string.IsNullOrWhiteSpace(tpl) ? ServerPhraseCatalog.Get(activeLocale, "hideout.item_fallback") : _display.ItemNameOrTpl(tpl),
                    Required: required,
                    Current: current,
                    IsMet: current >= required,
                    RequiresFoundInRaid: ProfileValueReader.GetBool(
                        raw.Payload,
                        "isSpawnedInSession",
                        "onlyFoundInRaid") ?? true,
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

    private static IReadOnlyDictionary<int, (int Level, bool IsConstructing)> ExtractAreaStates(object? pmc)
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
            IReadOnlyDictionary<int, (int Level, bool IsConstructing)> areaStateByType,
            IReadOnlyDictionary<string, int> firByTpl,
            IReadOnlyDictionary<string, int> traderLoyaltyById,
            IReadOnlyDictionary<string, int> skillXpById,
            HideoutProgressVersionResponseDto version)
        {
            Definitions = definitions;
            AreaStateByType = areaStateByType;
            FirByTpl = firByTpl;
            TraderLoyaltyById = traderLoyaltyById;
            SkillXpById = skillXpById;
            Version = version;
        }

        internal IReadOnlyList<HideoutAreaDefinition> Definitions { get; }

        internal IReadOnlyDictionary<int, (int Level, bool IsConstructing)> AreaStateByType { get; }

        internal IReadOnlyDictionary<string, int> FirByTpl { get; }

        internal IReadOnlyDictionary<string, int> TraderLoyaltyById { get; }

        internal IReadOnlyDictionary<string, int> SkillXpById { get; }

        internal HideoutProgressVersionResponseDto Version { get; }
    }

}
