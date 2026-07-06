using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static partial class QuestBoardRowBuilder
{
    internal static List<Row> BuildRows(QuestTreeIndexResponseDto snapshot)
    {
        var allRows = new List<Row>(snapshot.Stats.LeafCount);
        var order = 0;
        foreach (var t in snapshot.Traders)
        {
            foreach (var q in t.Quests)
            {
                var flat = FlattenObjectiveTree(q.Objectives).ToList();

                // Normalize Find+Hand-in ordering so numbering can be stable even when the DB interleaves pairs.
                flat = NormalizeFindAndHandInOrdering(flat).ToList();

                var effectiveParentByConditionId = BuildFindAndHandInParentOverrides(flat);
                var objectiveNumber = 1;
                var objectiveNumbers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var handInDecimalCounters = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var parentAtDepth = new Dictionary<int, string>();
                var maxDepth = -1;
                var effectiveDepthByConditionId = ComputeEffectiveDepths(flat, effectiveParentByConditionId);

                // Build a per-quest gating graph from visibilityConditions (CompleteCondition.target).
                // If node B lists A in visibilityConditionTargets, then B is gated by A, and A is gating.
                var unlocksByTarget = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var (node, _) in flat)
                {
                    if (node.VisibilityConditionTargets is null || node.VisibilityConditionTargets.Count == 0)
                    {
                        continue;
                    }

                    foreach (var target in node.VisibilityConditionTargets)
                    {
                        if (string.IsNullOrWhiteSpace(target))
                        {
                            continue;
                        }

                        if (!unlocksByTarget.TryGetValue(target, out var list))
                        {
                            list = new List<string>();
                            unlocksByTarget[target] = list;
                        }

                        list.Add(node.ConditionId);
                    }
                }

                // Build a conservative "required" set using only visibility-condition edges.
                //
                // Notes:
                // - Ignore isNecessary here; it is not reliable enough.
                // - Do not assume every root is required. Only mark nodes that are terminals
                //   themselves or prerequisites of terminals through visibilityConditions.
                // - Mark optionality only on non-root nodes outside that set.
                //
                // This keeps common cases right, like Chemical P1's optional sleeping place or
                // Saving the Mole's optional sub-visits, without falsely marking unrelated roots optional.
                var required = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // Reverse adjacency (unlocker -> unlocked): already built as unlocksByTarget.
                // For reverse-reachability from terminals to prerequisites, we need the inverse:
                // node -> prerequisites (visibilityConditionTargets).
                var prerequisitesByNode = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var (n, _) in flat)
                {
                    prerequisitesByNode[n.ConditionId] = n.VisibilityConditionTargets ?? Array.Empty<string>();
                }

                var stackReq = new Stack<string>();
                foreach (var (n, _) in flat)
                {
                    if (IsTerminal(n))
                    {
                        stackReq.Push(n.ConditionId);
                    }
                }

                while (stackReq.Count > 0)
                {
                    var id = stackReq.Pop();
                    if (!required.Add(id))
                    {
                        continue;
                    }

                    if (!prerequisitesByNode.TryGetValue(id, out var prereqs) || prereqs is null)
                    {
                        continue;
                    }

                    foreach (var p in prereqs)
                    {
                        if (!string.IsNullOrWhiteSpace(p))
                        {
                            stackReq.Push(p);
                        }
                    }
                }

                foreach (var (node, depth) in flat)
                {
                    var effectiveDepth = effectiveDepthByConditionId.TryGetValue(node.ConditionId, out var computedDepth)
                        ? computedDepth
                        : depth;

                    if (maxDepth >= effectiveDepth)
                    {
                        for (var d = effectiveDepth + 1; d <= maxDepth; d++)
                        {
                            parentAtDepth.Remove(d);
                        }
                    }

                    maxDepth = Math.Max(maxDepth, effectiveDepth);

                    string? parentId = null;
                    if (!string.IsNullOrWhiteSpace(node.ConditionId)
                        && effectiveParentByConditionId.TryGetValue(node.ConditionId, out var syntheticParentId)
                        && !string.IsNullOrWhiteSpace(syntheticParentId))
                    {
                        parentId = syntheticParentId;
                    }
                    else if (effectiveDepth > 0 && parentAtDepth.TryGetValue(effectiveDepth - 1, out var parentAtDepthId))
                    {
                        parentId = parentAtDepthId;
                    }

                    parentAtDepth[effectiveDepth] = node.ConditionId;

                    var gatedBy = node.VisibilityConditionTargets ?? Array.Empty<string>();
                    var isGated = gatedBy.Count > 0;

                    unlocksByTarget.TryGetValue(node.ConditionId, out var unlocks);
                    unlocks ??= new List<string>();
                    var isGating = unlocks.Count > 0;

                    // Optionality is structural on purpose: only nested nodes (depth > 0) outside the required set.
                    //
                    // Why depth instead of parentId?
                    // - parentId exists in normal SPT JSON, but some serialized shapes drop it.
                    // - depth comes from the built nesting tree, so it is the most reliable sign that
                    //   a node is a child objective.
                    //
                    // Ignore isNecessary here; it is not reliable enough.
                    var isOptional = effectiveDepth > 0 && !required.Contains(node.ConditionId);
                    var isHandIn = IsHandInObjective(node.QuestType);
                    string objectiveNumberLabel;

                    var parentKey = !string.IsNullOrWhiteSpace(parentId) ? parentId : node.ParentId;
                    var parentNumber = objectiveNumber.ToString(CultureInfo.InvariantCulture);

                    if (!string.IsNullOrWhiteSpace(parentKey) && objectiveNumbers.TryGetValue(parentKey, out var existingParentNumber))
                    {
                        parentNumber = existingParentNumber;
                    }

                    if (effectiveDepth > 0 && isHandIn)
                    {
                        var counterKey = parentKey ?? string.Empty;

                        if (isOptional)
                        {
                            objectiveNumberLabel = string.Empty;
                        }
                        else
                        {
                            var handInIndex = 1;
                            if (handInDecimalCounters.TryGetValue(counterKey, out var count))
                            {
                                handInIndex = count + 1;
                            }

                            handInDecimalCounters[counterKey] = handInIndex;
                            objectiveNumberLabel = string.Concat(parentNumber, ".", handInIndex.ToString(CultureInfo.InvariantCulture));
                        }
                    }
                    else if (isOptional)
                    {
                        objectiveNumberLabel = string.Empty;
                    }
                    else
                    {
                        objectiveNumberLabel = objectiveNumber.ToString(CultureInfo.InvariantCulture);
                        objectiveNumber++;
                    }

                    objectiveNumbers[node.ConditionId] = objectiveNumberLabel;

                    allRows.Add(new Row(
                        Trader: t,
                        Quest: q,
                        Objective: node,
                        Order: order++,
                        Depth: effectiveDepth,
                        ObjectiveNumber: objectiveNumberLabel,
                        IsOptional: isOptional,
                        IsGated: isGated,
                        IsGating: isGating,
                        UnlocksCount: unlocks.Count,
                        GatedByConditionIds: gatedBy,
                        UnlocksConditionIds: unlocks
                    ));
                }
            }
        }

        return allRows;
    }
}
