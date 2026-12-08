using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using SptQuestCondition = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestCondition;

namespace NyxsQuestTracker.Server.Indexing;

public sealed partial class QuestIndexBuilder
{
    internal IReadOnlyList<QuestIndexObjectiveDto> PopulateObjectiveTexts(
        string questId,
        IReadOnlyList<QuestIndexObjectiveDto> objectives,
        IReadOnlyDictionary<string, string?> questNameHintsById,
        bool isFailObjectiveSet)
    {
        if (objectives.Count == 0)
            return objectives;

        var updatedObjectives = new List<QuestIndexObjectiveDto>(objectives.Count);

        foreach (var obj in objectives)
        {
            if (obj.Leaves.Count == 0)
            {
                updatedObjectives.Add(obj);
                continue;
            }

            var updatedLeaves = new List<QuestIndexObjectiveLeafDto>(obj.Leaves.Count);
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
                    text = TryResolveQuestObjectiveText(leaf, text, questNameHintsById);
                }

                if (isFailObjectiveSet)
                {
                    var synthesizedFailText = TryBuildFailObjectiveText(leaf, text);
                    if (!string.IsNullOrWhiteSpace(synthesizedFailText))
                    {
                        text = synthesizedFailText;
                    }
                }

                text = AugmentSkillObjectiveText(leaf, text);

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



    internal string? TryResolveQuestObjectiveText(
        QuestIndexObjectiveLeafDto leaf,
        string? currentText,
        IReadOnlyDictionary<string, string?> questNameHintsById)
    {
        if (string.IsNullOrWhiteSpace(leaf.Target))
        {
            return currentText;
        }

        var targetQuestId = leaf.Target.Trim();
        if (!questNameHintsById.TryGetValue(targetQuestId, out var targetNameHint))
        {
            return currentText;
        }

        var targetTitle = _displayNameResolver.QuestNameOrId(targetQuestId, targetNameHint);
        if (string.IsNullOrWhiteSpace(targetTitle))
        {
            return currentText;
        }

        if (string.IsNullOrWhiteSpace(currentText))
        {
            return targetTitle;
        }

        var trimmed = currentText.Trim();
        if (string.Equals(trimmed, targetQuestId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Quest", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Quest ", StringComparison.OrdinalIgnoreCase))
        {
            return targetTitle;
        }

        return currentText;
    }

    internal static string? AugmentSkillObjectiveText(QuestIndexObjectiveLeafDto leaf, string? currentText)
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

        return $"{trimmed} of {leaf.RequiredCount.Value}";
    }

    internal static string? TryBuildFailObjectiveText(QuestIndexObjectiveLeafDto leaf, string? currentText)
    {
        if (string.Equals(leaf.ConditionType, "Quest", StringComparison.OrdinalIgnoreCase))
        {
            return BuildQuestFailObjectiveText(leaf, currentText);
        }

        if (!ShouldReplaceFailObjectiveText(currentText, leaf.ConditionType))
        {
            return null;
        }

        if (string.Equals(leaf.ConditionType, "Kills", StringComparison.OrdinalIgnoreCase))
        {
            return BuildKillFailObjectiveText(leaf);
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

    internal static string? BuildQuestFailObjectiveText(QuestIndexObjectiveLeafDto leaf, string? currentText)
    {
        if (!string.IsNullOrWhiteSpace(currentText))
        {
            var trimmed = currentText.Trim();

            if (trimmed.StartsWith("Do not complete the quest ", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed;
            }

            if (!string.Equals(trimmed, "Quest", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("Quest ", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("You must not ", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("Do not ", StringComparison.OrdinalIgnoreCase))
            {
                return $"Do not complete the quest {trimmed}";
            }
        }

        if (!string.IsNullOrWhiteSpace(leaf.Target))
        {
            return $"Do not complete the quest {leaf.Target.Trim()}";
        }

        return "Do not complete the linked quest";
    }


    internal static string? BuildKillFailObjectiveText(QuestIndexObjectiveLeafDto leaf)
    {
        var botRoles = leaf.BotRoles
            ?.Where(static role => !string.IsNullOrWhiteSpace(role))
            .Select(static role => role.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var genericTargetLabel = TryFormatGenericKillTargetLabel(leaf.Target);

        if (botRoles is null || botRoles.Count == 0)
        {
            return genericTargetLabel is not null
                ? $"Do not kill {genericTargetLabel}"
                : "Do not kill the target";
        }

        if (botRoles.Count == 1)
        {
            return $"Do not kill {FormatBotRoleLabel(botRoles[0])}";
        }

        if (botRoles.All(IsBossLikeBotRole))
        {
            return "Do not kill any boss";
        }

        if (botRoles.Count <= 3)
        {
            return $"Do not kill {FormatHumanList(botRoles.Select(FormatBotRoleLabel))}";
        }

        return genericTargetLabel is not null
            ? $"Do not kill {genericTargetLabel}"
            : "Do not kill any tracked target";
    }


    internal static string? TryFormatGenericKillTargetLabel(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return null;
        }

        return target.Trim() switch
        {
            "Savage" => "Scavs",
            "Pmc" => "PMCs",
            "AnyPmc" => "PMCs",
            "Usec" => "USEC PMCs",
            "Bear" => "BEAR PMCs",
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
            if (i > 0 && char.IsUpper(ch) && !char.IsUpper(value[i - 1]))
            {
                sb.Append(' ');
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    internal static string FormatHumanList(IEnumerable<string> values)
    {
        var items = values
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToList();

        return items.Count switch
        {
            0 => string.Empty,
            1 => items[0],
            2 => $"{items[0]} or {items[1]}",
            _ => string.Join(", ", items.Take(items.Count - 1)) + ", or " + items[^1],
        };
    }

    internal IReadOnlyList<QuestIndexObjectiveDto> PopulateObjectiveItemLabels(IReadOnlyList<QuestIndexObjectiveDto> objectives)
    {
        if (objectives.Count == 0)
            return objectives;

        var updatedObjectives = new List<QuestIndexObjectiveDto>(objectives.Count);

        foreach (var obj in objectives)
        {
            if (obj.Leaves.Count == 0)
            {
                updatedObjectives.Add(obj);
                continue;
            }

            var updatedLeaves = new List<QuestIndexObjectiveLeafDto>(obj.Leaves.Count);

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

                updatedLeaves.Add(changed ? updatedLeaf : leaf);
            }

            updatedObjectives.Add(obj with { Leaves = updatedLeaves });
        }

        return updatedObjectives;
    }


}
