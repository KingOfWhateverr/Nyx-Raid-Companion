using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;

namespace NyxRaidCompanion.Server.Indexing;

public sealed partial class TaskIndexBuilder
{
    internal IReadOnlyList<TaskIndexObjectiveDto> PopulateObjectiveTexts(
        string taskId,
        IReadOnlyList<TaskIndexObjectiveDto> objectives,
        IReadOnlyDictionary<string, string?> taskNameHintsById,
        bool isFailObjectiveSet)
    {
        if (objectives.Count == 0)
            return objectives;

        var activeLocale = _displayNameResolver.ActiveLocaleCode;
        var updatedObjectives = new List<TaskIndexObjectiveDto>(objectives.Count);

        foreach (var obj in objectives)
        {
            if (obj.Leaves.Count == 0)
            {
                updatedObjectives.Add(obj);
                continue;
            }

            var updatedLeaves = new List<TaskIndexObjectiveLeafDto>(obj.Leaves.Count);
            foreach (var leaf in obj.Leaves)
            {

                // Prefer leaf condition locale, then fall back to the root condition locale.
                // Many composite/counter shapes store the human-readable string on the root node, not the leaf.
                var (localeKey, text) = _displayNameResolver.ResolveObjectiveLocaleBestEffort(leaf.ConditionId);

                if (string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(obj.RootConditionId))
                {
                    var (rootKey, rootText) = _displayNameResolver.ResolveObjectiveLocaleBestEffort(obj.RootConditionId);
                    if (!string.IsNullOrWhiteSpace(rootText))
                    {
                        localeKey = rootKey;
                        text = rootText;
                    }
                }

                if (string.Equals(leaf.ConditionType, "Quest", StringComparison.OrdinalIgnoreCase))
                {
                    text = TryResolveTaskObjectiveText(leaf, text, taskNameHintsById);
                }

                if (string.Equals(leaf.ConditionType, "TraderStanding", StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrWhiteSpace(text))
                {
                    text = TryBuildTraderStandingObjectiveText(leaf, activeLocale);
                }

                if (isFailObjectiveSet)
                {
                    var synthesizedFailText = TryBuildFailObjectiveText(leaf, text, activeLocale);
                    if (!string.IsNullOrWhiteSpace(synthesizedFailText))
                    {
                        text = synthesizedFailText;
                    }
                }
                else if (string.Equals(leaf.ConditionType, "Kills", StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrWhiteSpace(text)
                    && ShouldReplaceFailObjectiveText(leaf.ObjectiveText, leaf.ConditionType))
                {
                    var synthesizedKillText = TryBuildDynamicKillObjectiveText(leaf, activeLocale);
                    if (!string.IsNullOrWhiteSpace(synthesizedKillText))
                    {
                        text = synthesizedKillText;
                    }
                }

                text = AugmentSkillObjectiveText(leaf, text, activeLocale);

                updatedLeaves.Add(leaf with
                {
                    ObjectiveLocaleKey = localeKey ?? leaf.ObjectiveLocaleKey,
                    ObjectiveText = text ?? leaf.ObjectiveText
                });
            }

            updatedObjectives.Add(obj with { Leaves = updatedLeaves });
        }

        return updatedObjectives;
    }



    internal string? TryResolveTaskObjectiveText(
        TaskIndexObjectiveLeafDto leaf,
        string? currentText,
        IReadOnlyDictionary<string, string?> taskNameHintsById)
    {
        if (string.IsNullOrWhiteSpace(leaf.Target))
        {
            return currentText;
        }

        var targetTaskId = leaf.Target.Trim();
        if (!taskNameHintsById.TryGetValue(targetTaskId, out var targetNameHint))
        {
            return currentText;
        }

        var targetTitle = _displayNameResolver.TaskNameOrId(targetTaskId, targetNameHint);
        if (string.IsNullOrWhiteSpace(targetTitle))
        {
            return currentText;
        }

        if (string.IsNullOrWhiteSpace(currentText))
        {
            return targetTitle;
        }

        var trimmed = currentText.Trim();
        if (string.Equals(trimmed, targetTaskId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Quest", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Task ", StringComparison.OrdinalIgnoreCase))
        {
            return targetTitle;
        }

        return currentText;
    }

    internal string? TryBuildTraderStandingObjectiveText(
        TaskIndexObjectiveLeafDto leaf,
        string? localeCode = null)
    {
        if (!string.Equals(leaf.ConditionType, "TraderStanding", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var traderId = (leaf.LiveCondition?.TargetId ?? leaf.Target)?.Trim();
        var compare = leaf.LiveCondition?.CompareMethod?.Trim();
        var valuePart = leaf.LiveCondition?.Value is double threshold && double.IsFinite(threshold)
            ? threshold.ToString("0.00", CultureInfo.InvariantCulture)
            : null;

        if ((string.IsNullOrWhiteSpace(traderId) || string.IsNullOrWhiteSpace(compare) || string.IsNullOrWhiteSpace(valuePart))
            && TryParseSyntheticTraderStandingText(leaf.ObjectiveText, out var parsedTrader, out var parsedCompare, out var parsedValue))
        {
            traderId ??= parsedTrader;
            compare ??= parsedCompare;
            valuePart ??= parsedValue;
        }

        var traderDisplayName = ResolveTraderStandingDisplayName(traderId, localeCode);
        var formattedValue = string.IsNullOrWhiteSpace(valuePart)
            ? ServerPhraseCatalog.Get(localeCode, "objective.unknown_value")
            : valuePart;

        return compare switch
        {
            "<" => ServerPhraseCatalog.Format(localeCode, "objective.trader_standing_lt", traderDisplayName, formattedValue),
            "<=" => ServerPhraseCatalog.Format(localeCode, "objective.trader_standing_lte", traderDisplayName, formattedValue),
            ">" => ServerPhraseCatalog.Format(localeCode, "objective.trader_standing_gt", traderDisplayName, formattedValue),
            ">=" => ServerPhraseCatalog.Format(localeCode, "objective.trader_standing_gte", traderDisplayName, formattedValue),
            "==" or "=" => ServerPhraseCatalog.Format(localeCode, "objective.trader_standing_eq", traderDisplayName, formattedValue),
            "!=" => ServerPhraseCatalog.Format(localeCode, "objective.trader_standing_neq", traderDisplayName, formattedValue),
            _ => ServerPhraseCatalog.Format(
                localeCode,
                "objective.trader_standing_generic",
                traderDisplayName,
                string.IsNullOrWhiteSpace(compare)
                    ? ServerPhraseCatalog.Get(localeCode, "objective.trader_standing_compares")
                    : compare,
                formattedValue),
        };
    }

    private string ResolveTraderStandingDisplayName(string? traderId, string? localeCode)
    {
        if (string.IsNullOrWhiteSpace(traderId)
            || string.Equals(traderId, "(Unknown trader)", StringComparison.OrdinalIgnoreCase))
        {
            return ServerPhraseCatalog.Get(localeCode, "trader.unknown");
        }

        var trimmed = traderId.Trim();
        var nickname = _traderLocale.GetNickname(trimmed);
        if (!string.IsNullOrWhiteSpace(nickname)
            && !string.Equals(nickname, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return nickname;
        }

        var resolved = _displayNameResolver.TraderNameOrId(trimmed);
        return string.IsNullOrWhiteSpace(resolved) ? trimmed : resolved;
    }

    private static bool TryParseSyntheticTraderStandingText(
        string? rawText,
        out string? traderId,
        out string? compareMethod,
        out string? valueText)
    {
        traderId = null;
        compareMethod = null;
        valueText = null;

        if (string.IsNullOrWhiteSpace(rawText))
        {
            return false;
        }

        const string marker = " reputation ";
        var markerIndex = rawText.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (markerIndex <= 0)
        {
            return false;
        }

        var candidateTrader = rawText[..markerIndex].Trim();
        if (!string.IsNullOrWhiteSpace(candidateTrader)
            && !string.Equals(candidateTrader, "(Unknown trader)", StringComparison.OrdinalIgnoreCase))
        {
            traderId = candidateTrader;
        }

        var rest = rawText[(markerIndex + marker.Length)..].Trim();
        ReadOnlySpan<(string Phrase, string Operator)> patterns =
        [
            ("drops to or below ", "<="),
            ("reaches or exceeds ", ">="),
            ("does not equal ", "!="),
            ("drops below ", "<"),
            ("exceeds ", ">"),
            ("equals ", "=="),
            ("compares ", string.Empty),
        ];

        foreach (var (phrase, op) in patterns)
        {
            if (rest.StartsWith(phrase, StringComparison.OrdinalIgnoreCase))
            {
                compareMethod = op.Length == 0 ? null : op;
                var val = rest[phrase.Length..].Trim();
                valueText = string.IsNullOrWhiteSpace(val) || string.Equals(val, "(Unknown)", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : val;
                return true;
            }
        }

        return true;
    }

    internal static string? AugmentSkillObjectiveText(
        TaskIndexObjectiveLeafDto leaf,
        string? currentText,
        string? localeCode = null)
    {
        if (!string.Equals(leaf.ConditionType, "Skill", StringComparison.OrdinalIgnoreCase))
        {
            return currentText;
        }

        if (leaf.RequiredCount is null or <= 0 || string.IsNullOrWhiteSpace(currentText))
        {
            return currentText;
        }

        var trimmed = currentText.Trim();
        if (trimmed.Any(char.IsDigit))
        {
            return trimmed;
        }

        return ServerPhraseCatalog.Format(localeCode, "objective.skill_of", trimmed, leaf.RequiredCount.Value);
    }

    internal string? TryBuildDynamicKillObjectiveText(
        TaskIndexObjectiveLeafDto leaf,
        string? localeCode = null)
    {
        if (!string.Equals(leaf.ConditionType, "Kills", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var botRoles = leaf.BotRoles
            ?.Where(static role => !string.IsNullOrWhiteSpace(role))
            .Select(static role => role.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        string targetLabel;
        if (botRoles is { Count: > 0 })
        {
            targetLabel = botRoles.Count <= 3
                ? FormatHumanList(botRoles.Select(FormatBotRoleLabel), localeCode)
                : ServerPhraseCatalog.Get(localeCode, "repeatable.target_any");
        }
        else
        {
            targetLabel = (leaf.Target?.Trim().ToLowerInvariant()) switch
            {
                "savage" => ServerPhraseCatalog.Get(localeCode, "repeatable.target_scavs"),
                "pmc" or "anypmc" => ServerPhraseCatalog.Get(localeCode, "repeatable.target_pmcs"),
                "usec" => ServerPhraseCatalog.Get(localeCode, "repeatable.target_usec"),
                "bear" => ServerPhraseCatalog.Get(localeCode, "repeatable.target_bear"),
                _ => ServerPhraseCatalog.Get(localeCode, "repeatable.target_any"),
            };
        }

        var baseText = leaf.RequiredCount is > 0
            ? ServerPhraseCatalog.Format(localeCode, "repeatable.eliminate_count", leaf.RequiredCount.Value, targetLabel)
            : ServerPhraseCatalog.Format(localeCode, "repeatable.eliminate", targetLabel);

        string? weaponSummary = null;
        if (leaf.RaidConstraints?.WeaponLabels is { Count: > 0 } weaponLabels)
        {
            weaponSummary = weaponLabels.Count == 1
                ? weaponLabels[0]
                : leaf.RaidConstraints.WeaponCategoryLabel
                    ?? (weaponLabels.Count <= 3 ? FormatHumanList(weaponLabels, localeCode) : null);
        }
        else if (leaf.RaidConstraints?.WeaponTpls is { Count: > 0 } weaponTpls)
        {
            var distinctTpls = weaponTpls
                .Where(static tpl => !string.IsNullOrWhiteSpace(tpl))
                .Select(static tpl => tpl.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (distinctTpls.Count == 1)
            {
                weaponSummary = _displayNameResolver.ItemNameOrTpl(distinctTpls[0]);
            }
            else if (distinctTpls.Count > 1)
            {
                weaponSummary = _displayNameResolver.WeaponCategorySummaryOrNull(distinctTpls)
                    ?? (distinctTpls.Count <= 3
                        ? FormatHumanList(distinctTpls.Select(_displayNameResolver.ItemNameOrTpl), localeCode)
                        : null);
            }
        }

        return !string.IsNullOrWhiteSpace(weaponSummary)
            ? $"{baseText} ({weaponSummary.Trim()})"
            : baseText;
    }

    internal static string? TryBuildFailObjectiveText(
        TaskIndexObjectiveLeafDto leaf,
        string? currentText,
        string? localeCode = null)
    {
        if (string.Equals(leaf.ConditionType, "Quest", StringComparison.OrdinalIgnoreCase))
        {
            return BuildTaskFailObjectiveText(leaf, currentText, localeCode);
        }

        if (!ShouldReplaceFailObjectiveText(currentText, leaf.ConditionType))
        {
            return null;
        }

        if (string.Equals(leaf.ConditionType, "Kills", StringComparison.OrdinalIgnoreCase))
        {
            return BuildKillFailObjectiveText(leaf, localeCode);
        }

        return null;
    }

    internal static bool ShouldReplaceFailObjectiveText(string? currentText, string? conditionType)
    {
        if (string.IsNullOrWhiteSpace(currentText))
        {
            return true;
        }

        if (currentText.StartsWith("Counter:", StringComparison.OrdinalIgnoreCase)
            || currentText.StartsWith("Kills Counter:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(conditionType, "Kills", StringComparison.OrdinalIgnoreCase)
            && currentText.EndsWith("Counter", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    internal static string? BuildTaskFailObjectiveText(
        TaskIndexObjectiveLeafDto leaf,
        string? currentText,
        string? localeCode = null)
    {
        if (!string.IsNullOrWhiteSpace(currentText))
        {
            var trimmed = currentText.Trim();

            if (trimmed.StartsWith("Do not complete the task ", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed;
            }

            if (!string.Equals(trimmed, "Quest", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("Task ", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("You must not ", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("Do not ", StringComparison.OrdinalIgnoreCase))
            {
                return ServerPhraseCatalog.Format(localeCode, "fail.task_named", trimmed);
            }
        }

        if (!string.IsNullOrWhiteSpace(leaf.Target))
        {
            return ServerPhraseCatalog.Format(localeCode, "fail.task_named", leaf.Target.Trim());
        }

        return ServerPhraseCatalog.Get(localeCode, "fail.task_fallback");
    }


    internal static string? BuildKillFailObjectiveText(
        TaskIndexObjectiveLeafDto leaf,
        string? localeCode = null)
    {
        var botRoles = leaf.BotRoles
            ?.Where(static role => !string.IsNullOrWhiteSpace(role))
            .Select(static role => role.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var genericTargetLabel = TryFormatGenericKillTargetLabel(leaf.Target, localeCode);

        if (botRoles is null || botRoles.Count == 0)
        {
            return genericTargetLabel is not null
                ? ServerPhraseCatalog.Format(localeCode, "fail.kill_target", genericTargetLabel)
                : ServerPhraseCatalog.Get(localeCode, "fail.kill_the_target");
        }

        if (botRoles.Count == 1)
        {
            return ServerPhraseCatalog.Format(localeCode, "fail.kill_target", FormatBotRoleLabel(botRoles[0]));
        }

        if (botRoles.All(IsBossLikeBotRole))
        {
            return ServerPhraseCatalog.Get(localeCode, "fail.kill_any_boss");
        }

        if (botRoles.Count <= 3)
        {
            return ServerPhraseCatalog.Format(localeCode, "fail.kill_target", FormatHumanList(botRoles.Select(FormatBotRoleLabel), localeCode));
        }

        return genericTargetLabel is not null
            ? ServerPhraseCatalog.Format(localeCode, "fail.kill_target", genericTargetLabel)
            : ServerPhraseCatalog.Get(localeCode, "fail.kill_any_tracked");
    }


    internal static string? TryFormatGenericKillTargetLabel(string? target, string? localeCode = null)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return null;
        }

        return target.Trim() switch
        {
            "Savage" => ServerPhraseCatalog.Get(localeCode, "fail.target_scavs"),
            "Pmc" => ServerPhraseCatalog.Get(localeCode, "fail.target_pmcs"),
            "AnyPmc" => ServerPhraseCatalog.Get(localeCode, "fail.target_pmcs"),
            "Usec" => ServerPhraseCatalog.Get(localeCode, "fail.target_usec"),
            "Bear" => ServerPhraseCatalog.Get(localeCode, "fail.target_bear"),
            _ => null,
        };
    }

    internal static bool IsBossLikeBotRole(string role)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return false;
        }

        return role.StartsWith("boss", StringComparison.OrdinalIgnoreCase)
            || role.StartsWith("follower", StringComparison.OrdinalIgnoreCase);
    }

    internal static string FormatBotRoleLabel(string role)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return "the target";
        }

        return role.Trim() switch
        {
            "exUsecFree" or "exUsec" => "Rogues",
            "pmcBot" => "Raiders",
            "assault" => "Scavs",
            "marksman" => "Sniper Scavs",
            "pmcBEAR" => "BEAR",
            "pmcUSEC" => "USEC",
            "sectantWarrior" => "Cultists",
            "sectantPriest" => "Cultist Priest",
            "bossTagillaAgro" => "Shadow of Tagilla",
            "bossKillaAgro" => "Vengeful Killa",
            "blackDivision" => "Black Division",
            "bossBullyBlackDiv" => "Black Division",
            "pmcBotBlackDiv" => "Black Division",
            "bossWedge" => "Wedge",
            "bossWedgeLab" => "Wedge",
            "followerWedgeLab" => "Wedge Guard",
            "followerTagilla" => "Tagilla Guard",
            "vsRF" => "RUAF",
            "vsRFSniper" => "RUAF",
            "infectedTagilla" => "Infected Tagilla",
            "infectedPmc" => "Infected PMC",
            "infectedAssault" => "Infected Scav",
            "infectedCivil" => "Infected Civilian",
            "infectedLaborant" => "Infected Scientist",
            "infectedScreamer" => "Infected Screamer",
            "bossSanitar" => "Sanitar",
            "bossKilla" => "Killa",
            "bossGluhar" => "Glukhar",
            "bossTagilla" => "Tagilla",
            "bossBully" => "Reshala",
            "bossBoar" => "Kaban",
            "bossKojaniy" => "Shturman",
            "bossKnight" => "Knight",
            "followerBigPipe" => "Big Pipe",
            "followerBirdEye" => "Birdeye",
            "bossKolontay" => "Kollontay",
            "bossZryachiy" => "Zryachiy",
            "bossPartisan" => "Partisan",
            _ => SplitCamelCaseToken(role.Trim()),
        };
    }

    internal static string SplitCamelCaseToken(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        var sb = new StringBuilder(value.Length + 8);
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (i == 0)
            {
                sb.Append(char.ToUpperInvariant(ch));
                continue;
            }

            if (char.IsUpper(ch) && !char.IsUpper(value[i - 1]))
            {
                sb.Append(' ');
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    internal static string FormatHumanList(IEnumerable<string> values, string? localeCode = null)
    {
        var items = values
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToList();

        return items.Count switch
        {
            0 => string.Empty,
            1 => items[0],
            2 => ServerPhraseCatalog.Format(localeCode, "list.two", items[0], items[1]),
            _ => ServerPhraseCatalog.Format(localeCode, "list.many", string.Join(", ", items.Take(items.Count - 1)), items[^1]),
        };
    }

    internal IReadOnlyList<TaskIndexObjectiveDto> PopulateObjectiveItemLabels(IReadOnlyList<TaskIndexObjectiveDto> objectives)
    {
        if (objectives.Count == 0)
            return objectives;

        var updatedObjectives = new List<TaskIndexObjectiveDto>(objectives.Count);

        foreach (var obj in objectives)
        {
            if (obj.Leaves.Count == 0)
            {
                updatedObjectives.Add(obj);
                continue;
            }

            var updatedLeaves = new List<TaskIndexObjectiveLeafDto>(obj.Leaves.Count);

            foreach (var leaf in obj.Leaves)
            {
                var updatedLeaf = leaf;
                var changed = false;

                if (updatedLeaf.RequiredItems is { Count: > 0 })
                {
                    var updatedReqs = updatedLeaf.RequiredItems
                        .Select(req =>
                        {
                            if (req.TargetItemTpls.Count == 0)
                                return req;

                            var labels = _displayNameResolver.ItemNamesOrTpls(req.TargetItemTpls);

                            return req with { TargetItemLabels = labels };
                        })
                        .ToList();

                    updatedLeaf = updatedLeaf with { RequiredItems = updatedReqs };
                    changed = true;
                }

                if (updatedLeaf.WeaponAssembly is { } weapon)
                {
                    var targetLabels = weapon.TargetItemTpls.Count > 0
                        ? _displayNameResolver.ItemNamesOrTpls(weapon.TargetItemTpls)
                        : null;
                    var containsLabels = weapon.ContainsItemTpls.Count > 0
                        ? _displayNameResolver.ItemNamesOrTpls(weapon.ContainsItemTpls)
                        : null;
                    var categoryLabels = weapon.RequiredCategoryIds.Count > 0
                        ? weapon.RequiredCategoryIds
                            .Select(id => _displayNameResolver.TryGetGlobalLocaleValue(id, out var locName) && !string.IsNullOrWhiteSpace(locName)
                                ? locName
                                : _displayNameResolver.ItemNameOrTpl(id))
                            .ToArray()
                        : null;

                    if (targetLabels is not null || containsLabels is not null || categoryLabels is not null)
                    {
                        updatedLeaf = updatedLeaf with
                        {
                            WeaponAssembly = weapon with
                            {
                                TargetItemLabels = targetLabels,
                                ContainsItemLabels = containsLabels,
                                RequiredCategoryLabels = categoryLabels,
                            },
                        };
                        changed = true;
                    }
                }

                if (updatedLeaf.RaidConstraints is { } raidConstraints)
                {
                    var localized = LocalizeRaidConstraints(raidConstraints, _displayNameResolver);
                    if (!Equals(localized, raidConstraints))
                    {
                        updatedLeaf = updatedLeaf with { RaidConstraints = localized };
                        changed = true;
                    }
                }

                updatedLeaves.Add(changed ? updatedLeaf : leaf);
            }

            updatedObjectives.Add(obj with { Leaves = updatedLeaves });
        }

        return updatedObjectives;
    }

    internal static TaskRaidConstraintsDto? LocalizeRaidConstraints(
        TaskRaidConstraintsDto? raidConstraints,
        SptDisplayNameResolver? displayNameResolver)
    {
        if (raidConstraints is null || displayNameResolver is null)
        {
            return raidConstraints;
        }

        IReadOnlyList<string>? weaponLabels = null;
        string? weaponCategoryLabel = null;
        if (raidConstraints.WeaponTpls is { Count: > 0 })
        {
            weaponLabels = LocalizeDistinctLabels(raidConstraints.WeaponTpls, displayNameResolver);
            weaponCategoryLabel = displayNameResolver.WeaponCategorySummaryOrNull(raidConstraints.WeaponTpls);
        }

        var weaponModGroupLabels = LocalizeGroupLabels(raidConstraints.WeaponModGroups, displayNameResolver);
        var weaponModExclusiveGroupLabels = LocalizeGroupLabels(raidConstraints.WeaponModExclusiveGroups, displayNameResolver);
        var equipmentGroupLabels = LocalizeGroupLabels(raidConstraints.EquipmentGroups, displayNameResolver);
        var equipmentExclusiveGroupLabels = LocalizeGroupLabels(raidConstraints.EquipmentExclusiveGroups, displayNameResolver);

        if (weaponLabels is null
            && weaponCategoryLabel is null
            && weaponModGroupLabels is null
            && weaponModExclusiveGroupLabels is null
            && equipmentGroupLabels is null
            && equipmentExclusiveGroupLabels is null)
        {
            return raidConstraints;
        }

        return raidConstraints with
        {
            WeaponLabels = weaponLabels ?? raidConstraints.WeaponLabels,
            WeaponCategoryLabel = weaponCategoryLabel ?? raidConstraints.WeaponCategoryLabel,
            WeaponModGroupLabels = weaponModGroupLabels ?? raidConstraints.WeaponModGroupLabels,
            WeaponModExclusiveGroupLabels = weaponModExclusiveGroupLabels ?? raidConstraints.WeaponModExclusiveGroupLabels,
            EquipmentGroupLabels = equipmentGroupLabels ?? raidConstraints.EquipmentGroupLabels,
            EquipmentExclusiveGroupLabels = equipmentExclusiveGroupLabels ?? raidConstraints.EquipmentExclusiveGroupLabels,
        };
    }

    private static IReadOnlyList<string>? LocalizeDistinctLabels(
        IReadOnlyList<string> tpls,
        SptDisplayNameResolver displayNameResolver)
    {
        var labels = new List<string>(tpls.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var tpl in tpls)
        {
            if (string.IsNullOrWhiteSpace(tpl))
            {
                continue;
            }

            var label = displayNameResolver.ItemNameOrTpl(tpl.Trim());
            if (!string.IsNullOrWhiteSpace(label) && seen.Add(label))
            {
                labels.Add(label);
            }
        }

        return labels.Count == 0 ? null : labels;
    }

    private static IReadOnlyList<IReadOnlyList<string>>? LocalizeGroupLabels(
        IReadOnlyList<IReadOnlyList<string>>? groups,
        SptDisplayNameResolver displayNameResolver)
    {
        if (groups is not { Count: > 0 })
        {
            return null;
        }

        var localizedGroups = new List<IReadOnlyList<string>>(groups.Count);
        var seenGroupKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            if (group is not { Count: > 0 })
            {
                continue;
            }

            var labels = LocalizeDistinctLabels(group, displayNameResolver);
            if (labels is not { Count: > 0 })
            {
                continue;
            }

            var key = string.Join("\u001F", labels);
            if (seenGroupKeys.Add(key))
            {
                localizedGroups.Add(labels);
            }
        }

        return localizedGroups.Count == 0 ? null : localizedGroups;
    }
}
