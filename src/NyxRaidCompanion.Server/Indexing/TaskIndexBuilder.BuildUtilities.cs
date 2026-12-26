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
        => ApplyInferredMinLevels(tasks, prerequisiteGroupsByTaskId: null);

    internal static List<TaskIndexTaskDto> ApplyInferredMinLevels(
        List<TaskIndexTaskDto> tasks,
        IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyList<string>>>? prerequisiteGroupsByTaskId,
        IReadOnlyDictionary<string, IReadOnlyDictionary<int, int>>? traderLoyaltyMinLevels = null)
    {
        if (tasks.Count == 0)
        {
            return tasks;
        }

        int ResolveTraderLoyaltyMinLevel(string? traderId, int loyaltyLevel)
        {
            if (traderLoyaltyMinLevels is null || string.IsNullOrWhiteSpace(traderId) || loyaltyLevel < 1)
            {
                return 1;
            }

            if (traderLoyaltyMinLevels.TryGetValue(traderId.Trim(), out var byLevel)
                && byLevel.TryGetValue(loyaltyLevel, out var minLvl)
                && minLvl > 1)
            {
                return minLvl;
            }

            return 1;
        }

        int ComputeTaskBaseMinLevel(TaskIndexTaskDto q)
        {
            var level = q.MinLevel ?? 1;

            if (q.QuestPool is { LoyaltyLevel: > 1 } pool)
            {
                level = Math.Max(level, ResolveTraderLoyaltyMinLevel(pool.TraderId, pool.LoyaltyLevel));
            }

            if (q.StartRequirements is not null)
            {
                foreach (var req in q.StartRequirements)
                {
                    if (!string.Equals(req.Kind, "TraderLoyalty", StringComparison.OrdinalIgnoreCase)
                        || string.IsNullOrWhiteSpace(req.TraderId)
                        || !req.Value.HasValue)
                    {
                        continue;
                    }

                    var op = (req.CompareMethod ?? ">=").Trim();
                    if (op is "<" or "<=" or "!=")
                    {
                        continue;
                    }

                    var requiredLl = op == ">"
                        ? (int)Math.Floor(req.Value.Value) + 1
                        : (int)Math.Ceiling(req.Value.Value);
                    if (requiredLl > 1)
                    {
                        level = Math.Max(level, ResolveTraderLoyaltyMinLevel(req.TraderId, requiredLl));
                    }
                }
            }

            return level;
        }

        // Build conjunctive (AND) lists of disjunctive (OR) prerequisite groups per task.
        // A single Quest condition with multiple target task IDs (or shared condition ID) is an OR group
        // whose level requirement is the minimum across alternatives; distinct conditions are AND-ed via max.
        var prereqGroups = new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in tasks)
        {
            if (string.IsNullOrWhiteSpace(q.TaskId))
            {
                continue;
            }

            if (prerequisiteGroupsByTaskId is not null
                && prerequisiteGroupsByTaskId.TryGetValue(q.TaskId, out var explicitGroups))
            {
                prereqGroups[q.TaskId] = explicitGroups;
                continue;
            }

            var singletonGroups = new List<IReadOnlyList<string>>();
            var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (q.Links is not null)
            {
                foreach (var link in q.Links)
                {
                    if (!string.Equals(link.Kind, TaskLinkKinds.Prerequisite, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var target = link.TargetTaskId?.Trim();
                    if (string.IsNullOrWhiteSpace(target) || !seenTargets.Add(target))
                    {
                        continue;
                    }

                    singletonGroups.Add([target]);
                }
            }

            prereqGroups[q.TaskId] = singletonGroups;
        }

        // Fixpoint compute effective min levels (monotonic non-decreasing from explicit/loyalty level or 1).
        var baseLevels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var effective = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in tasks)
        {
            if (!string.IsNullOrWhiteSpace(q.TaskId))
            {
                var b = ComputeTaskBaseMinLevel(q);
                baseLevels[q.TaskId] = b;
                effective[q.TaskId] = b;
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
                if (prereqGroups.TryGetValue(id, out var groups) && groups.Count > 0)
                {
                    for (var g = 0; g < groups.Count; g++)
                    {
                        var orGroup = groups[g];
                        int? groupMin = null;
                        for (var t = 0; t < orGroup.Count; t++)
                        {
                            var p = orGroup[t];
                            if (string.IsNullOrWhiteSpace(p) || !effective.TryGetValue(p, out var pv))
                            {
                                continue;
                            }

                            groupMin = groupMin.HasValue ? Math.Min(groupMin.Value, pv) : pv;
                        }

                        if (groupMin.HasValue)
                        {
                            prereqMax = prereqMax.HasValue ? Math.Max(prereqMax.Value, groupMin.Value) : groupMin.Value;
                        }
                    }
                }

                var baseLevel = baseLevels.TryGetValue(id, out var bLvl) ? bLvl : (q.MinLevel ?? 1);
                var next = prereqMax.HasValue ? Math.Max(baseLevel, prereqMax.Value) : baseLevel;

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

        var updated = new List<TaskIndexTaskDto>(tasks.Count);
        foreach (var q in tasks)
        {
            if (string.IsNullOrWhiteSpace(q.TaskId))
            {
                updated.Add(q);
                continue;
            }

            var lvl = effective.TryGetValue(q.TaskId, out var v) ? v : (q.MinLevel ?? 1);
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
