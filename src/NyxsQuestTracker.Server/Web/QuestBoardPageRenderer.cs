using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Traders;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web;

/// <summary>
/// Server-rendered HTML/CSS for the QuestBoard UI.
/// <para>
/// IMPORTANT: SPT's mod validator rejects any mod folder that contains *.js or *.ts.
/// This renderer emits plain HTML and CSS only.
/// </para>
/// </summary>
internal sealed class QuestBoardPageRenderer : IQuestBoardPageRenderer
{

    internal static string Css => @"
:root { color-scheme: dark; }
body { margin: 0; font-family: system-ui, -apple-system, Segoe UI, Roboto, Helvetica, Arial, sans-serif; background: #0f1115; color: #e6e6e6; }
a { color: #9ecbff; text-decoration: none; }
a:hover { text-decoration: underline; }
header { padding: 16px 20px; border-bottom: 1px solid #2a2f3a; background: #121622; position: sticky; top: 0; z-index: 20; }

/* Unified header */
.qbTitle { margin: 0; font-size: 30px; text-align: center; text-decoration: underline; }
.qbProfileBlock { margin-top: 10px; text-align: center; }
.qbProfileName { font-size: 18px; font-weight: 600; }
.qbProfileMeta { margin-top: 2px; font-size: 16px; color: #a9b1c1; }

main { padding: 14px 20px 40px 20px; }
/* Prevent ""flash then disappear"" when table views apply client-side row/section hiding. */
body.qb-prehide main { visibility: hidden; }

form.filters { display: flex; flex-wrap: wrap; gap: 12px 16px; align-items: end; margin-top: 12px; }
/* Settings button is intentionally right-aligned in the header bar. */
.viewbar { width: 100%; display: flex; flex-wrap: wrap; gap: 10px; align-items: center; justify-content: space-between; }
.viewgroup { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
.qbProgressTabs { width: 100%; display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
.viewbtn { display: inline-block; padding: 10px 13px; border-radius: 10px; border: 1px solid #2a2f3a; background: #0f1115; color: #e6e6e6; font-size: 15px; cursor: pointer; user-select: none; text-decoration: none; }
.viewbtn:hover { text-decoration: none; border-color: #3b4252; }
.viewbtn.active { background: #1d4ed8; border-color: #1d4ed8; color: white; }

.sub { font-size: 14px; color: #a9b1c1; }
label { display: block; font-size: 14px; color: #a9b1c1; margin-bottom: 4px; }
input, select { background: #0f1115; color: #e6e6e6; border: 1px solid #2a2f3a; border-radius: 10px; padding: 10px 12px; min-width: 220px; font-size: 15px; }
button { background: #1d4ed8; border: 0; color: white; border-radius: 10px; padding: 10px 13px; cursor: pointer; font-size: 15px; }
button.secondary { background: transparent; border: 1px solid #2a2f3a; color: #e6e6e6; }

/* View filter controls (trader/map) */
.qbToggles { width: 100%; display: flex; flex-wrap: wrap; gap: 12px 18px; align-items: center; margin-top: 6px; }
.qbToggle { display: flex; align-items: center; gap: 8px; font-size: 14px; color: #a9b1c1; margin: 0; }
.qbToggle input[type=checkbox] { min-width:auto; width: 16px; height: 16px; padding: 0; border-radius: 4px; }

.qbPickBar { width: 100%; display: flex; gap: 10px; overflow-x: auto; padding: 10px 0 2px 0; }
.qbPick { flex: 0 0 auto; width: 92px; border: 1px solid #2a2f3a; border-radius: 12px; background: #0f1115; text-decoration: none; padding: 8px; display: flex; flex-direction: column; align-items: center; gap: 6px; }
.qbPick:hover { border-color: #3b4252; text-decoration: none; }
.qbPick.active { border-color: #1d4ed8; box-shadow: 0 0 0 1px #1d4ed8 inset; }
.qbPickImg { width: 48px; height: 48px; border-radius: 12px; display:block; object-fit: cover; background: #0f1115; }
.qbPickLbl { font-size: 12px; color: #e6e6e6; text-align: center; line-height: 1.15; }

.qbHidden { display: none !important; }

section.map { margin-top: 18px; border: 1px solid #2a2f3a; border-radius: 12px; overflow: hidden; }
section.map > .maphdr { padding: 10px 12px; background: #121622; border-bottom: 1px solid #2a2f3a; display:flex; justify-content: space-between; gap: 10px; align-items: baseline; }
section.map > .maphdr .name { font-weight: 600; font-size: 16px; }
section.map > .maphdr .count { font-size: 14px; color: #a9b1c1; }

table { width: 100%; border-collapse: collapse; }
.qbTable { table-layout: fixed; }
.qbItemSubTable { table-layout: fixed; }
.qbItemCol-qty { width: 12%; }
.qbItemCol-quest { width: 58%; }
.qbItemCol-trader { width: 30%; }
.qbCol-spacer { width: 28px; }
.qbCol-quest { width: 28%; }
.qbCol-map { width: 14%; }
.qbCol-trader { width: 12%; }
.qbCol-type { width: 10%; }
.qbCol-desc { width: auto; }
td { text-align: left; padding: 8px 8px; border-bottom: 1px solid #1f2430; vertical-align: top; }
th { text-align: left; padding: 8px 8px; border-bottom: 1px solid #1f2430; vertical-align: top; font-size: 14px; color: #a9b1c1; font-weight: 600; background: #0f1115; }
td { font-size: 15px; }
.badge { display:inline-block; font-size:13px; padding: 2px 8px; border-radius: 999px; border: 1px solid #2a2f3a; color:#a9b1c1; }
.mono { font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace; font-size: 13px; color: #c7d2fe; }
.dim { color:#a9b1c1; }

.qbObjState { display:inline-block; width: 1.2em; text-align: center; font-weight: 700; }
.qbObjState.is-complete { color: #22c55e; }
.qbObjState.is-inprogress { color: #eab308; }
.qbObjState.is-unknown { color: #9ca3af; }

.graphwrap { border: 1px solid #2a2f3a; border-radius: 12px; overflow: auto; background: #0b0d12; }
.graphnote { font-size: 14px; color: #a9b1c1; margin: 10px 0 10px 0; }

.graphcontrols { display:flex; flex-wrap:wrap; gap: 10px 16px; align-items: center; margin: 0 0 12px 0; }
.graphcontrols label { display:flex; align-items: center; gap: 8px; font-size: 14px; color: #a9b1c1; margin: 0; }
.graphcontrols input[type=checkbox] { min-width:auto; width: 16px; height: 16px; padding: 0; border-radius: 4px; }
.graphsvg { display:block; }
.graphnode { fill: #121622; stroke: #2a2f3a; stroke-width: 1; }
.graphedge { stroke: var(--edge-default, #6b7280); stroke-width: 1.2; fill: none; opacity: 0.9; }
.graphedge.trader-prapor, .graphdivider.trader-prapor { stroke: #f97316; }
.graphedge.trader-therapist, .graphdivider.trader-therapist { stroke: #22c55e; }
.graphedge.trader-skier, .graphdivider.trader-skier { stroke: #06b6d4; }
.graphedge.trader-peacekeeper, .graphdivider.trader-peacekeeper { stroke: #3b82f6; }
.graphedge.trader-mechanic, .graphdivider.trader-mechanic { stroke: #a855f7; }
.graphedge.trader-ragman, .graphdivider.trader-ragman { stroke: #ec4899; }
.graphedge.trader-jaeger, .graphdivider.trader-jaeger { stroke: #eab308; }
.graphedge.trader-fence, .graphdivider.trader-fence { stroke: #9ca3af; }
.graphedge.trader-lightkeeper, .graphdivider.trader-lightkeeper { stroke: #14b8a6; }
.graphedge.trader-btr-driver, .graphdivider.trader-btr-driver { stroke: #ef4444; }
.graphedge.trader-ref, .graphdivider.trader-ref { stroke: #84cc16; }
.graphlabel { fill: #e6e6e6; font-size: 12px; }
.graphmeta { fill: #a9b1c1; font-size: 11px; }
.graphtrader { fill: #c7d2fe; font-size: 16px; font-weight: 600; text-anchor: middle; }

.itemhdr { display:flex; flex-wrap:wrap; gap:6px; align-items:baseline; }
.itemhdr .itemname { font-weight: 600; }
.itemhdr .sep { color: #2a2f3a; }

.anyof-list { margin-top: 6px; display: flex; flex-direction: column; gap: 2px; }
.anyof-item { color: #a9b1c1; }

/* Progress view (Quests) */
.qbProgressSection { margin-top: 16px; }
.qbProgressGrid { display: flex; flex-direction: column; gap: 14px; }
.qbProgressCard { display: flex; flex-direction: column; gap: 12px; padding: 16px; border: 1px solid #2a2f3a; border-radius: 12px; background: #121622; }
.qbProgressCard.qbProgressLocked { opacity: 0.55; }
.qbProgressHeader { display: grid; grid-template-columns: 140px 1fr; column-gap: 18px; row-gap: 10px; align-items: center; }
.qbProgressTitle { display: flex; flex-direction: column; gap: 4px; }
.qbProgressUnlockRow { display: grid; grid-template-columns: auto minmax(140px, 1fr) auto auto; gap: 10px; align-items: center; min-width: 260px; }
.qbProgressBody { display: grid; grid-template-columns: 140px 1fr; gap: 18px; align-items: center; }
.qbProgressMedia { display: flex; align-items: center; justify-content: center; }
.qbProgressAvatar { width: 120px; height: 120px; border-radius: 16px; object-fit: cover; background: #0f1115; border: 1px solid #2a2f3a; }
.qbProgressContent { display: flex; flex-direction: column; gap: 10px; }
.qbProgressName { font-size: 18px; font-weight: 600; }
.qbProgressMeta { font-size: 14px; color: #a9b1c1; }
.qbProgressBarRow { display: grid; grid-template-columns: auto 1fr auto auto; gap: 10px; align-items: center; }
.qbProgressBarLabel { font-size: 14px; color: #a9b1c1; }
.qbProgressBar { height: 14px; background: #0f1115; border: 1px solid #2a2f3a; border-radius: 999px; overflow: hidden; }
.qbProgressUnlockBar { width: 25%; min-width: 140px; max-width: 220px; justify-self: start; }
.qbProgressBarFill { height: 100%; background: linear-gradient(90deg, #1f7a1f, #22c55e); width: 0; transition: width 0.3s ease; }
.qbProgressUnlockFill { background: linear-gradient(90deg, #2563eb, #38bdf8); }
.qbProgressPercent { font-weight: 600; font-size: 14px; }
.qbProgressCount { font-size: 12px; color: #a9b1c1; }
@media (max-width: 900px) {
  .qbProgressHeader { grid-template-columns: 1fr; align-items: flex-start; }
  .qbProgressUnlockRow { width: 100%; min-width: 0; }
  .qbProgressBody { grid-template-columns: 1fr; }
  .qbProgressMedia { justify-content: flex-start; }
  .qbProgressBarRow { grid-template-columns: auto 1fr; }
  .qbProgressPercent, .qbProgressCount { justify-self: end; }
}

/* Settings view */
.card { border: 1px solid #2a2f3a; border-radius: 12px; padding: 12px; background: #0f1115; }
.row { display:flex; flex-wrap:wrap; gap: 10px 18px; align-items: baseline; }
.row > div { min-width: 220px; }
.ok { color: #86efac; }
.warn { color: #fde68a; }
.err { color: #fca5a5; }
.qb-disabled { opacity: 0.45; }
/* Ensure labels also look disabled (Firefox does not always gray label text automatically). */
.qb-disabled input { opacity: 0.9; }

";

    private static int TraderUiOrderIndex(string? traderIdOrAlias)
        => TraderIdentityRegistry.GetUiOrderIndex(traderIdOrAlias);

    private static string CssSlug(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "unknown";
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                sb.Append(ch);
                continue;
            }

            if (ch >= 'A' && ch <= 'Z')
            {
                sb.Append((char)(ch + 32));
                continue;
            }

            if (ch == '_' || ch == '-' || ch == ' ')
            {
                sb.Append('-');
            }
        }

        var s = sb.ToString().Trim('-');
        return string.IsNullOrWhiteSpace(s) ? "unknown" : s;
    }



    /// <summary>
    /// Renders the main QuestBoard page.
    /// </summary>
    internal static string Render(
        string url,
        QuestTreeIndexResponseDto snapshot,
        MapLocaleResolver mapLocale,
        TraderLocaleResolver traderLocale,
        TraderAvatarResolver traderAvatars,
        QuestIndexProvider.IndexBuildStateSnapshot? indexState = null,
        IReadOnlySet<string>? visibleQuestIds = null)
    {
        var (trader, map, progress, view, hideCompleted, hideLocked) = ParseFilters(url);

        view = string.IsNullOrWhiteSpace(view) ? "map" : view;

        // Ensure that all UI views render from the same filtered quest set.
        // The QuestIndexProvider applies visibility filtering (event categories, profile-side constraints, etc.)
        // when building the v1 index; the UI renders from the tree snapshot. To keep map/trader/items/graph
        // views consistent with the quest list/tree, optionally constrain the tree snapshot by the set of
        // visible quest ids computed by the index builder.
        if (visibleQuestIds is not null && visibleQuestIds.Count > 0)
        {
            var filteredTraders = snapshot.Traders
                .Select(t =>
                {
                    var quests = t.Quests
                        .Where(q => !string.IsNullOrWhiteSpace(q.QuestId) && visibleQuestIds.Contains(q.QuestId))
                        .ToList();

                    return quests.Count == 0 ? null : t with { Quests = quests };
                })
                .Where(t => t is not null)
                .Select(t => t!)
                .ToList();

            static int CountNodes(IReadOnlyList<QuestConditionNodeDto>? nodes)
            {
                if (nodes is null || nodes.Count == 0) return 0;
                var count = 0;
                var stack = new Stack<QuestConditionNodeDto>(nodes);
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    count++;
                    if (n.Children is { Count: > 0 })
                    {
                        for (var i = 0; i < n.Children.Count; i++)
                        {
                            stack.Push(n.Children[i]);
                        }
                    }
                }
                return count;
            }

            var questCount = filteredTraders.Sum(t => t.Quests.Count);
            var leafCount = filteredTraders.Sum(t => t.Quests.Sum(q => CountNodes(q.Objectives)));

            snapshot = snapshot with
            {
                Traders = filteredTraders,
                Stats = snapshot.Stats with
                {
                    TraderCount = filteredTraders.Count,
                    QuestCount = questCount,
                    LeafCount = leafCount
                }
            };
        }


        // Flatten objectives with quest + trader context.
        // IMPORTANT: Objectives are a nested tree; render ordering must be derived from a pre-order traversal
        // (parent -> children) with siblings already sorted upstream by conditionIndex.
        static IEnumerable<(QuestConditionNodeDto Node, int Depth)> FlattenObjectiveTree(IReadOnlyList<QuestConditionNodeDto>? roots)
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

        var allRows = new List<Row>(snapshot.Stats.LeafCount);
        var order = 0;
        foreach (var t in snapshot.Traders)
        {
            foreach (var q in t.Quests)
            {
                var flat = FlattenObjectiveTree(q.Objectives).ToList();
                var objectiveNumber = 1;
                var objectiveNumbers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var optionalCounters = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var parentAtDepth = new Dictionary<int, string>();
                var maxDepth = -1;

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

                static bool IsTerminal(QuestConditionNodeDto n)
                {
                    // ExitStatus is the obvious completion terminal.
                    if (string.Equals(n.QuestType, "ExitStatus", StringComparison.OrdinalIgnoreCase)) return true;

                    // Handover-like objectives frequently represent the final completion gates.
                    if (string.Equals(n.QuestType, "HandoverItem", StringComparison.OrdinalIgnoreCase)) return true;
                    if (string.Equals(n.QuestType, "HandOverItem", StringComparison.OrdinalIgnoreCase)) return true;
                    if (string.Equals(n.QuestType, "HandoverItem" /* tolerant */, StringComparison.OrdinalIgnoreCase)) return true;

                    return false;
                }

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
                    if (maxDepth >= depth)
                    {
                        for (var d = depth + 1; d <= maxDepth; d++)
                        {
                            parentAtDepth.Remove(d);
                        }
                    }

                    maxDepth = Math.Max(maxDepth, depth);

                    string? parentId = null;
                    if (depth > 0 && parentAtDepth.TryGetValue(depth - 1, out var parentAtDepthId))
                    {
                        parentId = parentAtDepthId;
                    }

                    parentAtDepth[depth] = node.ConditionId;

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
                    var isOptional = depth > 0 && !required.Contains(node.ConditionId);
                    string objectiveNumberLabel;

                    if (isOptional)
                    {
                        var parentKey = !string.IsNullOrWhiteSpace(parentId) ? parentId : node.ParentId;
                        var parentNumber = objectiveNumber.ToString(CultureInfo.InvariantCulture);

                        if (!string.IsNullOrWhiteSpace(parentKey) && objectiveNumbers.TryGetValue(parentKey, out var value))
                        {
                            parentNumber = value;
                        }

                        var optionalIndex = 1;
                        var counterKey = parentKey ?? string.Empty;
                        if (optionalCounters.TryGetValue(counterKey, out var count))
                        {
                            optionalIndex = count + 1;
                        }

                        optionalCounters[counterKey] = optionalIndex;
                        objectiveNumberLabel = string.Concat(parentNumber, ".", optionalIndex.ToString(CultureInfo.InvariantCulture));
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
                        Depth: depth,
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

        // Filtered working set
        var rows = allRows;

        // Apply filters only to the corresponding views.
        if (string.Equals(view, "trader", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(trader))
        {
            rows = rows.Where(r => string.Equals(r.Trader.TraderId, trader, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        // Group by resolved map id (or unresolved bucket)
        string KeyFor(Row r)
        {
            var id = r.Objective.Map?.Id;
            if (string.IsNullOrWhiteSpace(id))
            {
                return "__unresolved__";
            }

            // Collapse known aliases (e.g. sandbox_high) into a single logical key.
            return MapIdentityRegistry.TryResolveCanonicalId(id!) ?? id!;
        }

        if (string.Equals(view, "map", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(map))
        {
            rows = rows.Where(r => string.Equals(KeyFor(r), map, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        // Build filter lists from snapshot
        var traderNameById = snapshot.Traders
            .GroupBy(t => t.TraderId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => traderLocale.GetNickname(g.Key),
                StringComparer.OrdinalIgnoreCase);

        var traderAvatarById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in traderNameById.Keys)
        {
            if (traderAvatars.TryGetAvatarDataUri(id, out var dataUri) && !string.IsNullOrWhiteSpace(dataUri))
            {
                traderAvatarById[id] = dataUri;
            }
        }

        var traderIds = traderNameById.Keys
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .OrderBy(id => TraderUiOrderIndex(id))
            .ThenBy(id => traderNameById.TryGetValue(id, out var n) ? n : "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // IMPORTANT: map options should be stable and not collapse when filtering by (Unresolved).
        var mapIds = allRows
            .Select(r => r.Objective.Map?.Id)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => MapIdentityRegistry.TryResolveCanonicalId(id!) ?? id!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => MapIdentityRegistry.GetUiOrderIndex(id))
            .ThenBy(id => mapLocale.GetDisplayName(id), StringComparer.OrdinalIgnoreCase)
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var bodyClass = $"view-{CssSlug(view)}";

        var ctx = RenderContext.ForQuestBoardPage(
            url: url,
            css: Css,
            bodyClass: bodyClass,
            hideCompleted: hideCompleted,
            hideLocked: hideLocked,
            snapshot: snapshot,
            allRows: allRows,
            rows: rows,
            view: view,
            trader: trader,
            map: map,
            progressTab: progress,
            traderIds: traderIds,
            traderNameById: traderNameById,
            mapIds: mapIds,
            mapDisplayName: mapLocale.GetDisplayName,
            traderAvatarById: traderAvatarById,
            indexState: indexState);

        return ((IQuestBoardPageRenderer)new QuestBoardPageRenderer()).Render(ctx);
    }

    string IQuestBoardPageRenderer.Render(RenderContext ctx)
    {
        var w = new HtmlWriter(64 * 1024);
        var sb = w.Builder;

        QuestBoardLayoutRenderer.RenderDocumentStart(w, ctx);
        QuestBoardHeaderRenderer.Render(w, ctx);

        sb.Append("<main>");

        QuestBoardMainRenderer.RenderMain(sb, ctx);

        sb.Append("</main>");

        QuestBoardScriptsRenderer.Render(w, ctx);
        QuestBoardFooterRenderer.RenderDocumentEnd(w, ctx);

        return w.ToString();
    }

    private static (string? trader, string? map, string? progress, string? view, bool hideCompleted, bool hideLocked) ParseFilters(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
			return (null, null, null, null, true, true);
        }

        try
        {
            // url is usually a relative path like "/questboard?trader=...&map=..."
            var u = new Uri("https://local.invalid" + url);
            var qs = u.Query;
            if (string.IsNullOrEmpty(qs))
            {
				return (null, null, null, null, true, true);
            }

            // Very small parser to avoid extra deps.
            string? trader = null;
            string? map = null;
            string? progress = null;
            string? view = null;
            var hideCompleted = true;
            var hideLocked = true;
            var parts = qs.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                var kv = part.Split('=', 2);
                var k = Uri.UnescapeDataString(kv[0]);
                var v = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
                if (k.Equals("trader", StringComparison.OrdinalIgnoreCase)) trader = v;
                if (k.Equals("map", StringComparison.OrdinalIgnoreCase)) map = v;
                if (k.Equals("view", StringComparison.OrdinalIgnoreCase)) view = v;
                if (k.Equals("progress", StringComparison.OrdinalIgnoreCase)) progress = v;
                if (k.Equals("hideCompleted", StringComparison.OrdinalIgnoreCase)) hideCompleted = ParseBool(v, defaultValue: true);
                if (k.Equals("hideLocked", StringComparison.OrdinalIgnoreCase)) hideLocked = ParseBool(v, defaultValue: true);
            }
            trader = string.IsNullOrWhiteSpace(trader) ? null : trader;
            map = string.IsNullOrWhiteSpace(map) ? null : map;
            view = string.IsNullOrWhiteSpace(view) ? null : view;
            progress = string.IsNullOrWhiteSpace(progress) ? null : progress;

            // Back-compat: old Items view becomes Progress → Items.
            if (string.Equals(view, "items", StringComparison.OrdinalIgnoreCase))
            {
                view = "progress";
                progress ??= "items";
            }

            if (string.Equals(view, "progress", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(progress))
            {
                progress = "items";
            }

            return (trader, map, progress, view, hideCompleted, hideLocked);
        }
        catch
        {
            return (null, null, null, null, true, true);
        }
    }

    private static bool ParseBool(string? value, bool defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        var s = value.Trim();

        if (string.Equals(s, "1", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(s, "on", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(s, "yes", StringComparison.OrdinalIgnoreCase)) return true;

        if (string.Equals(s, "0", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(s, "off", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(s, "no", StringComparison.OrdinalIgnoreCase)) return false;

        return defaultValue;
    }
    private static int LeafCount(IEnumerable<Row> rows)
        => rows
            .Select(r => r.Objective.ObjectiveId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

    private static string Html(string? value)
        => NyxsQuestTracker.Server.Web.Rendering.QuestBoard.QuestBoardRenderHelpers.Html(value);

}
