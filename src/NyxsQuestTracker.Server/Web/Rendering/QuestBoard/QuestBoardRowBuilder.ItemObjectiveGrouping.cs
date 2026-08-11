using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static partial class QuestBoardRowBuilder
{
    // Some quests interleave FindItem/HandoverItem conditions and may even put Hand-in before Find.
    // The SPT quest DB does not link these pairs directly, so we derive a stable grouping signature.
    //
    // Keep this conservative and UI-only. It should only affect ordering and numbering for Find/Hand-in
    // objectives with structured RequiredItems.
    private static readonly Regex DurabilityRangeRegex = new(@"(?i)(?:durability\s*)?(?<min>\d{1,3})\s*-\s*(?<max>\d{1,3})\s*%?", RegexOptions.Compiled);
    private static readonly Regex DurabilityLessThanRegex = new(@"(?i)(?:durability\s*)?<\s*(?<max>\d{1,3})\s*%?", RegexOptions.Compiled);
    private static readonly Regex DurabilityGreaterThanRegex = new(@"(?i)(?:durability\s*)?>\s*(?<min>\d{1,3})\s*%?", RegexOptions.Compiled);

    private static Dictionary<string, string> BuildFindAndHandInParentOverrides(
        IReadOnlyList<(QuestConditionNodeDto Node, int Depth)> flat)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Build a stable mapping signature -> first FindItem conditionId (root depth).
        // Signature intentionally includes constraints that differentiate "same item" requirements.
        var findBySignature = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (node, depth) in flat)
        {
            if (depth > 0 || !IsFindObjective(node.QuestType) || string.IsNullOrWhiteSpace(node.ConditionId))
            {
                continue;
            }

            var sig = TryGetItemObjectiveSignature(node);
            if (string.IsNullOrWhiteSpace(sig))
            {
                continue;
            }

            // Keep the first-seen FindItem for this signature (flat has already been normalized).
            if (!findBySignature.TryGetValue(sig, out _))
            {
                findBySignature[sig] = node.ConditionId;
            }
        }

        // Attach root-level hand-ins to their matching FindItem (if any), even if the DB didn't nest them.
        foreach (var (node, depth) in flat)
        {
            if (depth > 0 || !IsHandInObjective(node.QuestType) || string.IsNullOrWhiteSpace(node.ConditionId))
            {
                continue;
            }

            var sig = TryGetItemObjectiveSignature(node);
            if (string.IsNullOrWhiteSpace(sig))
            {
                continue;
            }

            if (findBySignature.TryGetValue(sig, out var parentId) && !string.IsNullOrWhiteSpace(parentId))
            {
                result[node.ConditionId] = parentId;
            }
        }

        return result;
    }

    private static IEnumerable<(QuestConditionNodeDto Node, int Depth)> NormalizeFindAndHandInOrdering(
        IReadOnlyList<(QuestConditionNodeDto Node, int Depth)> flat)
    {
        // Group FindItem + HandoverItem objectives by a stable signature and emit each group once at the
        // position of its earliest member. This keeps ordering stable while co-locating related
        // objectives for numbering.
        var signatureByIndex = new Dictionary<int, string>(flat.Count);
        var indicesBySignature = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < flat.Count; i++)
        {
            var (node, _) = flat[i];
            if (!IsFindObjective(node.QuestType) && !IsHandInObjective(node.QuestType))
            {
                continue;
            }

            var sig = TryGetItemObjectiveSignature(node);
            if (string.IsNullOrWhiteSpace(sig))
            {
                continue;
            }

            signatureByIndex[i] = sig;
            if (!indicesBySignature.TryGetValue(sig, out var list))
            {
                list = new List<int>();
                indicesBySignature[sig] = list;
            }

            list.Add(i);
        }

        var emittedSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < flat.Count; i++)
        {
            if (signatureByIndex.TryGetValue(i, out var sig)
                && indicesBySignature.TryGetValue(sig, out var groupIndices)
                && emittedSignatures.Add(sig))
            {
                // Emit the group in stable order: Find first, then Hand-in, while preserving original order within each kind.
                foreach (var idx in groupIndices)
                {
                    var (node, depth) = flat[idx];
                    if (IsFindObjective(node.QuestType))
                    {
                        yield return (node, depth);
                    }
                }

                foreach (var idx in groupIndices)
                {
                    var (node, depth) = flat[idx];
                    if (IsHandInObjective(node.QuestType))
                    {
                        yield return (node, depth);
                    }
                }

                continue;
            }

            // Non-grouped node OR already-emitted member of a group: emit only if it wasn't part of a signature group.
            if (!signatureByIndex.TryGetValue(i, out _))
            {
                yield return flat[i];
            }
        }
    }

    private static string? TryGetItemObjectiveSignature(QuestConditionNodeDto node)
    {
        if (node.RequiredItems is null || node.RequiredItems.Count == 0)
        {
            return null;
        }

        var durabilityKey = ExtractDurabilityKey(node.ConditionText);
        var parts = new List<string>(node.RequiredItems.Count);

        foreach (var req in node.RequiredItems)
        {
            if (req is null || req.TargetItemTpls is null || req.TargetItemTpls.Count == 0)
            {
                continue;
            }

            var targets = req.TargetItemTpls
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase);

            var targetsKey = string.Join(',', targets);

            // FoundInRaid is the real FiR vs non-FiR split here.
            // Durability is extracted heuristically from condition text to support "same item" split patterns.
            parts.Add(string.Concat(
                "t=", targetsKey,
                "|q=", req.Quantity.ToString(CultureInfo.InvariantCulture),
                "|fir=", req.FoundInRaid ? "1" : "0",
                "|dogtag=", req.DogtagLevel?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                "|minDur=", req.MinDurability?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty,
                "|maxDur=", req.MaxDurability?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty,
                "|encoded=", req.IsEncoded == true ? "1" : "0",
                "|durText=", durabilityKey
            ));
        }

        return parts.Count == 0
            ? null
            : string.Join(';', parts);
    }

    private static string ExtractDurabilityKey(string? conditionText)
    {
        if (string.IsNullOrWhiteSpace(conditionText))
        {
            return string.Empty;
        }

        // Keep this heuristic simple and non-invasive. It only needs to distinguish common "same item"
        // durability split patterns within a single quest.
        var t = conditionText;

        var mRange = DurabilityRangeRegex.Match(t);
        if (mRange.Success)
        {
            var min = mRange.Groups["min"].Value;
            var max = mRange.Groups["max"].Value;
            if (!string.IsNullOrWhiteSpace(min) && !string.IsNullOrWhiteSpace(max))
            {
                return string.Concat(min, "-", max);
            }
        }

        var mLt = DurabilityLessThanRegex.Match(t);
        if (mLt.Success)
        {
            var max = mLt.Groups["max"].Value;
            if (!string.IsNullOrWhiteSpace(max))
            {
                return string.Concat("<", max);
            }
        }

        var mGt = DurabilityGreaterThanRegex.Match(t);
        if (mGt.Success)
        {
            var min = mGt.Groups["min"].Value;
            if (!string.IsNullOrWhiteSpace(min))
            {
                return string.Concat(">", min);
            }
        }

        return string.Empty;
    }

    private static Dictionary<string, int> ComputeEffectiveDepths(
        IReadOnlyList<(QuestConditionNodeDto Node, int Depth)> flat,
        IReadOnlyDictionary<string, string> syntheticParentByConditionId)
    {
        var originalDepthById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (node, depth) in flat)
        {
            if (!string.IsNullOrWhiteSpace(node.ConditionId) && !originalDepthById.TryGetValue(node.ConditionId, out _))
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
                && originalDepthById.TryGetValue(parentId, out _))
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
    // Objectives are a nested tree; render ordering must come from a pre-order traversal
    // (parent -> children) with siblings already sorted upstream by conditionIndex.
    private static IEnumerable<(QuestConditionNodeDto Node, int Depth)> FlattenObjectiveTree(IReadOnlyList<QuestConditionNodeDto>? roots)
    {
        if (roots is null || roots.Count == 0) yield break;

        // Stack for stable pre-order traversal.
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
