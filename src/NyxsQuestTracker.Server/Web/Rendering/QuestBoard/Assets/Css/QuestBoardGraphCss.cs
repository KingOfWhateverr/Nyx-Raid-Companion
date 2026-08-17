namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardGraphCss
{
    internal const string Value = """
.qbGraphExplorer { --qb-graph-surface-height: clamp(460px, 62dvh, 660px); display: flex; flex-direction: column; gap: 12px; min-width: 0; }
.qbGraphLegendTitle { color: #e2e8f0; font-weight: 700; }
.qbGraphLegendItem { display: inline-flex; align-items: center; gap: 7px; white-space: nowrap; }
.qbGraphLegendNode { display: inline-block; width: 20px; height: 11px; border: 2px solid #64748b; border-radius: 3px; background: #151b29; }
.qbGraphLegendNode.is-root { border-style: dashed; border-color: #475569; background: #131926; }
.qbGraphLegendLine { display: inline-block; width: 24px; height: 0; border-top: 2px solid #94a3b8; }
.qbGraphLegendLine.is-related { border-top-width: 1px; border-top-style: dashed; opacity: .55; }
.qbGraphControls { gap: 10px 16px; padding: 10px 12px; margin: 0; border: 1px solid #273244; border-radius: 9px; background: #101520; }
.qbGraphControlsLabel { color: #e2e8f0; font-size: 12px; font-weight: 700; }
.qbGraphToolbarDivider { align-self: stretch; width: 1px; min-height: 24px; background: #303a4d; }
.qbGraphControlsSpacer { flex: 1 1 20px; }
.qbGraphZoomControls { display: inline-flex; align-items: center; gap: 4px; }
.qbGraphZoomButton { width: 34px; min-width: 34px; padding-inline: 0; font-size: 18px; }
.qbGraphZoomLevel { min-width: 50px; color: #cbd5e1; font-variant-numeric: tabular-nums; text-align: center; }
.qbGraphFitButton, .qbGraphResetButton, .qbGraphShortcutsButton { white-space: nowrap; }
.qbVisuallyHidden { position: absolute !important; width: 1px !important; height: 1px !important; padding: 0 !important; margin: -1px !important; overflow: hidden !important; clip: rect(0, 0, 0, 0) !important; white-space: nowrap !important; border: 0 !important; }
.graphcontrols label { display:flex; align-items: center; gap: 8px; font-size: 14px; color: #a9b1c1; margin: 0; }
.graphcontrols input[type=checkbox] { min-width:auto; width: 16px; height: 16px; padding: 0; border-radius: 4px; }
.qbGraphViewportBar { display: flex; align-items: center; justify-content: space-between; gap: 16px; min-height: 44px; padding: 8px 12px; border-bottom: 1px solid #303a4d; background: #141a27; }
.qbGraphViewportContext { display: flex; align-items: baseline; gap: 7px; min-width: 0; }
.qbGraphViewportContext span { color: #778399; font-size: 10px; font-weight: 700; letter-spacing: .05em; text-transform: uppercase; }
.qbGraphViewportContext strong { overflow: hidden; color: #e2e8f0; font-size: 12px; text-overflow: ellipsis; white-space: nowrap; }
.qbGraphSelectionContext { justify-content: flex-end; }
.graphwrap { cursor: grab; overscroll-behavior: contain; }
.graphwrap.is-panning { cursor: grabbing; user-select: none; }
.graphsvg { display:block; transform-origin: 0 0; }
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
.qbGraphPane { min-width: 0; }
.qbGraphCenterSelection { white-space: nowrap; }
.qbGraphCanvasCard { border: 1px solid #3b4558; border-radius: 12px; background: #121622; min-width: 0; }
.qbGraphCanvasCard { display: grid; grid-template-rows: auto minmax(0, 1fr); height: var(--qb-graph-surface-height); overflow: hidden; }
.qbGraphCanvasCard .graphwrap { height: auto; min-height: 0; border: 0; border-radius: 0 0 12px 12px; scrollbar-gutter: stable; }
.qbGraphDialog, .qbGraphShortcutDialog { width: min(900px, calc(100vw - 32px)); max-width: 900px; max-height: min(90dvh, 960px); padding: 0; overflow: hidden; color: #e5e7eb; border: 1px solid #475569; border-radius: 14px; background: #121622; box-shadow: 0 24px 80px rgba(0, 0, 0, .68); }
.qbGraphShortcutDialog { width: min(620px, calc(100vw - 32px)); }
.qbGraphDialog::backdrop, .qbGraphShortcutDialog::backdrop { background: rgba(2, 6, 15, .76); backdrop-filter: blur(2px); }
.qbGraphDialog[open], .qbGraphShortcutDialog[open] { display: flex; }
.qbGraphDialogSurface { display: flex; flex: 1 1 auto; flex-direction: column; width: 100%; min-width: 0; min-height: 0; max-height: min(90dvh, 960px); }
.qbGraphDialogHeader { display: flex; align-items: center; justify-content: space-between; flex: 0 0 auto; min-height: 52px; padding: 10px 12px 10px 18px; border-bottom: 1px solid #303a4d; background: #141a27; }
.qbGraphDialogHeader h2 { margin: 0; color: #e2e8f0; font-size: 18px; }
.qbGraphDialogClose { display: grid; place-items: center; width: 36px; height: 36px; padding: 0; color: #dbeafe; border: 1px solid #3b4558; border-radius: 8px; background: #101520; font-size: 25px; line-height: 1; cursor: pointer; }
.qbGraphDialogClose:hover { border-color: #64748b; background: #1a2231; }
.qbGraphDialogClose:focus-visible { outline: 2px solid #93c5fd; outline-offset: 2px; }
.qbGraphDialog .qbGraphDialogContent { position: static; top: auto; display: flex; align-self: stretch; flex: 1 1 auto; width: 100%; height: auto; max-height: none; min-width: 0; min-height: 0; box-sizing: border-box; overflow: hidden; border: 0; border-radius: 0; }
.qbGraphDialogContent .qbQuestPaneInfoInner { align-self: stretch; flex: 1 1 auto; width: 100%; max-height: none; box-sizing: border-box; overflow-y: auto; overflow-x: hidden; }
.qbGraphShortcutList { display: grid; gap: 0; margin: 0; padding: 8px 18px 18px; overflow-y: auto; }
.qbGraphShortcutList > div { display: grid; grid-template-columns: minmax(150px, .65fr) 1fr; gap: 16px; padding: 10px 2px; border-bottom: 1px solid #273244; }
.qbGraphShortcutList > div:last-child { border-bottom: 0; }
.qbGraphShortcutList dt, .qbGraphShortcutList dd { margin: 0; }
.qbGraphShortcutList dd { color: #a9b1c1; }
.qbGraphShortcutList kbd { display: inline-block; min-width: 22px; padding: 2px 6px; color: #dbeafe; border: 1px solid #475569; border-radius: 5px; background: #0d121c; font: inherit; font-size: 12px; text-align: center; }
.qbQuestPaneDetailEmpty { display: block; }

.itemhdr { display:flex; flex-wrap:wrap; gap:6px; align-items:baseline; }
.itemhdr .itemname { font-weight: 600; }
.itemhdr .sep { color: #2a2f3a; }
""";
}
