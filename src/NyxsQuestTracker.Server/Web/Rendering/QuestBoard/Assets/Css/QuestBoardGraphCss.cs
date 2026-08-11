namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardGraphCss
{
    internal const string Value = """
.qbGraphExplorer { --qb-graph-surface-height: clamp(460px, 62dvh, 660px); display: flex; flex-direction: column; gap: 12px; min-width: 0; }
.qbGraphOverview { display: flex; align-items: center; justify-content: space-between; gap: 24px; padding: 16px 18px; border: 1px solid #303a4d; border-radius: 12px; background: linear-gradient(135deg, #151b29 0%, #101520 72%); }
.qbGraphOverviewCopy { min-width: 0; }
.qbGraphEyebrow { margin-bottom: 3px; color: #93c5fd; font-size: 11px; font-weight: 700; letter-spacing: .09em; text-transform: uppercase; }
.qbGraphOverview h2 { margin: 0; color: #eef2ff; font-size: 20px; line-height: 1.25; }
.qbGraphOverview p { max-width: 760px; margin: 5px 0 0; color: #a9b1c1; font-size: 13px; line-height: 1.5; }
.qbGraphOverviewStats { display: flex; flex: 0 0 auto; gap: 8px; }
.qbGraphOverviewStat { display: grid; min-width: 70px; padding: 8px 11px; border: 1px solid #334155; border-radius: 9px; background: #0d121c; text-align: center; }
.qbGraphOverviewStat strong { color: #f8fafc; font-size: 17px; line-height: 1.1; }
.qbGraphOverviewStat span { color: #94a3b8; font-size: 10px; letter-spacing: .04em; text-transform: uppercase; }
.qbGraphLegend { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 18px; padding: 8px 12px; border: 1px solid #273244; border-radius: 9px; background: #0d1119; color: #a9b1c1; font-size: 12px; }
.qbGraphLegendTitle { color: #e2e8f0; font-weight: 700; }
.qbGraphLegendItem { display: inline-flex; align-items: center; gap: 7px; white-space: nowrap; }
.qbGraphLegendNode { display: inline-block; width: 20px; height: 11px; border: 2px solid #64748b; border-radius: 3px; background: #151b29; }
.qbGraphLegendNode.is-root { border-style: dashed; border-color: #475569; background: #131926; }
.qbGraphLegendLine { display: inline-block; width: 24px; height: 0; border-top: 2px solid #94a3b8; }
.qbGraphLegendLine.is-related { border-top-width: 1px; border-top-style: dashed; opacity: .55; }
.qbGraphControls { gap: 10px 16px; padding: 10px 12px; margin: 0; border: 1px solid #273244; border-radius: 9px; background: #101520; }
.qbGraphControlsLabel { color: #e2e8f0; font-size: 12px; font-weight: 700; }
.qbGraphControlsSpacer { flex: 1 1 20px; }
.graphcontrols label { display:flex; align-items: center; gap: 8px; font-size: 14px; color: #a9b1c1; margin: 0; }
.graphcontrols input[type=checkbox] { min-width:auto; width: 16px; height: 16px; padding: 0; border-radius: 4px; }
.qbTraderNav { display:flex; align-items:center; gap: 12px; min-width: 0; padding: 9px 10px; border: 1px solid #303a4d; border-radius: 10px; background: #121722; }
.qbTraderNavLeading { display:flex; align-items:center; gap: 7px; flex: 0 0 auto; }
.qbTraderNavLabel { margin-right: 2px; color: #e2e8f0; font-size: 12px; font-weight: 700; white-space: nowrap; }
.qbTraderNavContext { min-width: 148px; margin-left: 3px; color: #94a3b8; font-size: 12px; white-space: nowrap; }
.qbTraderNavContext strong { color: #dbeafe; font-weight: 700; }
.qbTraderNavContext [data-qb-trader-context-position] { color: #64748b; }
.qbTraderNavListWrap { min-width: 0; flex: 1 1 auto; overflow: hidden; }
.qbTraderNavList { display:flex; align-items:center; gap: 8px; overflow-x: auto; scrollbar-width: thin; padding-bottom: 2px; }
.qbTraderNavButton { display: inline-flex; align-items: center; gap: 7px; flex: 0 0 auto; white-space: nowrap; }
.qbTraderNavStep { min-width: 0; padding-inline: 10px; }
.qbTraderNavCount { min-width: 18px; padding: 1px 5px; border-radius: 999px; background: #202938; color: #94a3b8; font-size: 10px; text-align: center; }
.qbTraderNavJump.is-active { border-color: #3b82f6; color: #dbeafe; background: #172554; }
.qbTraderNavJump.is-active .qbTraderNavCount { background: #1d4ed8; color: #eff6ff; }
.qbTraderNavButton:disabled { opacity: 0.45; cursor: default; }
.qbGraphViewportBar { display: flex; align-items: center; justify-content: space-between; gap: 16px; min-height: 44px; padding: 8px 12px; border-bottom: 1px solid #303a4d; background: #141a27; }
.qbGraphViewportContext { display: flex; align-items: baseline; gap: 7px; min-width: 0; }
.qbGraphViewportContext span { color: #778399; font-size: 10px; font-weight: 700; letter-spacing: .05em; text-transform: uppercase; }
.qbGraphViewportContext strong { overflow: hidden; color: #e2e8f0; font-size: 12px; text-overflow: ellipsis; white-space: nowrap; }
.qbGraphSelectionContext { justify-content: flex-end; }
.graphsvg { display:block; }
.graphnode { fill: #121622; stroke: #2a2f3a; stroke-width: 2; }
.graphcenterrail { stroke-width: 1.5; opacity: 0.22; stroke-dasharray: 5 10; }
.graphdivider { opacity: 0.18; }
.graphedge { stroke: var(--edge-default, #6b7280); stroke-width: 1.2; fill: none; opacity: 0.62; }
.graphedge.edge-backbone { stroke-width: 2.05; opacity: 0.96; }
.graphedge.edge-primary { stroke-width: 1.45; opacity: 0.82; }
.graphedge.edge-secondary { stroke-width: 1.15; opacity: 0.42; stroke-dasharray: 6 6; }
.graphedge.edge-cross { stroke-width: 1.05; opacity: 0.18; stroke-dasharray: 4 8; }
.graphedge.trader-prapor, .graphdivider.trader-prapor, .graphcenterrail.trader-prapor { stroke: #f97316; }
.graphedge.trader-therapist, .graphdivider.trader-therapist, .graphcenterrail.trader-therapist { stroke: #22c55e; }
.graphedge.trader-skier, .graphdivider.trader-skier, .graphcenterrail.trader-skier { stroke: #06b6d4; }
.graphedge.trader-peacekeeper, .graphdivider.trader-peacekeeper, .graphcenterrail.trader-peacekeeper { stroke: #3b82f6; }
.graphedge.trader-mechanic, .graphdivider.trader-mechanic, .graphcenterrail.trader-mechanic { stroke: #a855f7; }
.graphedge.trader-ragman, .graphdivider.trader-ragman, .graphcenterrail.trader-ragman { stroke: #ec4899; }
.graphedge.trader-jaeger, .graphdivider.trader-jaeger, .graphcenterrail.trader-jaeger { stroke: #eab308; }
.graphedge.trader-fence, .graphdivider.trader-fence, .graphcenterrail.trader-fence { stroke: #9ca3af; }
.graphedge.trader-lightkeeper, .graphdivider.trader-lightkeeper, .graphcenterrail.trader-lightkeeper { stroke: #14b8a6; }
.graphedge.trader-btr-driver, .graphdivider.trader-btr-driver, .graphcenterrail.trader-btr-driver { stroke: #ef4444; }
.graphedge.trader-ref, .graphdivider.trader-ref, .graphcenterrail.trader-ref { stroke: #84cc16; }
.graphlabel { fill: #e6e6e6; font-size: 12px; }
.graphmeta { fill: #a9b1c1; font-size: 11px; }
.graphtrader { fill: #c7d2fe; font-size: 16px; font-weight: 600; text-anchor: middle; }
.graphStatusBadgeRect { stroke-width: 1; }
.graphStatusBadgeText { font-size: 10px; font-weight: 700; text-anchor: middle; dominant-baseline: central; }
.graphStatusBadge.is-status-complete .graphStatusBadgeRect { fill: #052e16; stroke: #166534; }
.graphStatusBadge.is-status-complete .graphStatusBadgeText { fill: #86efac; }
.graphStatusBadge.is-status-active .graphStatusBadgeRect { fill: #422006; stroke: #a16207; }
.graphStatusBadge.is-status-active .graphStatusBadgeText { fill: #fef08a; }
.graphStatusBadge.is-status-inactive .graphStatusBadgeRect { fill: #111827; stroke: #4b5563; }
.graphStatusBadge.is-status-inactive .graphStatusBadgeText { fill: #d1d5db; }
.graphStatusBadge.is-status-failed .graphStatusBadgeRect { fill: #450a0a; stroke: #991b1b; }
.graphStatusBadge.is-status-failed .graphStatusBadgeText { fill: #fecaca; }
.graphEventBadgeRect { fill:#2e1065; stroke:#7c3aed; stroke-width:1; }
.graphEventBadgeText { fill:#ddd6fe; font-size:10px; font-weight:700; text-anchor:middle; dominant-baseline:central; }
.graphnodewrap { cursor: pointer; outline: none; }
.graphnodewrap:hover .graphnode { filter: brightness(1.03); }
.graphnodewrap.active .graphnode { stroke-width: 3; stroke: #3b82f6; }
.graphnodewrap:focus-visible .graphnode { stroke: #93c5fd; stroke-width: 3; }
.graphnodewrap.collector .graphnode { stroke-dasharray: 6 4; }
.graphnodewrap.node-backbone .graphnode { fill: #151b29; stroke: #64748b; }
.graphnodewrap.node-backbone .graphlabel { font-weight: 700; }
.graphnodewrap.node-chapter-root .graphnode { fill: #131926; stroke: #475569; stroke-dasharray: 5 3; }
.graphnodewrap.node-detached-root .graphnode { fill: #121622; stroke: #525f73; stroke-dasharray: 2 4; }
.graphnodewrap.node-branch .graphnode { fill: #121622; }
.graphnodewrap, .graphedge, .graphdivider, .graphcenterrail, .graphtrader { transition: opacity .15s ease, filter .15s ease; }
.graphnodewrap.is-lane-muted { opacity: .38; }
.graphedge.is-lane-muted { opacity: .16; }
.graphdivider.is-lane-muted, .graphcenterrail.is-lane-muted, .graphtrader.is-lane-muted { opacity: .08; }
.graphnodewrap.is-lane-focused { opacity: 1; }
.graphtrader.is-lane-focused { fill: #f8fafc; }
.qbGraphPane { display: grid; grid-template-columns: minmax(0, 1.75fr) minmax(340px, .9fr); gap: 14px; align-items: start; min-width: 0; }
.qbGraphInspectorToggle, .qbGraphCenterSelection { white-space: nowrap; }
.qbGraphCanvasCard, .qbGraphInspector { border: 1px solid #3b4558; border-radius: 12px; background: #121622; min-width: 0; }
.qbGraphCanvasCard { display: grid; grid-template-rows: auto minmax(0, 1fr); height: var(--qb-graph-surface-height); overflow: hidden; }
.qbGraphCanvasCard .graphwrap { height: auto; min-height: 0; border: 0; border-radius: 0 0 12px 12px; scrollbar-gutter: stable; }
.qbGraphInspector { position: sticky; top: calc(var(--qbhdr, 70px) + 10px); height: var(--qb-graph-surface-height); min-height: 0; overflow: hidden; }
.qbGraphInspector .qbQuestPaneInfoInner { height: 100%; max-height: none; overflow-y: auto; overflow-x: hidden; }
.qbGraphPane.qbGraphPaneCollapsed { grid-template-columns: 1fr; }
.qbGraphPane.qbGraphPaneCollapsed .qbGraphInspector { display: none; }
.qbQuestPaneDetailEmpty { display: block; }

.itemhdr { display:flex; flex-wrap:wrap; gap:6px; align-items:baseline; }
.itemhdr .itemname { font-weight: 600; }
.itemhdr .sep { color: #2a2f3a; }
""";
}
