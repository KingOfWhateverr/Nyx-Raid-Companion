using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Localization;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxRaidCompanion.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class TaskIndexRewardExtractor
{
    private enum RewardExtractionMode
    {
        Success,
        StartedItems,
        StartedUnlocks,
        Fail,
    }

    private readonly SptDisplayNameResolver _displayNameResolver;
    private readonly MapLocaleResolver? _mapLocale;
    private readonly TraderLocaleResolver _traderLocale;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SkillDisplayNameResolver _skillDisplayNames;
    private readonly ServerPhraseCatalog? _phraseCatalog;
    private readonly TraderTaskAssortUnlockIndex? _assortUnlocks;

    public TaskIndexRewardExtractor(
        SptDisplayNameResolver displayNameResolver,
        TraderLocaleResolver traderLocale,
        HideoutLocaleResolver hideoutLocale,
        SkillDisplayNameResolver skillDisplayNames,
        ServerPhraseCatalog? phraseCatalog = null,
        TraderTaskAssortUnlockIndex? assortUnlocks = null,
        MapLocaleResolver? mapLocale = null)
    {
        _displayNameResolver = displayNameResolver;
        _mapLocale = mapLocale;
        _traderLocale = traderLocale;
        _hideoutLocale = hideoutLocale;
        _skillDisplayNames = skillDisplayNames;
        _phraseCatalog = phraseCatalog;
        _assortUnlocks = assortUnlocks;
    }

    private string ActiveLocaleCode
        => _phraseCatalog?.ActiveLocaleCode
            ?? _displayNameResolver?.ActiveLocaleCode
            ?? ServerPhraseCatalog.FallbackLocaleCode;

    private string GetPhrase(string key)
        => ServerPhraseCatalog.Get(ActiveLocaleCode, key);

    private string FormatPhrase(string key, params object?[] args)
        => ServerPhraseCatalog.Format(ActiveLocaleCode, key, args);

    public IReadOnlyList<TaskRewardDto> MergeRewards(params IReadOnlyList<TaskRewardDto>?[] rewardSets)
    {
        if (rewardSets is null || rewardSets.Length == 0)
        {
            return Array.Empty<TaskRewardDto>();
        }

        var totalCount = 0;
        foreach (var rewardSet in rewardSets)
        {
            totalCount += rewardSet?.Count ?? 0;
        }

        if (totalCount == 0)
        {
            return Array.Empty<TaskRewardDto>();
        }

        var merged = new List<TaskRewardDto>(totalCount);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unlockIndexByBaseKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        void Add(TaskRewardDto r)
        {
            var labelForKey = NormalizeUnlockLabelForDedupe(r.Type, r.Label);
            var amountKey = r.Amount.HasValue ? r.Amount.Value.ToString(CultureInfo.InvariantCulture) : "null";
            var labelKey = $"{r.Type}|{labelForKey}|{amountKey}|{r.FindInRaid}|{r.TargetTaskId}";
            var baseKey = $"{labelKey}|{r.Stage ?? "success"}";
            if (r.Type.Equals("TraderStandingReset", StringComparison.OrdinalIgnoreCase))
            {
                baseKey += $"|{r.TargetTraderId}|{r.StandingValue?.ToString("R", CultureInfo.InvariantCulture)}";
            }
            var key = $"{baseKey}|{r.SourceItemTpl}";

            if (string.Equals(r.Type, "AssortmentUnlock", StringComparison.OrdinalIgnoreCase)
                || string.Equals(r.Type, "ProductionScheme", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(r.SourceItemTpl))
                {
                    // Legacy derived labels may carry neither a stage nor a source item.
                    if (unlockIndexByBaseKey.ContainsKey(baseKey)
                        || (r.Stage is null && (unlockIndexByBaseKey.ContainsKey($"{labelKey}|started")
                            || unlockIndexByBaseKey.ContainsKey($"{labelKey}|fail"))))
                    {
                        return;
                    }
                }
                else
                {
                    if (unlockIndexByBaseKey.TryGetValue(baseKey, out var existingIdx))
                    {
                        var existing = merged[existingIdx];
                        if (string.IsNullOrWhiteSpace(existing.SourceItemTpl))
                        {
                            merged[existingIdx] = existing with { SourceItemTpl = r.SourceItemTpl };
                            seen.Add(key);
                            return;
                        }
                    }

                    if (r.Stage is null)
                    {
                        if (seen.Contains($"{labelKey}|started|{r.SourceItemTpl}")
                            || seen.Contains($"{labelKey}|fail|{r.SourceItemTpl}"))
                        {
                            return;
                        }

                        foreach (var stagedBaseKey in new[] { $"{labelKey}|started", $"{labelKey}|fail" })
                        {
                            if (unlockIndexByBaseKey.TryGetValue(stagedBaseKey, out var stagedIdx))
                            {
                                var existingStaged = merged[stagedIdx];
                                if (string.IsNullOrWhiteSpace(existingStaged.SourceItemTpl))
                                {
                                    merged[stagedIdx] = existingStaged with { SourceItemTpl = r.SourceItemTpl };
                                    seen.Add($"{stagedBaseKey}|{r.SourceItemTpl}");
                                    return;
                                }

                                if (string.Equals(existingStaged.SourceItemTpl.Trim(), r.SourceItemTpl.Trim(), StringComparison.OrdinalIgnoreCase))
                                {
                                    return;
                                }
                            }
                        }
                    }
                }
            }

            if (seen.Add(key))
            {
                unlockIndexByBaseKey.TryAdd(baseKey, merged.Count);
                merged.Add(r);
            }
        }

        foreach (var rewardSet in rewardSets)
        {
            if (rewardSet is null)
            {
                continue;
            }

            for (var i = 0; i < rewardSet.Count; i++)
            {
                Add(rewardSet[i]);
            }
        }

        return merged;
    }

    public IReadOnlyList<TaskRewardDto> ExtractTaskSuccessRewards(JsonElement taskJson, string? traderId, string? profileEdition = null)
        => ExtractTaskSuccessRewards(taskJson, traderId, profileEdition, rejectedProductionTpls: null);

    internal IReadOnlyList<TaskRewardDto> ExtractTaskSuccessRewards(
        JsonElement taskJson,
        string? traderId,
        string? profileEdition,
        ISet<string>? rejectedProductionTpls)
        => ExtractRewards(taskJson, rewardBucketName: "Success", traderId, RewardExtractionMode.Success, includeNotificationPopupSummaries: true, profileEdition, rejectedProductionTpls);

    public IReadOnlyList<TaskRewardDto> ExtractTaskStartedItemRewards(JsonElement taskJson, string? profileEdition = null)
        => ExtractRewards(taskJson, rewardBucketName: "Started", traderId: null, RewardExtractionMode.StartedItems, includeNotificationPopupSummaries: false, profileEdition, rejectedProductionTpls: null);

    public IReadOnlyList<TaskRewardDto> ExtractTaskStartedUnlockRewards(JsonElement taskJson, string? traderId, string? profileEdition = null)
        => ExtractTaskStartedUnlockRewards(taskJson, traderId, profileEdition, rejectedProductionTpls: null);

    internal IReadOnlyList<TaskRewardDto> ExtractTaskStartedUnlockRewards(
        JsonElement taskJson,
        string? traderId,
        string? profileEdition,
        ISet<string>? rejectedProductionTpls)
    {
        var extracted = ExtractRewards(
            taskJson,
            rewardBucketName: "Started",
            traderId: traderId,
            RewardExtractionMode.StartedUnlocks,
            includeNotificationPopupSummaries: false,
            profileEdition: profileEdition,
            rejectedProductionTpls: rejectedProductionTpls);

        if (extracted.Count == 0)
        {
            return extracted;
        }

        var staged = new TaskRewardDto[extracted.Count];
        for (var i = 0; i < extracted.Count; i++)
        {
            staged[i] = extracted[i] with { Stage = "Started" };
        }

        return staged;
    }

    public IReadOnlyList<TaskRewardDto> ExtractTaskFailRewards(JsonElement taskJson, string? traderId, string? profileEdition = null)
        => ExtractRewards(taskJson, rewardBucketName: "Fail", traderId, RewardExtractionMode.Fail, includeNotificationPopupSummaries: false, profileEdition, rejectedProductionTpls: null);

    public IReadOnlyList<TaskRewardDto> ExtractRewardArray(JsonElement rewardArr, string? traderId = null, string? profileEdition = null)
        => ExtractRewardsFromArray(rewardArr, traderId, RewardExtractionMode.Success, includeNotificationPopupSummaries: true, profileEdition, rejectedProductionTpls: null);

    public JsonElement SerializeTask(SptQuest task, Func<object, JsonElement> serializer)
        => serializer(task);

    internal static string ResolvePocketsLabel(string? target, Func<string, string?> resolveItemName, string? localeCode = null)
    {
        var fallback = ServerPhraseCatalog.Get(localeCode, "reward.pockets_fallback");
        if (string.IsNullOrWhiteSpace(target))
        {
            return fallback;
        }

        var trimmed = target.Trim();
        var resolved = resolveItemName(trimmed);
        return string.IsNullOrWhiteSpace(resolved)
            || string.Equals(resolved.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(resolved.Trim(), "Pockets", StringComparison.OrdinalIgnoreCase)
            ? fallback
            : resolved.Trim();
    }

    private static string? NormalizeUnlockLabelForDedupe(string? rewardType, string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return label;
        }

        if ((string.Equals(rewardType, "AssortmentUnlock", StringComparison.OrdinalIgnoreCase)
             || string.Equals(rewardType, "ProductionScheme", StringComparison.OrdinalIgnoreCase))
            && label.EndsWith(" (On Accept)", StringComparison.OrdinalIgnoreCase))
        {
            return label[..^" (On Accept)".Length];
        }

        return label;
    }

    private IReadOnlyList<TaskRewardDto> ExtractRewards(
        JsonElement taskJson,
        string rewardBucketName,
        string? traderId,
        RewardExtractionMode mode,
        bool includeNotificationPopupSummaries,
        string? profileEdition,
        ISet<string>? rejectedProductionTpls)
    {
        if (!TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(taskJson, "rewards", out var rewardsObj)
            || rewardsObj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<TaskRewardDto>();
        }

        if (!TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(rewardsObj, rewardBucketName, out var rewardArr)
            || rewardArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<TaskRewardDto>();
        }

        return ExtractRewardsFromArray(rewardArr, traderId, mode, includeNotificationPopupSummaries, profileEdition, rejectedProductionTpls);
    }

    private IReadOnlyList<TaskRewardDto> ExtractRewardsFromArray(
        JsonElement rewardArr,
        string? traderId,
        RewardExtractionMode mode,
        bool includeNotificationPopupSummaries,
        string? profileEdition,
        ISet<string>? rejectedProductionTpls)
    {
        if (rewardArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<TaskRewardDto>();
        }

        var popupSummaries = includeNotificationPopupSummaries
            ? ExtractNotificationPopupSummaries(rewardArr, profileEdition)
            : Array.Empty<string>();

        var results = new List<TaskRewardDto>(Math.Max(4, rewardArr.GetArrayLength()));
        var itemIndexByKey = new Dictionary<(string Tpl, bool FoundInRaid), int>();
        foreach (var reward in rewardArr.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var rewardType = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "type") ?? string.Empty;
            if (!IsRewardAllowedForEdition(reward, profileEdition))
            {
                if (rejectedProductionTpls is not null
                    && rewardType.Equals("ProductionScheme", StringComparison.OrdinalIgnoreCase))
                {
                    var (rejectedTpl, _) = TryResolveFirstRootItem(reward);
                    if (!string.IsNullOrWhiteSpace(rejectedTpl))
                    {
                        rejectedProductionTpls.Add(rejectedTpl);
                    }
                }

                continue;
            }

            if (string.IsNullOrWhiteSpace(rewardType))
            {
                rewardType = "Unknown";
            }

            AppendReward(results, reward, rewardType, traderId, mode, popupSummaries, itemIndexByKey);
        }

        return results;
    }

    private static bool IsRewardAllowedForEdition(JsonElement reward, string? profileEdition)
    {
        if (string.IsNullOrWhiteSpace(profileEdition))
        {
            return true;
        }

        var normalizedEdition = NormalizeEditionToken(profileEdition);
        if (string.IsNullOrEmpty(normalizedEdition))
        {
            return true;
        }

        var unavailable = ReadEditionTokens(reward, "unavailableInGameEditions");
        if (unavailable.Count > 0 && ContainsEditionToken(unavailable, normalizedEdition))
        {
            return false;
        }

        var available = ReadEditionTokens(reward, "availableInGameEditions");
        if (available.Count > 0 && !ContainsEditionToken(available, normalizedEdition))
        {
            return false;
        }

        var gameVersions = ReadEditionTokens(reward, "gameVersion");
        if (gameVersions.Count > 0 && !ContainsEditionToken(gameVersions, normalizedEdition))
        {
            return false;
        }

        return true;
    }

    private static List<string> ReadEditionTokens(JsonElement reward, string propertyName)
    {
        var tokens = new List<string>();
        if (!TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, propertyName, out var prop))
        {
            return tokens;
        }

        if (prop.ValueKind == JsonValueKind.String)
        {
            var raw = prop.GetString();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var normalized = NormalizeEditionToken(part);
                    if (!string.IsNullOrEmpty(normalized))
                    {
                        tokens.Add(normalized);
                    }
                }
            }
        }
        else if (prop.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in prop.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var normalized = NormalizeEditionToken(el.GetString());
                if (!string.IsNullOrEmpty(normalized))
                {
                    tokens.Add(normalized);
                }
            }
        }

        return tokens;
    }

    private static bool ContainsEditionToken(List<string> tokens, string normalizedEdition)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (string.Equals(tokens[i], normalizedEdition, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeEditionToken(string? raw)
        => EditionTokenNormalizer.Normalize(raw);

    private void AppendReward(
        List<TaskRewardDto> results,
        JsonElement reward,
        string rewardType,
        string? defaultTraderId,
        RewardExtractionMode mode,
        IReadOnlyList<string> popupSummaries,
        Dictionary<(string Tpl, bool FoundInRaid), int> itemIndexByKey)
    {
        if (rewardType.Equals("Stub", StringComparison.OrdinalIgnoreCase)
            || rewardType.Equals("GlobalVariable", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (mode == RewardExtractionMode.StartedItems)
        {
            if (rewardType.Equals("Item", StringComparison.OrdinalIgnoreCase))
            {
                AddItemRewards(results, reward, itemIndexByKey);
            }

            return;
        }

        if (rewardType.Equals("LocationUnlock", StringComparison.OrdinalIgnoreCase))
        {
            results.Add(LocationUnlock(TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")));
            return;
        }

        if (rewardType.Equals("TraderDialogueUnlock", StringComparison.OrdinalIgnoreCase))
        {
            var id = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
                ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId") ?? defaultTraderId;
            var name = ResolveTraderUnlockName(id);
            results.Add(new TaskRewardDto("TraderDialogueUnlock",
                string.IsNullOrWhiteSpace(name) ? "Trader dialogue" : $"Dialogue with {name}", null, targetTraderId: id));
            return;
        }

        if (mode == RewardExtractionMode.StartedUnlocks)
        {
            if (rewardType.Equals("AssortmentUnlock", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(BuildAssortmentUnlockReward(reward, defaultTraderId));
            }
            else if (rewardType.Equals("ProductionScheme", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(BuildProductionSchemeReward(reward));
            }
            else if (rewardType.Equals("Quest", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(BuildTaskUnlockReward(reward));
            }
            else if (rewardType.Equals("CustomizationOffer", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(BuildCustomizationReward(reward, isOffer: true));
            }

            return;
        }

        var type = rewardType.ToLowerInvariant();
        if (mode == RewardExtractionMode.Fail && type is not ("experience" or "traderstanding" or "item"
            or "traderstandingreset" or "quest" or "stashrows" or "customizationoffer"))
        {
            results.Add(BuildFallbackReward(reward));
            return;
        }

        switch (type)
        {
            case "experience":
                results.Add(BuildExperienceReward(reward));
                break;
            case "traderstanding":
                results.Add(BuildTraderStandingReward(reward, defaultTraderId));
                break;
            case "skill":
                results.Add(BuildSkillReward(reward));
                break;
            case "item":
                AddItemRewards(results, reward, itemIndexByKey);
                break;
            case "productionscheme":
                results.Add(BuildProductionSchemeReward(reward));
                break;
            case "assortmentunlock":
                results.Add(BuildAssortmentUnlockReward(reward, defaultTraderId) with { Stage = "success" });
                break;
            case "traderunlock":
                results.Add(BuildTraderUnlockReward(reward, defaultTraderId));
                break;
            case "customizationoffer":
                results.Add(BuildCustomizationReward(reward, isOffer: true));
                break;
            case "stashrows":
                results.Add(new TaskRewardDto("StashRows", "Stash rows", TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value")));
                break;
            case "traderstandingreset":
                results.Add(BuildTraderStandingResetReward(reward, defaultTraderId));
                break;
            case "quest":
                results.Add(BuildTaskUnlockReward(reward));
                break;
            case "customizationdirect":
            case "customizationunlock":
            case "customization":
                results.Add(BuildCustomizationReward(reward));
                break;
            case "achievement":
                results.Add(BuildAchievementReward(reward));
                break;
            case "traderstandingrestore":
                results.Add(BuildTraderStandingRestoreReward(reward, defaultTraderId));
                break;
            case "webpromocode":
                results.Add(BuildWebPromoCodeReward(popupSummaries));
                break;
            case "notificationpopup":
                break;
            case "pockets":
                results.Add(BuildPocketsReward(reward));
                break;
            default:
                results.Add(BuildFallbackReward(reward));
                break;
        }
    }

    private TaskRewardDto BuildExperienceReward(JsonElement reward)
    {
        var amount = TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value")
            ?? TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "Value");
        return new TaskRewardDto("Experience", GetPhrase("reward.experience"), amount);
    }

    private TaskRewardDto BuildTraderStandingReward(JsonElement reward, string? defaultTraderId)
    {
        var targetTraderId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target") ?? defaultTraderId;
        var traderNickname = TryGetTraderNickname(targetTraderId);
        var value = TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(reward, "value");
        var label = traderNickname is null
            ? GetPhrase("reward.trader_rep_fallback")
            : FormatPhrase("reward.trader_rep_named", traderNickname);
        if (value.HasValue)
        {
            label = $"{label} {FormatTraderStandingValue(value.Value)}";
        }

        return new TaskRewardDto(
            "TraderStanding",
            label,
            null,
            targetTraderId: string.IsNullOrWhiteSpace(targetTraderId) ? null : targetTraderId.Trim(),
            standingDelta: value);
    }

    private TaskRewardDto BuildTraderStandingRestoreReward(JsonElement reward, string? defaultTraderId)
    {
        var targetTraderId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
            ?? defaultTraderId
            ?? string.Empty;
        var traderName = ResolveTraderDisplayName(targetTraderId);
        var rawValue = TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(reward, "value");
        var restoreValue = rawValue ?? 0d;
        var valueText = FormatNumericValue(restoreValue);
        var label = FormatPhrase("reward.trader_standing_restore", traderName, valueText);
        return new TaskRewardDto(
            "TraderStandingRestore",
            label,
            null,
            targetTraderId: string.IsNullOrWhiteSpace(targetTraderId) ? null : targetTraderId.Trim(),
            standingDelta: rawValue);
    }

    private TaskRewardDto BuildSkillReward(JsonElement reward)
    {
        var skillId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "skillName");
        var amount = TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value")
            ?? TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "Value");
        return new TaskRewardDto("Skill", SkillRewardLabel(skillId), amount);
    }

    internal string SkillRewardLabel(string? skillId)
    {
        var skillName = _skillDisplayNames.Resolve(skillId);
        return string.IsNullOrWhiteSpace(skillName)
            ? GetPhrase("reward.skill_exp_fallback")
            : FormatPhrase("reward.skill_exp_named", skillName);
    }

    private void AddItemRewards(
        List<TaskRewardDto> results,
        JsonElement reward,
        Dictionary<(string Tpl, bool FoundInRaid), int> itemIndexByKey)
    {
        if (!TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, "items", out var itemsArr)
            || itemsArr.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var rootItems = new List<(JsonElement Item, string Tpl)>();
        foreach (var item in TaskIndexJsonElementReader.EnumerateRootRewardItems(itemsArr))
        {
            var tpl = TaskIndexJsonElementReader.TryGetStringIgnoreCase(item, "_tpl")
                ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(item, "tpl")
                ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(tpl))
            {
                rootItems.Add((item, tpl));
            }
        }

        if (rootItems.Count == 0)
        {
            return;
        }

        var rewardCount = Math.Max(1, TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value") ?? 1);
        var rewardFoundInRaid = ReadRewardBool(reward, "findInRaid");
        var isMultiRoot = rootItems.Count > 1;

        for (var i = 0; i < rootItems.Count; i++)
        {
            var (item, tpl) = rootItems[i];
            var stack = TaskIndexJsonElementReader.TryGetStackObjectsCount(item);
            var count = isMultiRoot
                ? (stack is > 0 ? stack.Value : 1)
                : (stack is > 1 ? stack.Value : Math.Max(stack ?? 1, rewardCount));
            var foundInRaid = rewardFoundInRaid ?? (TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(item, "upd", out var upd)
                && ReadRewardBool(upd, "SpawnedInSession") == true);
            var normalizedTpl = tpl.Trim().ToLowerInvariant();
            var key = (normalizedTpl, foundInRaid);

            if (itemIndexByKey.TryGetValue(key, out var existingIdx))
            {
                var existing = results[existingIdx];
                var nextCount = (int)Math.Min((long)(existing.Amount ?? 0) + count, int.MaxValue);
                results[existingIdx] = existing with { Amount = nextCount };
            }
            else
            {
                itemIndexByKey[key] = results.Count;
                results.Add(new TaskRewardDto("Item", _displayNameResolver.ItemNameOrTpl(tpl), count, normalizedTpl)
                {
                    FindInRaid = foundInRaid,
                });
            }
        }
    }

    private static bool? ReadRewardBool(JsonElement node, string property)
        => TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(node, property, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null,
            }
            : null;

    private TaskRewardDto BuildProductionSchemeReward(JsonElement reward)
    {
        var (productTpl, productName) = TryResolveFirstRootItem(reward);
        var areaType = TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "traderId")
            ?? TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "areaType")
            ?? TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "targetAreaType");
        var areaName = areaType.HasValue ? _hideoutLocale.GetAreaName(areaType.Value) : null;
        var areaLevel = TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "loyaltyLevel")
            ?? TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "requiredLevel")
            ?? TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "level");

        string label;
        if (!string.IsNullOrWhiteSpace(productName) && !string.IsNullOrWhiteSpace(areaName) && areaLevel.HasValue)
        {
            label = FormatPhrase("reward.production_unlock_full", productName, areaName, areaLevel.Value);
        }
        else if (!string.IsNullOrWhiteSpace(productName) && !string.IsNullOrWhiteSpace(areaName))
        {
            label = FormatPhrase("reward.production_unlock_area", productName, areaName);
        }
        else if (!string.IsNullOrWhiteSpace(productName))
        {
            label = FormatPhrase("reward.production_unlock_item", productName);
        }
        else
        {
            label = GetPhrase("reward.production_unlock_fallback");
        }

        return new TaskRewardDto("ProductionScheme", label, null, sourceItemTpl: productTpl);
    }

    private TaskRewardDto BuildAssortmentUnlockReward(JsonElement reward, string? defaultTraderId)
    {
        var (itemTpl, itemName) = TryResolveFirstRootItem(reward);
        var unlockTraderId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "targetTraderId")
            ?? defaultTraderId;
        var traderNickname = TryGetTraderNickname(unlockTraderId);
        var loyaltyLevel = TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "loyaltyLevel")
            ?? TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "loyalty")
            ?? TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "level");

        string label;
        if (!string.IsNullOrWhiteSpace(itemName) && !string.IsNullOrWhiteSpace(traderNickname) && loyaltyLevel.HasValue)
        {
            label = FormatPhrase("reward.assortment_unlock_full", itemName, traderNickname, loyaltyLevel.Value);
        }
        else if (!string.IsNullOrWhiteSpace(itemName))
        {
            label = FormatPhrase("reward.assortment_unlock_item", itemName);
        }
        else
        {
            label = GetPhrase("reward.assortment_unlock_fallback");
        }

        return new TaskRewardDto("AssortmentUnlock", label, null, sourceItemTpl: itemTpl);
    }

    internal TaskRewardDto LocationUnlock(string? target)
    {
        var name = _mapLocale?.GetDisplayName(target)
            ?? (EnglishFallbacks.TryGetMapName(target, out var english) ? english : target);
        return new TaskRewardDto("LocationUnlock", string.IsNullOrWhiteSpace(name) ? "New location" : $"Access to {name}", null);
    }

    private TaskRewardDto BuildTraderUnlockReward(JsonElement reward, string? defaultTraderId)
    {
        var unlockTraderId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
            ?? defaultTraderId;
        var traderName = ResolveTraderUnlockName(unlockTraderId);
        var label = string.IsNullOrWhiteSpace(traderName)
            ? GetPhrase("reward.trader_unlock_fallback")
            : FormatPhrase("reward.trader_unlock_named", traderName);
        var normalizedTraderId = string.IsNullOrWhiteSpace(unlockTraderId) ? null : unlockTraderId.Trim();
        return new TaskRewardDto("TraderUnlock", label, null, targetTraderId: normalizedTraderId);
    }

    private TaskRewardDto BuildTraderStandingResetReward(JsonElement reward, string? defaultTraderId)
    {
        var traderId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
            ?? defaultTraderId;
        var standing = TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(reward, "value");
        var traderLabel = ResolveTraderDisplayName(traderId);
        var label = standing.HasValue
            ? ServerPhraseCatalog.Format(ActiveLocaleCode, "reward.traderStandingReset", traderLabel, FormatNumericValue(standing.Value))
            : ServerPhraseCatalog.Format(ActiveLocaleCode, "reward.traderStandingReset", traderLabel, FormatNumericValue(0d));
        return new TaskRewardDto("TraderStandingReset", label, null, targetTraderId: traderId)
        {
            StandingValue = standing,
        };
    }

    private TaskRewardDto BuildTaskUnlockReward(JsonElement reward)
    {
        var taskId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")?.Trim();
        var name = string.IsNullOrWhiteSpace(taskId) ? "Task unlock" : _displayNameResolver.TaskNameOrId(taskId, null);
        return new TaskRewardDto("Task", name, null) { TargetTaskId = taskId };
    }

    private TaskRewardDto BuildCustomizationReward(JsonElement reward, bool isOffer = false)
    {
        var customizationId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "customizationId")
            ?? string.Empty;

        string label;
        if (string.IsNullOrWhiteSpace(customizationId))
        {
            label = GetPhrase("reward.customization_fallback");
        }
        else
        {
            var resolvedCustomizationName = (isOffer ? _assortUnlocks?.ResolveCustomizationOfferName(customizationId.Trim()) : null)
                ?? _displayNameResolver.CustomizationNameOrId(customizationId);
            label = string.IsNullOrWhiteSpace(resolvedCustomizationName)
                ? GetPhrase("reward.customization_fallback")
                : FormatPhrase("reward.customization_named", resolvedCustomizationName);
        }

        return new TaskRewardDto(isOffer ? "CustomizationOffer" : "CustomizationDirect", label, null);
    }

    private TaskRewardDto BuildAchievementReward(JsonElement reward)
    {
        var achievementId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
            ?? string.Empty;
        var achievementName = string.IsNullOrWhiteSpace(achievementId)
            ? null
            : _displayNameResolver.AchievementNameOrId(achievementId);
        var label = string.IsNullOrWhiteSpace(achievementName)
            ? GetPhrase("reward.achievement_fallback")
            : FormatPhrase("reward.achievement_named", achievementName);
        return new TaskRewardDto(
            "Achievement",
            label,
            null,
            sourceItemTpl: string.IsNullOrWhiteSpace(achievementId) ? null : achievementId.Trim());
    }

    private TaskRewardDto BuildWebPromoCodeReward(IReadOnlyList<string> popupSummaries)
    {
        string? promoSummary = null;
        for (var i = 0; i < popupSummaries.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(popupSummaries[i]))
            {
                promoSummary = popupSummaries[i];
                break;
            }
        }

        var label = string.IsNullOrWhiteSpace(promoSummary)
            ? GetPhrase("reward.web_promo_fallback")
            : FormatPhrase("reward.web_promo_named", promoSummary);
        return new TaskRewardDto("WebPromoCode", label, null);
    }

    private TaskRewardDto BuildPocketsReward(JsonElement reward)
    {
        var target = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id");
        var label = ResolvePocketsLabel(target, _displayNameResolver.ItemNameOrTpl, ActiveLocaleCode);
        return new TaskRewardDto("Pockets", label, null);
    }

    private static TaskRewardDto BuildFallbackReward(JsonElement reward)
    {
        var type = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "type") ?? "Unknown";
        var label = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
            ?? type;
        var amount = TaskIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value");
        return new TaskRewardDto(type, label, amount);
    }

    private string? TryGetTraderNickname(string? traderId)
        => string.IsNullOrWhiteSpace(traderId) ? null : _traderLocale.GetNickname(traderId);

    private string ResolveTraderDisplayName(string? traderId)
    {
        if (string.IsNullOrWhiteSpace(traderId))
        {
            return GetPhrase("reward.the_trader_fallback");
        }

        var nickname = _traderLocale.GetNickname(traderId);
        if (!string.IsNullOrWhiteSpace(nickname) && !string.Equals(nickname, traderId, StringComparison.OrdinalIgnoreCase))
        {
            return nickname;
        }

        return _displayNameResolver.TraderNameOrId(traderId);
    }

    private string? ResolveTraderUnlockName(string? traderId)
    {
        if (string.IsNullOrWhiteSpace(traderId))
        {
            return null;
        }

        var traderName = TryGetTraderNickname(traderId);
        if (string.IsNullOrWhiteSpace(traderName) || string.Equals(traderName, traderId, StringComparison.OrdinalIgnoreCase))
        {
            traderName = _displayNameResolver.TraderNameOrId(traderId);
        }

        return string.IsNullOrWhiteSpace(traderName)
            ? traderName
            : TraderLocaleResolver.NormalizeSpecialNickname(traderName, ActiveLocaleCode);
    }

    private (string? ItemTpl, string? ItemName) TryResolveFirstRootItem(JsonElement reward)
    {
        if (!TaskIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, "items", out var itemsArr)
            || itemsArr.ValueKind != JsonValueKind.Array)
        {
            return (null, null);
        }

        var firstRoot = TaskIndexJsonElementReader.EnumerateRootRewardItems(itemsArr).FirstOrDefault();
        if (firstRoot.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        var tpl = TaskIndexJsonElementReader.TryGetStringIgnoreCase(firstRoot, "_tpl")
            ?? TaskIndexJsonElementReader.TryGetStringIgnoreCase(firstRoot, "tpl");
        if (string.IsNullOrWhiteSpace(tpl))
        {
            return (null, null);
        }

        var trimmedTpl = tpl.Trim();
        var validTpl = MongoId.IsValidMongoId(trimmedTpl) ? trimmedTpl : null;
        return (validTpl, _displayNameResolver.ItemNameOrTpl(trimmedTpl));
    }

    private IReadOnlyList<string> ExtractNotificationPopupSummaries(JsonElement rewards, string? profileEdition)
    {
        var summaries = new List<string>();
        foreach (var reward in rewards.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (!IsRewardAllowedForEdition(reward, profileEdition))
            {
                continue;
            }

            var type = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "type") ?? string.Empty;
            if (!string.Equals(type, "NotificationPopup", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var messageId = TaskIndexJsonElementReader.TryGetStringIgnoreCase(reward, "message");
            var summary = TryResolveNotificationPopupSummary(messageId);
            if (!string.IsNullOrWhiteSpace(summary))
            {
                summaries.Add(summary);
            }
        }

        return summaries;
    }

    private string? TryResolveNotificationPopupSummary(string? messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId))
        {
            return null;
        }

        foreach (var key in new[]
                 {
                     $"{messageId} Name",
                     $"{messageId} name",
                     messageId,
                 })
        {
            if (_displayNameResolver.TryGetGlobalLocaleValue(key, out var value)
                && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static string FormatNumericValue(double value)
        => value.ToString(value % 1 == 0 ? "0" : "0.##", CultureInfo.InvariantCulture);

    private static string FormatTraderStandingValue(double value)
    {
        var sign = value >= 0 ? "+" : string.Empty;
        return string.Concat(sign, value.ToString("0.00", CultureInfo.InvariantCulture));
    }
}
