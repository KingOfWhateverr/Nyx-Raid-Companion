using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web;

using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardGlobalGraphViewRenderer
{
    internal static void Render(StringBuilder sb, RenderContext ctx)
    {
        if (ctx.Snapshot is null)
        {
            sb.Append("<p class=\"dim\">No snapshot available.</p>");
            return;
        }

        Render(sb, ctx.Snapshot, ctx.Html);
    }


        internal static void Render(StringBuilder sb, QuestTreeIndexResponseDto snapshot)
        => Render(sb, snapshot, static v => NyxsQuestTracker.Server.Web.Rendering.HtmlEscaper.Encode(v));

        internal static void Render(StringBuilder sb, QuestTreeIndexResponseDto snapshot, Func<string?, string> html)
        {
            const string CollectorQuestId = "5c51aac186f77432ea65c552";
            const string NetworkProviderPart1QuestId = "625d6ff5ddc94657c21a1625";

            // Global DAG: nodes are quests across all traders; edges are prerequisites (Quest conditions only).
            // Layout (deterministic):
            // - X axis: trader lanes (sorted by trader name)
            // - Y axis: global dependency depth
            // - Within each depth band: quests are stacked per trader (stable ordering)

            var traders = snapshot.Traders
                .OrderBy(t => QuestBoardRenderHelpers.TraderUiOrderIndex(t.TraderId))
                .ThenBy(t => t.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.TraderId ?? "", StringComparer.OrdinalIgnoreCase)
                .ToList();

            var questById = new Dictionary<string, GraphQuest>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in traders)
            {
                var tName = string.IsNullOrWhiteSpace(t.Name) ? "(Unknown trader)" : t.Name!;
                foreach (var q in t.Quests)
                {
                    if (string.IsNullOrWhiteSpace(q.QuestId))
                    {
                        continue;
                    }

                    if (!questById.ContainsKey(q.QuestId))
                    {
                        static string ResolveMapName(MapRefDto? map)
                        {
                            if (!string.IsNullOrWhiteSpace(map?.Name))
                            {
                                return map!.Name!;
                            }

                            if (!string.IsNullOrWhiteSpace(map?.Id))
                            {
                                return map!.Id!;
                            }

                            return "No Location";
                        }

                        var objectives = FlattenObjectives(q.Objectives)
                            .Select(o => new GraphObjective(
                                MapName: ResolveMapName(o.Map),
                                QuestType: o.QuestType,
                                ConditionText: o.ConditionText,
                                CompletionState: o.CompletionState
                            ))
                            .ToList();

                        var failObjectives = FlattenObjectives(q.FailConditions)
                            .Select(o => new GraphObjective(
                                MapName: ResolveMapName(o.Map),
                                QuestType: o.QuestType,
                                ConditionText: o.ConditionText,
                                CompletionState: o.CompletionState
                            ))
                            .ToList();

                        questById[q.QuestId] = new GraphQuest(
                            q.QuestId,
                            q.Title ?? "(Unknown quest)",
                            q.TraderId,
                            tName,
                            q.MinLevel,
                            q.PrerequisiteQuestIds ?? Array.Empty<string>(),
                            q.AcceptDelaySecondsMin,
                            q.AcceptDelaySecondsMax,
                            q.Rewards ?? Array.Empty<QuestRewardDto>(),
                            objectives,
                            failObjectives
                        );
                    }
                }
            }

            // Build graph structures.
            var indegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var outgoing = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in questById.Keys)
            {
                indegree[id] = 0;
                outgoing[id] = new List<string>();
            }

            foreach (var q in questById.Values)
            {
                foreach (var p in q.PrereqIds)
                {
                    if (!questById.ContainsKey(p))
                    {
                        continue;
                    }

                    outgoing[p].Add(q.QuestId);
                    indegree[q.QuestId] = indegree[q.QuestId] + 1;
                }
            }

            // Deterministic topo order (Kahn) with stable tie-breaker by QuestId.
            var ready = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in indegree)
            {
                if (kvp.Value == 0)
                {
                    ready.Add(kvp.Key);
                }
            }

            var topo = new List<string>(questById.Count);
            var indegreeWork = new Dictionary<string, int>(indegree, StringComparer.OrdinalIgnoreCase);

            while (ready.Count > 0)
            {
                var n = ready.Min!;
                ready.Remove(n);
                topo.Add(n);

                foreach (var m in outgoing[n])
                {
                    indegreeWork[m] = indegreeWork[m] - 1;
                    if (indegreeWork[m] == 0)
                    {
                        ready.Add(m);
                    }
                }
            }

            // Cycle safety: append any remaining nodes deterministically.
            if (topo.Count < questById.Count)
            {
                foreach (var id in questById.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    if (!topo.Contains(id, StringComparer.OrdinalIgnoreCase))
                    {
                        topo.Add(id);
                    }
                }
            }

            // Compute depth using both prerequisites and a simple level-bucketing heuristic.
            // This pushes higher level-requirement quests further down the chart, even when they share
            // the same prerequisite depth.
            //
            // IMPORTANT (Quest Tree / global graph): prerequisite-based depth must include cross-trader
            // prerequisites. A quest is only a true root if it has no prerequisite quests at all.
            //
            // Bucket size is intentionally coarse to avoid overly tall graphs.
            const int levelBucketSize = 5;

            static int LevelBucket(int? minLevel)
            {
                if (!minLevel.HasValue || minLevel.Value <= 0)
                {
                    return 0;
                }

                return (minLevel.Value - 1) / levelBucketSize;
            }

            // depth[q] = max(
            //   max(depth[p] + 1 for prereqs p),
            //   LevelBucket(minLevel[q])
            // )
            var depth = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in topo)
            {
                var q = questById[id];
                var d = 0;

                foreach (var p in q.PrereqIds)
                {
                    if (!questById.TryGetValue(p, out _))
                    {
                        continue;
                    }

                    var pd = depth.TryGetValue(p, out var v) ? v : 0;
                    if (pd + 1 > d)
                    {
                        d = pd + 1;
                    }
                }

                var levelBucket = LevelBucket(q.MinLevel);
                if (levelBucket > d)
                {
                    d = levelBucket;
                }

                depth[id] = d;
            }

            var maxDepth = depth.Values.Count == 0 ? 0 : depth.Values.Max();

            // Group nodes by trader lane and depth.
            var nodesByDepthByTrader = new Dictionary<int, Dictionary<string, List<GraphQuest>>>(maxDepth + 1);
            for (var d = 0; d <= maxDepth; d++)
            {
                nodesByDepthByTrader[d] = new Dictionary<string, List<GraphQuest>>(StringComparer.OrdinalIgnoreCase);
            }

            foreach (var q in questById.Values)
            {
                var d = depth[q.QuestId];
                if (!nodesByDepthByTrader[d].TryGetValue(q.TraderId, out var list))
                {
                    list = new List<GraphQuest>();
                    nodesByDepthByTrader[d][q.TraderId] = list;
                }
                list.Add(q);
            }

            static int MinLevelSortKey(int? level) => level.HasValue ? level.Value : int.MaxValue;

            // For horizontal ordering within a trader lane, prefer quests that lead to
            // longer/larger downstream questlines (same-trader only). This biases
            // main questlines left and pushes smaller offshoots right.
            var outgoingSameTrader = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in questById.Keys)
            {
                outgoingSameTrader[id] = new List<string>();
            }

            foreach (var q in questById.Values)
            {
                foreach (var p in q.PrereqIds)
                {
                    if (!questById.TryGetValue(p, out var pq))
                    {
                        continue;
                    }

                    // Keep only same-trader edges for mainline scoring.
                    if (!string.Equals(pq.TraderId, q.TraderId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    outgoingSameTrader[p].Add(q.QuestId);
                }
            }

            // Memoized DFS metrics (cycle-safe):
            // - LongestPath: max number of edges from this quest to a same-trader leaf
            // - DescendantCount: total number of reachable same-trader descendants
            var longestPathMemo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var descendantCountMemo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            int ComputeLongestPathSameTrader(string questId, HashSet<string> visiting)
            {
                if (longestPathMemo.TryGetValue(questId, out var cached))
                {
                    return cached;
                }

                if (!visiting.Add(questId))
                {
                    // Cycle detected; treat as leaf for scoring purposes.
                    return 0;
                }

                var best = 0;
                if (outgoingSameTrader.TryGetValue(questId, out var kids) && kids.Count > 0)
                {
                    foreach (var childId in kids)
                    {
                        var d = ComputeLongestPathSameTrader(childId, visiting) + 1;
                        if (d > best)
                        {
                            best = d;
                        }
                    }
                }

                visiting.Remove(questId);
                longestPathMemo[questId] = best;
                return best;
            }

            int ComputeDescendantCountSameTrader(string questId, HashSet<string> visiting)
            {
                if (descendantCountMemo.TryGetValue(questId, out var cached))
                {
                    return cached;
                }

                if (!visiting.Add(questId))
                {
                    // Cycle detected; treat as zero additional descendants.
                    return 0;
                }

                var total = 0;
                if (outgoingSameTrader.TryGetValue(questId, out var kids) && kids.Count > 0)
                {
                    foreach (var childId in kids)
                    {
                        // Count this child plus its descendants.
                        total += 1 + ComputeDescendantCountSameTrader(childId, visiting);
                    }
                }

                visiting.Remove(questId);
                descendantCountMemo[questId] = total;
                return total;
            }

            int LongestPathSameTrader(string questId)
                => ComputeLongestPathSameTrader(questId, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

            int DescendantCountSameTrader(string questId)
                => ComputeDescendantCountSameTrader(questId, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

            foreach (var d in nodesByDepthByTrader.Keys)
            {
                foreach (var tid in nodesByDepthByTrader[d].Keys.ToList())
                {
                    nodesByDepthByTrader[d][tid] = nodesByDepthByTrader[d][tid]
                        // Main questlines first (leftmost columns)
                        .OrderByDescending(q => LongestPathSameTrader(q.QuestId))
                        .ThenByDescending(q => DescendantCountSameTrader(q.QuestId))
                        // Stable tie-breakers
                        .ThenBy(q => MinLevelSortKey(q.MinLevel))
                        .ThenBy(q => q.Title ?? "", StringComparer.OrdinalIgnoreCase)
                        .ThenBy(q => q.QuestId, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
            }

            // Dynamic column count per trader lane based on root quest count.
            // More roots => more columns (up to a cap), reducing bunching within that trader.
            const int minLaneCols = 3;
            const int maxLaneCols = 10;

            // Root quests (Quest Tree / global graph) are quests with no prerequisites at all.
            var rootCountByTrader = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in traders)
            {
                rootCountByTrader[t.TraderId] = 0;
            }

            foreach (var q in questById.Values)
            {
                var hasAnyPrereqInGraph = false;
                foreach (var p in q.PrereqIds)
                {
                    if (questById.ContainsKey(p))
                    {
                        hasAnyPrereqInGraph = true;
                        break;
                    }
                }

                if (!hasAnyPrereqInGraph)
                {
                    rootCountByTrader[q.TraderId] = rootCountByTrader.TryGetValue(q.TraderId, out var c) ? (c + 1) : 1;
                }
            }

            var laneColsByTrader = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in traders)
            {
                var roots = rootCountByTrader.TryGetValue(t.TraderId, out var c) ? c : 0;
                var cols = roots;
                if (cols < minLaneCols) cols = minLaneCols;
                if (cols > maxLaneCols) cols = maxLaneCols;
                laneColsByTrader[t.TraderId] = cols;
            }

            // Compute a consistent band height per depth (max row count across traders at that depth).
            // Rows needed per trader depends on that trader's lane column count.
            const int rowH = 74;
            const int bandPad = 24;
            var bandHeights = new int[maxDepth + 1];
            for (var d = 0; d <= maxDepth; d++)
            {
                var maxRowsNeeded = 1;
                foreach (var t in traders)
                {
                    var cols = laneColsByTrader[t.TraderId];
                    var count = 0;
                    if (nodesByDepthByTrader[d].TryGetValue(t.TraderId, out var list))
                    {
                        count = list.Count;
                    }

                    if (count < 1) count = 1;
                    var rowsNeeded = (count + cols - 1) / cols;
                    if (rowsNeeded > maxRowsNeeded) maxRowsNeeded = rowsNeeded;
                }

                bandHeights[d] = maxRowsNeeded * rowH + bandPad;
            }

            var baseY = new int[maxDepth + 1];
            var yCursor = 60; // leave space for trader headers
            for (var d = 0; d <= maxDepth; d++)
            {
                baseY[d] = yCursor;
                yCursor += bandHeights[d];
            }

            // Coordinate system.
            const int marginX = 26;
            const int nodeW = 320;
            const int nodeH = 54;
            const int colGap = 18;
            const int laneGap = 54;

            // Lane X positions are computed cumulatively because lane widths vary by trader.
            var laneXByTrader = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var laneWByTrader = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            var xCursor = marginX;
            foreach (var t in traders)
            {
                var cols = laneColsByTrader[t.TraderId];
                var laneW = (cols * nodeW) + ((cols - 1) * colGap);
                laneXByTrader[t.TraderId] = xCursor;
                laneWByTrader[t.TraderId] = laneW;
                xCursor += laneW + laneGap;
            }

            var svgW = xCursor - laneGap + marginX;
            var svgH = yCursor + 26;

            // Node positions.
            var pos = new Dictionary<string, (int x, int y)>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in traders)
            {
                var laneX = laneXByTrader[t.TraderId];
                var laneCols = laneColsByTrader[t.TraderId];

                for (var d = 0; d <= maxDepth; d++)
                {
                    if (!nodesByDepthByTrader[d].TryGetValue(t.TraderId, out var list))
                    {
                        continue;
                    }

                    for (var i = 0; i < list.Count; i++)
                    {
                        var q = list[i];
                        var col = i % laneCols;
                        var row = i / laneCols;
                        var x = laneX + (col * (nodeW + colGap));
                        var y = baseY[d] + (row * rowH);
                        pos[q.QuestId] = (x, y);
                    }
                }
            }

    sb.Append("<div class=\"graphnote\">Global quest graph across all traders. Scroll <span class=\"mono\">right</span> for other traders; scroll <span class=\"mono\">down</span> for progression depth.</div>");

            sb.Append("<div class=\"graphcontrols\">");
            sb.Append("<label><input type=\"checkbox\" id=\"qbToggleCollectorEdges\" /> Collector connections</label>");
            sb.Append("<label><input type=\"checkbox\" id=\"qbToggleNetworkProviderEdges\" checked=\"checked\" /> Network Provider Pt.1 connections</label>");
            sb.Append("<label><input type=\"checkbox\" id=\"qbToggleCrossTraderEdges\" /> Hide cross-trader connections</label>");
            sb.Append("</div>");
            sb.Append("<div class=\"graphwrap\">");

            sb.Append("<svg class=\"graphsvg\" xmlns=\"http://www.w3.org/2000/svg\" width=\"")
              .Append(svgW)
              .Append("\" height=\"")
              .Append(svgH)
              .Append("\" viewBox=\"0 0 ")
              .Append(svgW)
              .Append(" ")
              .Append(svgH)
              .Append("\">");

            sb.Append("<defs>");
            sb.Append("<marker id=\"arrow\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"6\" markerHeight=\"6\" orient=\"auto-start-reverse\">");
            // Use context-stroke so arrowheads match the per-edge stroke color.
            sb.Append("<path d=\"M 0 0 L 10 5 L 0 10 z\" fill=\"context-stroke\" />");
            sb.Append("</marker>");
            sb.Append("</defs>");

            static string TraderCssSlug(string? traderName)
            {
                if (string.IsNullOrWhiteSpace(traderName))
                {
                    return "unknown";
                }

                var n = traderName.Trim();
                var sb2 = new StringBuilder(n.Length);
                var lastDash = false;

                foreach (var ch in n)
                {
                    if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                    {
                        sb2.Append(ch);
                        lastDash = false;
                        continue;
                    }

                    if (ch >= 'A' && ch <= 'Z')
                    {
                        sb2.Append((char)(ch + 32));
                        lastDash = false;
                        continue;
                    }

                    if (ch == ' ' || ch == '_' || ch == '-')
                    {
                        if (!lastDash && sb2.Length > 0)
                        {
                            sb2.Append('-');
                            lastDash = true;
                        }
                    }
                    // drop all other characters
                }

                var s = sb2.ToString().Trim('-');
                return string.IsNullOrWhiteSpace(s) ? "unknown" : s;
            }

            // Trader headers
            foreach (var t in traders)
            {
                var laneX = laneXByTrader[t.TraderId];
                var laneW = laneWByTrader[t.TraderId];
                var headerX = laneX + (laneW / 2);
                var label = string.IsNullOrWhiteSpace(t.Name) ? "(Unknown trader)" : t.Name!;
                sb.Append("<text class=\"graphtrader\" x=\"")
                  .Append(headerX)
                  .Append("\" y=\"28\">")
                  .Append(html(label))
                  .Append("</text>");
            }
            
            // Division lines between trader lanes (double-line: left trader color + right trader color).
            for (var i = 0; i < traders.Count - 1; i++)
            {
                var left = traders[i];
                var right = traders[i + 1];

                var leftLaneX = laneXByTrader[left.TraderId];
                var leftLaneW = laneWByTrader[left.TraderId];
                var splitX = leftLaneX + leftLaneW + (laneGap / 2);

                var leftSlug = TraderCssSlug(left.Name);
                var rightSlug = TraderCssSlug(right.Name);

                // Keep them 2px apart so both trader colors are visible.
                sb.Append("<line class=\"graphdivider trader-")
                  .Append(html(leftSlug))
                  .Append("\" x1=\"")
                  .Append(splitX - 1)
                  .Append("\" y1=\"40\" x2=\"")
                  .Append(splitX - 1)
                  .Append("\" y2=\"")
                  .Append(svgH)
                  .Append("\" />");

                sb.Append("<line class=\"graphdivider trader-")
                  .Append(html(rightSlug))
                  .Append("\" x1=\"")
                  .Append(splitX + 1)
                  .Append("\" y1=\"40\" x2=\"")
                  .Append(splitX + 1)
                  .Append("\" y2=\"")
                  .Append(svgH)
                  .Append("\" />");
            }

// Edges first (so nodes render on top)
            foreach (var q in questById.Values)
            {
                if (!pos.TryGetValue(q.QuestId, out var tgt))
                {
                    continue;
                }

                foreach (var p in q.PrereqIds)
                {
                    if (!pos.TryGetValue(p, out var src))
                    {
                        continue;
                    }

                    if (!questById.TryGetValue(p, out var srcQuest))
                    {
                        continue;
                    }

                    var x1 = src.x + (nodeW / 2);
                    var y1 = src.y + nodeH;
                    var x2 = tgt.x + (nodeW / 2);
                    var y2 = tgt.y;

                    var c1x = x1;
                    var c1y = y1 + 26;
                    var c2x = x2;
                    var c2y = y2 - 26;

                    var isCollectorEdge = string.Equals(q.QuestId, CollectorQuestId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(p, CollectorQuestId, StringComparison.OrdinalIgnoreCase);

                    var isCollectorOwnerEdge = false;
                    if (isCollectorEdge)
                    {
                        var otherEndQuest = string.Equals(q.QuestId, CollectorQuestId, StringComparison.OrdinalIgnoreCase)
                            ? srcQuest
                            : q;
                        isCollectorOwnerEdge = string.Equals(otherEndQuest.TraderName, "Fence", StringComparison.OrdinalIgnoreCase);
                    }

                    var isNetworkProviderEdge = string.Equals(q.QuestId, NetworkProviderPart1QuestId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(p, NetworkProviderPart1QuestId, StringComparison.OrdinalIgnoreCase);

                    var isNetworkProviderOwnerEdge = false;
                    if (isNetworkProviderEdge)
                    {
                        var otherEndQuest = string.Equals(q.QuestId, NetworkProviderPart1QuestId, StringComparison.OrdinalIgnoreCase)
                            ? srcQuest
                            : q;
                        isNetworkProviderOwnerEdge = string.Equals(otherEndQuest.TraderName, "Mechanic", StringComparison.OrdinalIgnoreCase);
                    }

                    var isCrossTraderEdge = !string.Equals(srcQuest.TraderId, q.TraderId, StringComparison.OrdinalIgnoreCase);

                    // Color edges by the trader that "owns" the prerequisite quest (the source node),
                    // so all outgoing connections from a trader's quests share the same color.
                    var traderNameForEdge = !string.IsNullOrWhiteSpace(srcQuest.TraderName) ? srcQuest.TraderName : q.TraderName;
                    var traderSlug = TraderCssSlug(traderNameForEdge);

                    sb.Append("<path class=\"graphedge trader-")
                      .Append(html(traderSlug));

                    if (isCollectorEdge) sb.Append(" edge-collector");
                    if (isCollectorOwnerEdge) sb.Append(" edge-collector-owner");

                    if (isNetworkProviderEdge) sb.Append(" edge-netprov");
                    if (isNetworkProviderOwnerEdge) sb.Append(" edge-netprov-owner");

                    if (isCrossTraderEdge) sb.Append(" edge-cross");

                    sb.Append("\" marker-end=\"url(#arrow)\" d=\"M ")
                      .Append(x1)
                      .Append(" ")
                      .Append(y1)
                      .Append(" C ")
                      .Append(c1x)
                      .Append(" ")
                      .Append(c1y)
                      .Append(", ")
                      .Append(c2x)
                      .Append(" ")
                      .Append(c2y)
                      .Append(", ")
                      .Append(x2)
                      .Append(" ")
                      .Append(y2)
                      .Append("\" />");
                }
            }

            static string Trunc(string s, int max)
            {
                if (string.IsNullOrEmpty(s)) return s;
                if (s.Length <= max) return s;
                return s.Substring(0, max - 3) + "...";
            }


            static string JsString(string? s)
            {
                if (string.IsNullOrEmpty(s)) return "";
                var b = new StringBuilder(s.Length + 8);
                foreach (var ch in s)
                {
                    switch (ch)
                    {
                        case '\\': b.Append("\\\\"); break;
                        case '\'': b.Append("\\'"); break;
                        case '\r': b.Append("\\r"); break;
                        case '\n': b.Append("\\n"); break;
                        case '\t': b.Append("\\t"); break;
                        case '<': b.Append("\\x3C"); break;
                        case '>': b.Append("\\x3E"); break;
                        default:
                            if (ch < 32) b.Append(' ');
                            else b.Append(ch);
                            break;
                    }
                }
                return b.ToString();
            }
            // Nodes
            foreach (var id in topo)
            {
                var q = questById[id];
                if (!pos.TryGetValue(id, out var p))
                {
                    continue;
                }

                sb.Append("<g class=\"graphnodewrap");
                if (string.Equals(q.QuestId, CollectorQuestId, StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append(" collector");
                }
                sb.Append("\" data-questid=\"").Append(html(q.QuestId)).Append("\">");

                sb.Append("<rect class=\"graphnode\" x=\"")
                  .Append(p.x)
                  .Append("\" y=\"")
                  .Append(p.y)
                  .Append("\" width=\"")
                  .Append(nodeW)
                  .Append("\" height=\"")
                  .Append(nodeH)
                  .Append("\" rx=\"10\" ry=\"10\" />");

                var title = Trunc(q.Title ?? "(Unknown quest)", 46);
                var meta = (q.MinLevel.HasValue ? ("Lv " + q.MinLevel.Value.ToString() + "+") : "Lv ?");

                sb.Append("<text class=\"graphlabel\" x=\"")
                  .Append(p.x + 10)
                  .Append("\" y=\"")
                  .Append(p.y + 22)
                  .Append("\">")
                  .Append(html(title))
                  .Append("</text>");

                sb.Append("<text class=\"graphmeta\" x=\"")
                  .Append(p.x + 10)
                  .Append("\" y=\"")
                  .Append(p.y + 40)
                  .Append("\">")
                  .Append(html(meta))
                  .Append("</text>");

                sb.Append("<g class=\"graphStatusBadge is-status-inactive\" data-quest-id=\"")
                  .Append(html(q.QuestId))
                  .Append("\" transform=\"translate(")
                  .Append(p.x + 92)
                  .Append(",")
                  .Append(p.y + 46)
                  .Append(")\">");
                sb.Append("<rect class=\"graphStatusBadgeRect\" x=\"0\" y=\"0\" width=\"118\" height=\"16\" rx=\"6\" ry=\"6\"></rect>");
                sb.Append("<text class=\"graphStatusBadgeText\" x=\"59\" y=\"8\">Locked</text>");
                sb.Append("</g>");

                if (QuestBoardRenderHelpers.IsEventQuest(q.QuestId))
                {
                    sb.Append("<g class=\"graphEventBadge\" transform=\"translate(")
                      .Append(p.x + nodeW - 62)
                      .Append(",")
                      .Append(p.y + 6)
                      .Append(")\">");
                    sb.Append("<rect class=\"graphEventBadgeRect\" x=\"0\" y=\"0\" width=\"56\" height=\"16\" rx=\"6\" ry=\"6\"></rect>");
                    sb.Append("<text class=\"graphEventBadgeText\" x=\"28\" y=\"8\">Event</text>");
                    sb.Append("</g>");
                }

                sb.Append("</g>");
            }

            sb.Append("</svg>");

            // Overlay + client click handler for node inspection.
            sb.Append("<style>");
            sb.Append(".graphnodewrap{cursor:pointer}");
            sb.Append(".graphnodewrap:hover .graphnode{filter:brightness(1.03)}");
            sb.Append(".graphnodewrap.selected .graphnode{stroke-width:3px}");
            sb.Append(".graphnodewrap.collector .graphnode{stroke-dasharray:6 4}");
            sb.Append(".qbOverlay{position:fixed;inset:0;display:none;align-items:center;justify-content:center;background:rgba(0,0,0,0.55);z-index:9999}");
            sb.Append(".qbOverlayCard{background:#111;border:1px solid #333;border-radius:12px;max-width:1280px;width:96vw;max-height:86vh;overflow:auto;padding:16px;box-shadow:0 10px 30px rgba(0,0,0,0.6)}");
            sb.Append(".qbOverlayHdr{display:flex;align-items:flex-start;justify-content:space-between;gap:12px}");
            sb.Append(".qbOverlayTitleRow{display:flex;align-items:center;gap:8px;flex-wrap:wrap}");
            sb.Append(".qbOverlayTitle{font-size:18px;font-weight:700}");
            sb.Append(".qbOverlaySub{opacity:0.8;font-size:12px;margin-top:2px}");
            sb.Append(".qbOverlayClose{border:1px solid #444;background:#1a1a1a;color:#ddd;border-radius:8px;padding:6px 10px;cursor:pointer}");
            sb.Append(".qbOverlayCols{display:grid;grid-template-columns:1fr 1fr 1fr 2fr;gap:16px;margin-top:14px}");
            sb.Append(".qbOverlayCols.hasFail{grid-template-columns:1fr 1fr 1fr 1fr 2fr}");
            sb.Append(".qbOverlayColTitle{font-size:13px;font-weight:700;margin:0 0 8px 0;opacity:0.9}");
            sb.Append(".qbReqList{list-style:none;padding:0;margin:0;display:flex;flex-direction:column;gap:6px}");
            sb.Append(".qbReqItem{display:flex;align-items:baseline;gap:10px;padding:6px 8px;border:1px solid #2a2a2a;border-radius:8px;background:#151515}");
            sb.Append(".qbReqGlyph{display:inline-block;width:18px;text-align:center;font-weight:700}");
            sb.Append(".qbObjMap{display:inline-block;padding:2px 6px;border:1px solid #2f2f2f;border-radius:999px;background:#0f0f0f;font-size:11px;opacity:0.95}");
            sb.Append(".mono{font-family:ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, \"Liberation Mono\", \"Courier New\", monospace;font-size:11px;opacity:0.75}");
            sb.Append("@media (max-width: 760px){.qbOverlayCols{grid-template-columns:1fr}}");
            sb.Append("</style>");

            sb.Append("<div id=\"qbGraphOverlay\" class=\"qbOverlay\">");
            sb.Append("<div class=\"qbOverlayCard\">");
            sb.Append("<div class=\"qbOverlayHdr\">");
            sb.Append("<div><div class=\"qbOverlayTitleRow\"><div id=\"qbOverlayTitle\" class=\"qbOverlayTitle\"></div><span id=\"qbOverlayEventBadge\" class=\"qbEventTag\" style=\"display:none\">Event</span></div><div id=\"qbOverlayDelay\" class=\"qbOverlaySub\"></div><div id=\"qbOverlaySub\" class=\"qbOverlaySub\"></div></div>");
            sb.Append("<button type=\"button\" id=\"qbOverlayClose\" class=\"qbOverlayClose\">Close</button>");
            sb.Append("</div>");
            sb.Append("<div id=\"qbGraphOverlayCols\" class=\"qbOverlayCols\">");
            sb.Append("<div><div class=\"qbOverlayColTitle\">Prerequisites</div><ul id=\"qbPrereqList\" class=\"qbReqList\"></ul></div>");
            sb.Append("<div><div class=\"qbOverlayColTitle\">Unlocks</div><ul id=\"qbDependentList\" class=\"qbReqList\"></ul></div>");
            QuestDetailsOverlayShared.AppendRewardsColumn(sb, "qbRewardsList");
            QuestDetailsOverlayShared.AppendFailConditionsColumn(sb, "qbGraphFailCol", "qbGraphFailList");
            sb.Append("<div><div class=\"qbOverlayColTitle\">Objectives</div><ul id=\"qbObjectiveList\" class=\"qbReqList\"></ul></div>");
            sb.Append("</div>");
            sb.Append("</div>");
            sb.Append("</div>");

            sb.Append("<script>(function(){");

            sb.Append("var COLLECTOR='").Append(JsString(CollectorQuestId)).Append("';");
            sb.Append("var NETPROV='").Append(JsString(NetworkProviderPart1QuestId)).Append("';");

            sb.Append("function pkey(id){return 'qb:cb:'+id;}");
            sb.Append("function restoreCb(id){var el=document.getElementById(id); if(!el) return null; var v=null; try{v=sessionStorage.getItem(pkey(id));}catch(e){} if(v==='1') el.checked=true; else if(v==='0') el.checked=false; return el;}");
            sb.Append("function bindPersist(id,fn){var el=restoreCb(id); if(!el) return; el.addEventListener('change',function(){ try{sessionStorage.setItem(pkey(id), el.checked?'1':'0');}catch(e){} if(fn) fn(); });}");
            sb.Append("function applyEdgeToggles(){");
            sb.Append("var tCollector=document.getElementById('qbToggleCollectorEdges');");
            sb.Append("var tNetprov=document.getElementById('qbToggleNetworkProviderEdges');");
            sb.Append("var tCross=document.getElementById('qbToggleCrossTraderEdges');");
            sb.Append("var showCollector=tCollector?!!tCollector.checked:false;");
            sb.Append("var showNetprov=tNetprov?!!tNetprov.checked:true;");
            sb.Append("var hideCross=tCross?!!tCross.checked:false;");
            sb.Append("var edges=document.querySelectorAll('.graphsvg .graphedge');");
            sb.Append("for(var i=0;i<edges.length;i++){var e=edges[i];var hide=false;");
            sb.Append("if(hideCross && e.classList.contains('edge-cross')) hide=true;");
            sb.Append("if(!showCollector && e.classList.contains('edge-collector') && !e.classList.contains('edge-collector-owner')) hide=true;");
            sb.Append("if(!showNetprov && e.classList.contains('edge-netprov') && !e.classList.contains('edge-netprov-owner')) hide=true;");
            sb.Append("e.style.display = hide ? 'none' : '';}");
            sb.Append("}");

            sb.Append("var metaById={");
            foreach (var kvp in questById.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                var qid = kvp.Key;
                var qv = kvp.Value;

                var prereqs = qv.PrereqIds
                    .Where(x => !string.IsNullOrWhiteSpace(x) && questById.ContainsKey(x))
                    .OrderBy(x => questById[x].Title ?? "", StringComparer.OrdinalIgnoreCase)
                    .ThenBy(x => x, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                outgoing.TryGetValue(qid, out var depsRaw);
                depsRaw ??= new List<string>();
                var deps = depsRaw
                    .Where(x => !string.IsNullOrWhiteSpace(x) && questById.ContainsKey(x))
                    .OrderBy(x => questById[x].Title ?? "", StringComparer.OrdinalIgnoreCase)
                    .ThenBy(x => x, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                sb.Append("'").Append(JsString(qid)).Append("':{");
                sb.Append("t:'").Append(JsString(qv.Title ?? "(Unknown quest)")).Append("',");
                var startDelay = QuestBoardRenderHelpers.FormatStartDelay(qv.AcceptDelaySecondsMin, qv.AcceptDelaySecondsMax);
                sb.Append("a:'").Append(JsString(startDelay ?? string.Empty)).Append("',");
                sb.Append("e:").Append(QuestBoardRenderHelpers.IsEventQuest(qid) ? "1" : "0").Append(',');
                sb.Append("r:[");
                var rewards = qv.Rewards is null ? new List<QuestRewardDto>() : qv.Rewards.ToList();
                for (var ri = 0; ri < rewards.Count; ri++)
                {
                    if (ri > 0) sb.Append(',');
                    var r = rewards[ri];
                    sb.Append("{t:'").Append(JsString(r.Type ?? string.Empty)).Append("',l:'").Append(JsString(r.Label ?? string.Empty)).Append("',a:").Append(r.Amount.HasValue ? r.Amount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null").Append("}");
                }
                sb.Append("],");
                sb.Append("o:[");
                for (var i = 0; i < qv.Objectives.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    var o = qv.Objectives[i];
                    sb.Append("{n:'").Append((i + 1).ToString()).Append("',m:'").Append(JsString(o.MapName)).Append("',k:'").Append(JsString(o.QuestType ?? "")).Append("',d:'").Append(JsString(o.ConditionText ?? "")).Append("',s:'").Append(JsString(o.CompletionState ?? "")).Append("'}");
                }
                sb.Append("],f:[");
                for (var i = 0; i < qv.FailObjectives.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    var o = qv.FailObjectives[i];
                    sb.Append("{n:'',m:'").Append(JsString(o.MapName)).Append("',k:'").Append(JsString(o.QuestType ?? "")).Append("',d:'").Append(JsString(o.ConditionText ?? "")).Append("',s:'").Append(JsString(o.CompletionState ?? "")).Append("'}");
                }
                sb.Append("],");
                sb.Append("p:[");
                for (var i = 0; i < prereqs.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    sb.Append("'").Append(JsString(prereqs[i])).Append("'");
                }
                sb.Append("],d:[");
                for (var i = 0; i < deps.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    sb.Append("'").Append(JsString(deps[i])).Append("'");
                }
                sb.Append("]},");
            }
            sb.Append("};");
            sb.Append("var statusById={};");
            sb.Append("bindPersist('qbToggleCollectorEdges',applyEdgeToggles);");
            sb.Append("bindPersist('qbToggleNetworkProviderEdges',applyEdgeToggles);");
            sb.Append("bindPersist('qbToggleCrossTraderEdges',applyEdgeToggles);");
            sb.Append("applyEdgeToggles();");

            QuestDetailsOverlayShared.AppendSharedClientRenderers(sb, includeStatusGlyph: true);
            sb.Append("var overlay=document.getElementById('qbGraphOverlay');");
            sb.Append("var colsEl=document.getElementById('qbGraphOverlayCols');");
            sb.Append("var titleEl=document.getElementById('qbOverlayTitle');");
            sb.Append("var eventBadgeEl=document.getElementById('qbOverlayEventBadge');");
            sb.Append("var delayEl=document.getElementById('qbOverlayDelay');");
            sb.Append("var subEl=document.getElementById('qbOverlaySub');");
            sb.Append("var preEl=document.getElementById('qbPrereqList');");
            sb.Append("var depEl=document.getElementById('qbDependentList');");
            sb.Append("var rewEl=document.getElementById('qbRewardsList');");
            sb.Append("var failCol=document.getElementById('qbGraphFailCol');");
            sb.Append("var failEl=document.getElementById('qbGraphFailList');");
            sb.Append("var objEl=document.getElementById('qbObjectiveList');");
            sb.Append("var closeBtn=document.getElementById('qbOverlayClose');");
            sb.Append("var selected=null;");
            sb.Append("function clearSelected(){if(selected){selected.classList.remove('selected');selected=null;}}");
            sb.Append("function close(){overlay.style.display='none';if(eventBadgeEl){eventBadgeEl.style.display='none';}if(colsEl){colsEl.classList.remove('hasFail');}if(failCol){failCol.style.display='none';}preEl.innerHTML='';depEl.innerHTML='';if(failEl){failEl.innerHTML='';}objEl.innerHTML='';clearSelected();}");
            sb.Append("function openQuest(qid, node){var m=metaById[qid];if(!m){return;} titleEl.textContent=m.t; if(eventBadgeEl){eventBadgeEl.style.display=m.e?'inline-block':'none';} delayEl.textContent=(m.a?('Start Delay: '+m.a):''); subEl.textContent=(qid===COLLECTOR ? 'Collector (connections can be toggled above)' : (qid===NETPROV ? 'Network Provider Pt.1 (connections can be toggled above)' : '')); qbRenderList(preEl, m.p||[], metaById, statusById); qbRenderList(depEl, m.d||[], metaById, statusById); qbRenderRewards(rewEl, m.r||[]); var hasFail=!!(m.f&&m.f.length); if(failCol&&failEl&&colsEl){failCol.style.display=hasFail?'block':'none'; if(hasFail){colsEl.classList.add('hasFail'); qbRenderFailObjectives(failEl, m.f||[]);} else {colsEl.classList.remove('hasFail'); failEl.innerHTML='';}} qbRenderObjectives(objEl, m.o||[]); overlay.style.display='flex'; clearSelected(); selected=node; if(selected){selected.classList.add('selected');}}" );
            sb.Append("if(closeBtn){closeBtn.addEventListener('click',close);}");
            sb.Append("overlay.addEventListener('click',function(e){if(e.target===overlay)close();});");
            sb.Append("document.addEventListener('keydown',function(e){if(e.key==='Escape')close();});");
            sb.Append("var svg=document.querySelector('svg.graphsvg');");
            sb.Append("if(svg){svg.addEventListener('click',function(e){var el=e.target;while(el && el!==svg){if(el.dataset && el.dataset.questid){break;} el=el.parentNode;} if(!el || !el.dataset || !el.dataset.questid){return;} openQuest(el.dataset.questid, el);});}");
            sb.Append("})();</script>");

            sb.Append("</div>");

        }

    private static IEnumerable<QuestConditionNodeDto> FlattenObjectives(IReadOnlyList<QuestConditionNodeDto>? roots)
    {
        if (roots is null || roots.Count == 0)
        {
            yield break;
        }

        var stack = new Stack<QuestConditionNodeDto>();
        for (var i = roots.Count - 1; i >= 0; i--)
        {
            stack.Push(roots[i]);
        }

        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;

            if (n.Children is null || n.Children.Count == 0)
            {
                continue;
            }

            for (var i = n.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(n.Children[i]);
            }
        }
    }

}
