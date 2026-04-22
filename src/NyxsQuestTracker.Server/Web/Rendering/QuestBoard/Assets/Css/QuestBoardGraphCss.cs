namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

/// <summary>
/// Global graph view layout, navigation, and node styling.
/// </summary>
internal static class QuestBoardGraphCss
{
    internal const string Value = """
.graphcontrols label { display:flex; align-items: center; gap: 8px; font-size: 14px; color: #a9b1c1; margin: 0; }
.graphcontrols input[type=checkbox] { min-width:auto; width: 16px; height: 16px; padding: 0; border-radius: 4px; }
.qbTraderNav { display:flex; align-items:center; gap: 10px; min-width: 0; margin: 0 0 12px 0; }
.qbTraderNavLeading { display:flex; align-items:center; gap: 8px; flex: 0 0 auto; }
.qbTraderNavListWrap { min-width: 0; flex: 1 1 auto; overflow: hidden; }
.qbTraderNavList { display:flex; align-items:center; gap: 8px; overflow-x: auto; scrollbar-width: thin; padding-bottom: 2px; }
.qbTraderNavButton { flex: 0 0 auto; white-space: nowrap; }
.qbTraderNavDivider { flex: 0 0 auto; color: #4b5563; font-size: 14px; line-height: 1; user-select: none; }
.qbTraderNavJump.is-active { border-color: #3b82f6; color: #dbeafe; background: #172554; }
.qbTraderNavButton:disabled { opacity: 0.45; cursor: default; }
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
.graphnodewrap.collector .graphnode { stroke-dasharray: 6 4; }
.graphnodewrap.node-backbone .graphnode { fill: #151b29; stroke: #64748b; }
.graphnodewrap.node-backbone .graphlabel { font-weight: 700; }
.graphnodewrap.node-chapter-root .graphnode { fill: #131926; stroke: #475569; stroke-dasharray: 5 3; }
.graphnodewrap.node-detached-root .graphnode { fill: #121622; stroke: #525f73; stroke-dasharray: 2 4; }
.graphnodewrap.node-branch .graphnode { fill: #121622; }
.qbGraphPane { margin-top: 10px; display: grid; grid-template-columns: minmax(0, 2fr) minmax(360px, 1fr); gap: 16px; align-items: start; }
.qbGraphInspectorToggle { white-space: nowrap; margin-left: auto; }
.qbGraphCanvasCard, .qbGraphInspector { border: 1px solid #3b4558; border-radius: 12px; background: #121622; min-width: 0; }
.qbGraphCanvasCard { overflow: hidden; }
.qbGraphCanvasCard .graphwrap { border: 0; border-radius: 12px; height: calc(100dvh - var(--qbhdr, 70px) - 190px); min-height: 520px; }
.qbGraphInspector { min-height: 0; }
.qbGraphInspector .qbQuestPaneInfoInner { max-height: calc(100dvh - var(--qbhdr, 70px) - 190px); overflow-y: auto; overflow-x: hidden; }
.qbGraphPane.qbGraphPaneCollapsed { grid-template-columns: 1fr; }
.qbGraphPane.qbGraphPaneCollapsed .qbGraphInspector { display: none; }
.qbGraphPane.qbGraphPaneCollapsed .qbGraphCanvasCard .graphwrap { height: calc(100dvh - var(--qbhdr, 70px) - 150px); }
.qbQuestPaneDetailEmpty { display: block; }

.itemhdr { display:flex; flex-wrap:wrap; gap:6px; align-items:baseline; }
.itemhdr .itemname { font-weight: 600; }
.itemhdr .sep { color: #2a2f3a; }
""";
}
