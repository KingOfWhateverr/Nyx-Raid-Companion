using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Models;
using SptQuestCondition = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestCondition;

namespace NyxRaidCompanion.Server.Indexing;

public sealed partial class TaskIndexBuilder
{
    internal static string ComputeContentHash(
        string apiVersion,
        TaskIndexStatsDto stats,
        IReadOnlyList<TaskIndexTaskDto> tasks,
        string? localeCode = null,
        string? taskKeyCatalogHash = null,
        string? mapOverrideCatalogHash = null)
    {
        var normalizedLocale = string.IsNullOrWhiteSpace(localeCode) ? null : localeCode.Trim();
        var normalizedKeyHash = string.IsNullOrWhiteSpace(taskKeyCatalogHash) ? null : taskKeyCatalogHash.Trim();
        var normalizedMapOverrideHash = string.IsNullOrWhiteSpace(mapOverrideCatalogHash) ? null : mapOverrideCatalogHash.Trim();

        // Serialize a stable projection (no timestamps, no build duration).
        object payload = normalizedKeyHash is null && normalizedMapOverrideHash is null
            ? new
            {
                apiVersion,
                parserRevision = RaidBoardVersions.IndexParserRevision,
                localeCode = normalizedLocale,
                stats,
                tasks
            }
            : new
            {
                apiVersion,
                parserRevision = RaidBoardVersions.IndexParserRevision,
                localeCode = normalizedLocale,
                taskKeyCatalogHash = normalizedKeyHash,
                mapOverrideCatalogHash = normalizedMapOverrideHash,
                stats,
                tasks
            };

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = false
        });

        return Sha256Hex.Compute(json);
    }

    internal static TaskDisplayLocationDto DeriveDisplayLocation(IReadOnlyList<TaskIndexObjectiveDto> objectives)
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
            // Single-map task: display that map.
            return new TaskDisplayLocationDto(
                Kind: "Map",
                Map: unique[0]
            );
        }

        // Mixed-map or map-less task: display Any Location.
        return new TaskDisplayLocationDto(Kind: "AnyLocation");
    }

    internal static List<TaskIndexTaskDto> ApplyInferredMinLevels(List<TaskIndexTaskDto> tasks)
    {
        if (tasks.Count == 0)
        {
            return tasks;
        }

        // Build prerequisite adjacency: thisTask -> [targetTaskId...]
        var prereqs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in tasks)
        {
            if (string.IsNullOrWhiteSpace(q.TaskId))
            {
                continue;
            }

            var list = new List<string>();
            if (q.Links is not null)
            {
                foreach (var link in q.Links)
                {
                    if (!string.Equals(link.Kind, TaskLinkKinds.Prerequisite, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var target = link.TargetTaskId;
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

            prereqs[q.TaskId] = list;
        }

        // Fixpoint compute effective min levels (monotonic non-decreasing).
        var effective = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in tasks)
        {
            if (!string.IsNullOrWhiteSpace(q.TaskId))
            {
                effective[q.TaskId] = q.MinLevel;
            }
        }

        var maxIterations = tasks.Count + 2;
        for (var iter = 0; iter < maxIterations; iter++)
        {
            var changed = false;

            foreach (var q in tasks)
            {
                var id = q.TaskId;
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
        var updated = new List<TaskIndexTaskDto>(tasks.Count);
        foreach (var q in tasks)
        {
            if (string.IsNullOrWhiteSpace(q.TaskId))
            {
                updated.Add(q);
                continue;
            }

            var lvl = effective.TryGetValue(q.TaskId, out var v) ? v : q.MinLevel;
            lvl ??= 1;

            updated.Add(q with { MinLevel = lvl });
        }

        return updated;
    }


    internal static int? ExtractMinLevel(IReadOnlyList<SptQuestCondition> startConditions, int maxValidTaskLevel)
    {
        if (startConditions is null || startConditions.Count == 0)
        {
            return null;
        }

        int? minLevel = null;

        foreach (var cond in startConditions)
        {
            if (cond is null || !string.Equals(cond.ConditionType, "Level", StringComparison.Ordinal) || !cond.Value.HasValue)
            {
                continue;
            }

            var v = (int)cond.Value.Value;
            if (v < 1 || v > maxValidTaskLevel)
            {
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
