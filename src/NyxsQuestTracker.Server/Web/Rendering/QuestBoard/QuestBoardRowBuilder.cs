using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static class QuestBoardRowBuilder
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

                // Determine a conservative "required" set using only explicit gating edges.
                //
                // Notes:
                // - We intentionally do NOT use isNecessary (non-authoritative).
                // - We intentionally do NOT assume all roots are required; only nodes that are
                //   (a) terminals themselves, or (b) prerequisites of terminals via visibilityConditions.
                // - Optionality is then assigned only to non-root nodes not in the required set.
                //
                // This yields the correct behavior for common patterns like:
                // - Chemical P1 optional sleeping place (child node, not on gated path)
                // - Saving the Mole optional sub-visits (child nodes, not on gated path)
                // while avoiding false-"optional" labeling on independent required roots.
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

                    // Optionality is structural and conservative: only nested nodes (depth > 0) that are NOT required.
                    //
                    // Why depth (vs parentId)?
                    // - parentId is present in canonical SPT JSON, but can be absent/empty in some serialized shapes.
                    // - depth is derived from the actual built nesting tree, so it is the most reliable indicator that
                    //   a node is a child objective.
                    //
                    // isNecessary is intentionally ignored (non-authoritative).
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
    private static Dictionary<string, string> BuildFindAndHandInParentOverrides(
        IReadOnlyList<(QuestConditionNodeDto Node, int Depth)> flat)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var findCandidates = new List<(QuestConditionNodeDto Node, int Depth, int Index)>();
        var handInCandidates = new List<(QuestConditionNodeDto Node, int Depth, int Index)>();

        for (var i = 0; i < flat.Count; i++)
        {
            var (node, depth) = flat[i];
            if (IsFindObjective(node.QuestType))
            {
                findCandidates.Add((node, depth, i));
            }

            if (IsHandInObjective(node.QuestType))
            {
                handInCandidates.Add((node, depth, i));
            }
        }

        foreach (var (handInNode, handInDepth, handInIndex) in handInCandidates)
        {
            if (handInDepth > 0 || string.IsNullOrWhiteSpace(handInNode.ConditionId))
            {
                continue;
            }

            var bestParent = findCandidates
                .Where(x => x.Depth == 0)
                .Where(x => x.Index <= handInIndex)
                .Where(x => string.Equals(x.Node.RootConditionId, handInNode.RootConditionId, StringComparison.OrdinalIgnoreCase)
                            || SharesRequiredItemTemplate(x.Node, handInNode))
                .OrderByDescending(x => x.Index)
                .Select(x => x.Node.ConditionId)
                .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));

            if (!string.IsNullOrWhiteSpace(bestParent))
            {
                result[handInNode.ConditionId] = bestParent;
            }
        }

        return result;
    }

    private static Dictionary<string, int> ComputeEffectiveDepths(
        IReadOnlyList<(QuestConditionNodeDto Node, int Depth)> flat,
        IReadOnlyDictionary<string, string> syntheticParentByConditionId)
    {
        var originalDepthById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (node, depth) in flat)
        {
            if (!string.IsNullOrWhiteSpace(node.ConditionId) && !originalDepthById.ContainsKey(node.ConditionId))
            {
                originalDepthById[node.ConditionId] = depth;
            }
        }

        var memo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        int Resolve(string conditionId, HashSet<string> visiting)
        {
            if (memo.TryGetValue(conditionId, out var cached))
            {
                return cached;
            }

            if (!visiting.Add(conditionId))
            {
                return originalDepthById.TryGetValue(conditionId, out var originalCycleDepth) ? originalCycleDepth : 0;
            }

            var depth = originalDepthById.TryGetValue(conditionId, out var originalDepth) ? originalDepth : 0;

            if (syntheticParentByConditionId.TryGetValue(conditionId, out var parentId)
                && !string.IsNullOrWhiteSpace(parentId)
                && originalDepthById.ContainsKey(parentId))
            {
                depth = Resolve(parentId, visiting) + 1;
            }

            visiting.Remove(conditionId);
            memo[conditionId] = depth;
            return depth;
        }

        foreach (var id in originalDepthById.Keys)
        {
            Resolve(id, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        return memo;
    }

    private static bool SharesRequiredItemTemplate(QuestConditionNodeDto a, QuestConditionNodeDto b)
    {
        var templatesA = GetItemTemplates(a);
        var templatesB = GetItemTemplates(b);
        if (templatesA.Count == 0 || templatesB.Count == 0)
        {
            return false;
        }

        foreach (var tpl in templatesA)
        {
            if (templatesB.Contains(tpl))
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<string> GetItemTemplates(QuestConditionNodeDto node)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (node.RequiredItems is null)
        {
            return set;
        }

        foreach (var req in node.RequiredItems)
        {
            if (req.TargetItemTpls is null)
            {
                continue;
            }

            foreach (var tpl in req.TargetItemTpls)
            {
                if (!string.IsNullOrWhiteSpace(tpl))
                {
                    set.Add(tpl);
                }
            }
        }

        return set;
    }

    private static bool IsFindObjective(string? questType)
    {
        if (string.IsNullOrWhiteSpace(questType))
        {
            return false;
        }

        return questType.Equals("FindItem", StringComparison.OrdinalIgnoreCase)
               || questType.Equals("FindInRaid", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsHandInObjective(string? questType)
    {
        if (string.IsNullOrWhiteSpace(questType))
        {
            return false;
        }

        return questType.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
               || questType.Equals("HandOverItem", StringComparison.OrdinalIgnoreCase)
               || questType.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase);
    }

    // Flatten objectives with quest + trader context.
    // IMPORTANT: Objectives are a nested tree; render ordering must be derived from a pre-order traversal
    // (parent -> children) with siblings already sorted upstream by conditionIndex.
    private static IEnumerable<(QuestConditionNodeDto Node, int Depth)> FlattenObjectiveTree(IReadOnlyList<QuestConditionNodeDto>? roots)
    {
        if (roots is null || roots.Count == 0) yield break;

        // Stack for deterministic pre-order traversal.
        // Push children in reverse so the first child is processed first.
        var stack = new Stack<(QuestConditionNodeDto Node, int Depth)>();
        for (var i = roots.Count - 1; i >= 0; i--)
        {
            stack.Push((roots[i], 0));
        }

        while (stack.Count > 0)
        {
            var (node, depth) = stack.Pop();
            yield return (node, depth);

            if (node.Children is { Count: > 0 })
            {
                for (var i = node.Children.Count - 1; i >= 0; i--)
                {
                    stack.Push((node.Children[i], depth + 1));
                }
            }
        }
    }

    private static bool IsTerminal(QuestConditionNodeDto n)
    {
        // ExitStatus is the obvious completion terminal.
        if (string.Equals(n.QuestType, "ExitStatus", StringComparison.OrdinalIgnoreCase)) return true;

        // Handover-like objectives frequently represent the final completion gates.
        if (string.Equals(n.QuestType, "HandoverItem", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(n.QuestType, "HandOverItem", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(n.QuestType, "HandoverItem" /* tolerant */, StringComparison.OrdinalIgnoreCase)) return true;

        return false;
    }
}
