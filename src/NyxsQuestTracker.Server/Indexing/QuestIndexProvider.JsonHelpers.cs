using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxsQuestTracker.Server.Indexing;

public sealed partial class QuestIndexProvider
{
    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }

        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var p in obj.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = p.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? TryGetStringIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static int? TryGetIntIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number => v.TryGetInt32(out var i) ? i : (v.TryGetDouble(out var d) ? (int)Math.Round(d) : null),
            JsonValueKind.String => int.TryParse(v.GetString(), out var si) ? si : null,
            _ => null
        };
    }

    private static double? TryGetDoubleIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number => v.TryGetDouble(out var d) ? d : null,
            JsonValueKind.String => double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sd) ? sd : null,
            _ => null
        };
    }

    private static int? TryGetStackObjectsCount(JsonElement item)
    {
        if (!TryGetPropertyIgnoreCase(item, "upd", out var upd) || upd.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // Common shape: upd.StackObjectsCount
        return TryGetIntIgnoreCase(upd, "StackObjectsCount") ?? TryGetIntIgnoreCase(upd, "stackObjectsCount");
    }

    private static IEnumerable<JsonElement> EnumerateRootRewardItems(JsonElement itemsArr)
    {
        // Quest rewards encode items as a flattened tree; only emit roots to avoid double-counting child mods.
        foreach (var item in itemsArr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var hasParent = TryGetPropertyIgnoreCase(item, "parentId", out var parentIdEl)
                && parentIdEl.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(parentIdEl.GetString());

            if (!hasParent)
            {
                yield return item;
            }
        }
    }


    private IReadOnlyList<QuestRewardDto> ExtractQuestStartedItemRewards(string questId, string? traderId, SptQuest quest)
    {
        JsonElement questJson;
        try
        {
            questJson = SerializeToJsonElement(quest);
        }
        catch
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!TryGetPropertyIgnoreCase(questJson, "rewards", out var rewardsObj) || rewardsObj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!TryGetPropertyIgnoreCase(rewardsObj, "Started", out var startedArr) || startedArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var results = new List<QuestRewardDto>(4);

        foreach (var reward in startedArr.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = TryGetStringIgnoreCase(reward, "type") ?? string.Empty;
            if (!string.Equals(type, "Item", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!TryGetPropertyIgnoreCase(reward, "items", out var itemsArr) || itemsArr.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var byTpl = new Dictionary<string, (string Label, int Count)>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in EnumerateRootRewardItems(itemsArr))
            {
                var tpl = TryGetStringIgnoreCase(item, "_tpl") ?? TryGetStringIgnoreCase(item, "tpl") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(tpl))
                {
                    continue;
                }

                var count = TryGetStackObjectsCount(item) ?? 1;
                var label = _displayNameResolver.ItemNameOrTpl(tpl);

                if (byTpl.TryGetValue(tpl, out var existing))
                {
                    byTpl[tpl] = (existing.Label, existing.Count + count);
                }
                else
                {
                    byTpl[tpl] = (label, count);
                }
            }

            foreach (var kvp in byTpl)
            {
                results.Add(new QuestRewardDto("Item", kvp.Value.Label, kvp.Value.Count));
            }
        }

        return results;
    }

    private IReadOnlyList<QuestRewardDto> ExtractQuestFailRewards(string questId, string? traderId, SptQuest quest)
    {
        JsonElement questJson;
        try
        {
            questJson = SerializeToJsonElement(quest);
        }
        catch
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!TryGetPropertyIgnoreCase(questJson, "rewards", out var rewardsObj) || rewardsObj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!TryGetPropertyIgnoreCase(rewardsObj, "Fail", out var failArr) || failArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var results = new List<QuestRewardDto>(4);

        foreach (var reward in failArr.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = TryGetStringIgnoreCase(reward, "type") ?? "Unknown";

            if (string.Equals(type, "Experience", StringComparison.OrdinalIgnoreCase))
            {
                var amt = TryGetIntIgnoreCase(reward, "value") ?? TryGetIntIgnoreCase(reward, "Value");
                results.Add(new QuestRewardDto("Experience", "EXP", amt));
                continue;
            }

            if (string.Equals(type, "TraderStanding", StringComparison.OrdinalIgnoreCase))
            {
                var targetTraderId = TryGetStringIgnoreCase(reward, "target") ?? traderId;
                var nick = !string.IsNullOrWhiteSpace(targetTraderId) ? _traderLocale.GetNickname(targetTraderId) : null;
                var v = TryGetDoubleIgnoreCase(reward, "value");
                var label = nick is null ? "Trader Rep" : $"{nick} Rep";
                if (v.HasValue)
                {
                    var sign = v.Value >= 0 ? "+" : "";
                    label = $"{label} {sign}{v.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}";
                }

                results.Add(new QuestRewardDto("TraderStanding", label, null));
                continue;
            }

            if (string.Equals(type, "Item", StringComparison.OrdinalIgnoreCase))
            {
                if (TryGetPropertyIgnoreCase(reward, "items", out var itemsArr) && itemsArr.ValueKind == JsonValueKind.Array)
                {
                    var byTpl = new Dictionary<string, (string Label, int Count)>(StringComparer.OrdinalIgnoreCase);
                    foreach (var item in EnumerateRootRewardItems(itemsArr))
                    {
                        var tpl = TryGetStringIgnoreCase(item, "_tpl") ?? TryGetStringIgnoreCase(item, "tpl") ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(tpl))
                        {
                            continue;
                        }

                        var count = TryGetStackObjectsCount(item) ?? 1;
                        var label = _displayNameResolver.ItemNameOrTpl(tpl);

                        if (byTpl.TryGetValue(tpl, out var existing))
                        {
                            byTpl[tpl] = (existing.Label, existing.Count + count);
                        }
                        else
                        {
                            byTpl[tpl] = (label, count);
                        }
                    }

                    foreach (var kvp in byTpl)
                    {
                        results.Add(new QuestRewardDto("Item", kvp.Value.Label, kvp.Value.Count));
                    }
                }

                continue;
            }

            var fallbackLabel = TryGetStringIgnoreCase(reward, "target") ?? TryGetStringIgnoreCase(reward, "id") ?? type;
            results.Add(new QuestRewardDto(type, fallbackLabel, TryGetIntIgnoreCase(reward, "value")));
        }

        return results;
    }

}
