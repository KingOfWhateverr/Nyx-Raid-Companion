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
    internal static string ComputeContentHash(
        string apiVersion,
        QuestIndexStatsDto stats,
        IReadOnlyList<QuestIndexQuestDto> quests,
        string? localeCode = null)
    {
        // Serialize a stable projection (no timestamps, no build duration).
        var payload = new
        {
            apiVersion,
            localeCode = string.IsNullOrWhiteSpace(localeCode) ? null : localeCode.Trim(),
            stats,
            quests
        };

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = false
        });

        var bytes = Encoding.UTF8.GetBytes(json);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    internal static QuestDisplayLocationDto DeriveDisplayLocation(IReadOnlyList<QuestIndexObjectiveDto> objectives)
    {
        // Collect distinct resolved map IDs across all objective leaves.
        var resolved = objectives
            .SelectMany(o => o.Leaves)
            .Select(l => l.Map)
            .Where(m => m is not null && m.Source != MapSource.Unresolved && m.Source != MapSource.CatalogUnavailable)
            .Cast<MapRefDto>()
            .Where(m => !string.IsNullOrWhiteSpace(m.Id))
            .ToList();

        var unique = resolved
            .GroupBy(m => m.Id!, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        if (unique.Count == 1)
        {
            // Single-map quest: display that map.
            return new QuestDisplayLocationDto(
                Kind: "Map",
                Map: unique[0]
            );
        }

        // Mixed-map or map-less quest: display Any Location.
        return new QuestDisplayLocationDto(Kind: "AnyLocation");
    }

    internal static List<QuestIndexQuestDto> ApplyInferredMinLevels(List<QuestIndexQuestDto> quests)
    {
        if (quests.Count == 0)
        {
            return quests;
        }

        // Build prerequisite adjacency: thisQuest -> [targetQuestId...]
        var prereqs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in quests)
        {
            if (string.IsNullOrWhiteSpace(q.QuestId))
            {
                continue;
            }

            var list = new List<string>();
            if (q.Links is not null)
            {
                foreach (var link in q.Links)
                {
                    if (!string.Equals(link.Kind, QuestLinkKinds.Prerequisite, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var target = link.TargetQuestId;
                    if (string.IsNullOrWhiteSpace(target))
                    {
                        continue;
                    }

                    // Avoid duplicates; keep deterministic behavior.
                    if (!list.Contains(target, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(target);
                    }
                }
            }

            prereqs[q.QuestId] = list;
        }

        // Fixpoint compute effective min levels (monotonic non-decreasing).
        var effective = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in quests)
        {
            if (!string.IsNullOrWhiteSpace(q.QuestId))
            {
                effective[q.QuestId] = q.MinLevel;
            }
        }

        var maxIterations = quests.Count + 2;
        for (var iter = 0; iter < maxIterations; iter++)
        {
            var changed = false;

            foreach (var q in quests)
            {
                var id = q.QuestId;
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var prereqMax = (int?)null;
                if (prereqs.TryGetValue(id, out var ps) && ps.Count > 0)
                {
                    foreach (var p in ps)
                    {
                        if (!effective.TryGetValue(p, out var pv) || !pv.HasValue)
                        {
                            continue;
                        }

                        prereqMax = prereqMax.HasValue ? Math.Max(prereqMax.Value, pv.Value) : pv.Value;
                    }
                }

                int? next;
                if (q.MinLevel.HasValue)
                {
                    next = prereqMax.HasValue ? Math.Max(q.MinLevel.Value, prereqMax.Value) : q.MinLevel.Value;
                }
                else
                {
                    next = prereqMax;
                }

                if (effective.TryGetValue(id, out var cur) && cur == next)
                {
                    continue;
                }

                effective[id] = next;
                changed = true;
            }

            if (!changed)
            {
                break;
            }
        }

        // Apply results and default remaining unknowns to level 1.
        var updated = new List<QuestIndexQuestDto>(quests.Count);
        foreach (var q in quests)
        {
            if (string.IsNullOrWhiteSpace(q.QuestId))
            {
                updated.Add(q);
                continue;
            }

            var lvl = effective.TryGetValue(q.QuestId, out var v) ? v : q.MinLevel;
            lvl ??= 1;

            updated.Add(q with { MinLevel = lvl });
        }

        return updated;
    }


    internal static int? ExtractMinLevel(string questId, string questName, IReadOnlyList<SptQuestCondition> startConditions, List<MinLevelAnomalyDto> anomalies, int maxValidQuestLevel)
    {
        if (startConditions is null || startConditions.Count == 0)
        {
            return null;
        }

        int? minLevel = null;

        foreach (var cond in startConditions)
        {
            if (cond is null)
            {
                continue;
            }

            if (!string.Equals(cond.ConditionType, "Level", StringComparison.Ordinal))
            {
                continue;
            }

            if (!cond.Value.HasValue)
            {
                continue;
            }

            var v = (int)cond.Value.Value;
            if (v < 1 || v > maxValidQuestLevel)
            {
                anomalies.Add(new MinLevelAnomalyDto(
                    QuestId: questId,
                    QuestName: questName,
                    ExtractedLevel: v));
                continue;
            }

            if (minLevel is null || v > minLevel.Value)
            {
                minLevel = v;
            }
        }

        return minLevel;
    }



}
