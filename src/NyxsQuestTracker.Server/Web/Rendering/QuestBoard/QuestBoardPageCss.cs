namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static class QuestBoardPageCss
{
    internal static string Css => @"
:root {
  color-scheme: dark;
  --qb-page-pad-inline: 20px;
  --qb-main-pad-block: 12px;
  --qb-pane-gap: 16px;
  --qb-pane-list-min: 280px;
  --qb-pane-detail-min: 420px;
  --qb-pane-meta-width: 14.25rem;
  --qb-objective-status-width: 28px;
  --qb-objective-map-width: 170px;
  --qb-objective-qty-width: 86px;
  --qb-pick-width: 106px;
  --qb-pane-detail-pad: 14px;
  --qb-pane-sticky-top: calc(var(--qbhdr, 70px) + var(--qb-main-pad-block) + 8px);
  --qb-pick-padding: 9px;
  --qb-pick-image-size: 55px;
  --qb-map-pick-image-width: 88px;
  --qb-map-pick-image-height: 53px;
}
html { height: 100%; }
body {
  margin: 0;
  min-height: 100dvh;
  display: flex;
  flex-direction: column;
  font-family: system-ui, -apple-system, Segoe UI, Roboto, Helvetica, Arial, sans-serif;
  background: #0f1115;
  color: #e6e6e6;
}
a { color: #9ecbff; text-decoration: none; }
a:hover { text-decoration: underline; }
header { padding: 10px 16px 12px 16px; border-bottom: 1px solid #2a2f3a; background: #121622; position: sticky; top: 0; z-index: 20; flex: 0 0 auto; }

/* Unified header */
.qbHeaderTop { display: flex; flex-wrap: wrap; gap: 10px 14px; align-items: center; justify-content: space-between; }
.qbBrand { min-width: 0; display: flex; flex-direction: column; gap: 2px; }
.qbTitle { margin: 0; font-size: 20px; font-weight: 700; line-height: 1.1; letter-spacing: 0.01em; }
.qbSubtitle { font-size: 12px; color: #8f99ad; line-height: 1.2; }

.qbProfileCard { margin-left: auto; min-width: 220px; padding: 8px 10px; border: 1px solid #2a2f3a; border-radius: 12px; background: #0f1115; display: flex; flex-direction: column; gap: 4px; }
.qbProfileIdentity { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
.qbProfileName { font-size: 15px; font-weight: 700; line-height: 1.2; }
.qbProfileChip { display: inline-flex; align-items: center; border: 1px solid #334155; border-radius: 999px; padding: 1px 8px; font-size: 11px; color: #cbd5e1; background: #111827; }
.qbProfileMeta { font-size: 12px; color: #8f99ad; line-height: 1.2; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }

main {
  flex: 1 1 auto;
  min-height: 0;
  display: flex;
  flex-direction: column;
  box-sizing: border-box;
  padding: var(--qb-main-pad-block) var(--qb-page-pad-inline);
}
/* Prevent ""flash then disappear"" when table views apply client-side row/section hiding. */
body.qb-prehide main { visibility: hidden; }

form.filters { display: flex; flex-wrap: wrap; gap: 10px 14px; align-items: end; margin-top: 10px; }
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

.qbPickBar { width: 100%; display: flex; gap: 10px; overflow-x: auto; padding: 10px 0 2px 0; scrollbar-gutter: stable both-edges; }
.qbPick { flex: 0 0 auto; width: var(--qb-pick-width); border: 1px solid #2a2f3a; border-radius: 12px; background: #0f1115; text-decoration: none; padding: var(--qb-pick-padding); display: flex; flex-direction: column; align-items: center; gap: 6px; }
.qbPick:hover { border-color: #3b4252; text-decoration: none; }
.qbPick.active { border-color: #1d4ed8; box-shadow: 0 0 0 1px #1d4ed8 inset; }
.qbPickImg { width: var(--qb-pick-image-size); height: var(--qb-pick-image-size); border-radius: 12px; display:block; object-fit: cover; background: #0f1115; }
.qbPickBar[aria-label='Map filter'] .qbPickImg { width: var(--qb-map-pick-image-width); height: var(--qb-map-pick-image-height); border-radius: 10px; }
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
.qbItemCol-quest { width: 30%; }
.qbItemCol-trader { width: 16%; }
.qbItemCol-fir { width: 8%; }
.qbItemCol-progress { width: 34%; }
.qbCol-spacer { width: 14px; }
.qbCol-quest { width: 22%; }
.qbCol-map { width: 10%; }
.qbCol-trader { width: 9%; }
.qbCol-type { width: 10%; }
.qbCol-questid { width: 16%; }
.qbCol-objid { width: 16%; }
.qbCol-desc { width: auto; }
td { text-align: left; padding: 8px 8px; border-bottom: 1px solid #1f2430; vertical-align: top; }
th { text-align: left; padding: 8px 8px; border-bottom: 1px solid #1f2430; vertical-align: top; font-size: 14px; color: #a9b1c1; font-weight: 600; background: #0f1115; }
td { font-size: 15px; }
.badge { display:inline-block; font-size:13px; padding: 2px 8px; border-radius: 999px; border: 1px solid #2a2f3a; color:#a9b1c1; }
.mono { font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace; font-size: 16px; color: #c7d2fe; }
.dim { color:#a9b1c1; }

.qbObjState { display:inline-block; width: 1.2em; text-align: center; font-weight: 700; }
.qbObjState.is-complete { color: #22c55e; }
.qbObjState.is-inprogress { color: #eab308; }
.qbObjState.is-unknown { color: #9ca3af; }
.qbQuestPaneTitleText { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; }
.qbEventTag { display:inline-block; margin-left:6px; font-size:11px; padding: 1px 7px; border-radius:999px; border:1px solid #7c3aed; color:#ddd6fe; background:#2e1065; }
.qbQuestStatusBadge { margin-left: 6px; font-size: 11px; padding: 1px 7px; border-radius:999px; border: 1px solid #2a2f3a; }
.qbQuestStatusBadge.is-status-complete { color: #86efac; border-color: #166534; background: #052e16; }
.qbQuestStatusBadge.is-status-active { color: #fef08a; border-color: #a16207; background: #422006; }
.qbQuestStatusBadge.is-status-inactive { color: #d1d5db; border-color: #4b5563; background: #111827; }
.qbQuestStatusBadge.is-status-failed { color: #fecaca; border-color: #991b1b; background: #450a0a; }

.graphwrap { border: 1px solid #2a2f3a; border-radius: 12px; overflow: auto; background: #0b0d12; }
.graphnote { font-size: 14px; color: #a9b1c1; margin: 10px 0 10px 0; }

.graphcontrols { display:flex; flex-wrap:wrap; gap: 10px 16px; align-items: center; margin: 0 0 12px 0; }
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

.anyof-list { margin-top: 6px; display: grid; grid-auto-flow: column; grid-template-rows: repeat(4, auto); grid-auto-columns: minmax(260px, max-content); gap: 2px 20px; align-content: start; }
.anyof-item { color: #a9b1c1; }

.qbItemProgressRow { margin-top: 8px; display: grid; grid-template-columns: minmax(120px, 1fr) auto; gap: 8px; align-items: center; }
.qbItemObjectiveProgress { margin-top: 6px; }
.qbItemProgressBar { height: 10px; background: #0f1115; border: 1px solid #2a2f3a; border-radius: 999px; overflow: hidden; }
.qbItemProgressFill { height: 100%; width: 0; background: linear-gradient(90deg, #2563eb, #38bdf8); transition: width 0.3s ease; }
.qbItemProgressMeta { display: flex; gap: 8px; align-items: center; }
.qbItemProgressPercent { font-size: 15px; font-weight: 600; color: #a9b1c1; }
.qbItemProgressCount { font-size: 15px; color: #a9b1c1; }

.qbItemsLayout { margin-top: 10px; display: grid; grid-template-columns: minmax(var(--qb-pane-list-min), 1fr) minmax(var(--qb-pane-detail-min), 1.4fr); gap: var(--qb-pane-gap); align-items: stretch; flex: 1 1 auto; min-height: 0; }
.qbItemsList, .qbItemsInfo { border: 1px solid #2a2f3a; border-radius: 12px; background: #121622; overflow: hidden; min-height: 0; display: flex; flex-direction: column; }
.qbItemsListHeader { padding: 12px 14px; border-bottom: 1px solid #2a2f3a; font-weight: 600; display: flex; justify-content: space-between; gap: 8px; flex: 0 0 auto; }
.qbItemsGroups { display: flex; flex-direction: column; overflow-y: auto; overflow-x: hidden; min-height: 0; }
.qbItemsGroupRow { padding: 10px 12px; border-bottom: 1px solid #1f2430; cursor: pointer; }
.qbItemsGroupRow:hover { background: #0f1115; }
.qbItemsGroupRow.active { background: #0b1a3a; box-shadow: 0 0 0 1px #1d4ed8 inset; }
.qbItemsGroupTop { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 8px 10px; align-items: baseline; }
.qbItemsGroupName { font-weight: 600; }
.qbItemsGroupMeta { font-size: 15px; color: #a9b1c1; }
.qbItemsGroupCount, .qbItemsDetailCount { font-size: 15px; color: #a9b1c1; }
.qbItemsInfoInner { padding: 14px; overflow-y: auto; min-height: 0; }
.qbItemsDetail { display: none; }
.qbItemsDetail.active { display: block; }
.qbItemsDetailTitle { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 8px; margin-bottom: 10px; }
.qbItemsDetailTitle .name { font-size: 18px; font-weight: 700; }
.qbItemsDetailTopProgress { margin-bottom: 10px; }
.qbItemsDetailProgress { margin-top: 0; grid-template-columns: minmax(220px, 1fr) auto; }
.qbItemsDetailProgress .qbItemProgressBar { height: 14px; }
.qbItemsDetailProgress .qbItemProgressPercent { font-size: 16px; }
.qbItemsGroupRow .qbItemProgressRow { grid-template-columns: minmax(200px, 1fr) auto; }
.qbItemFirHead, .qbItemFirCell { text-align: center; }
.qbItemFirCell { color: #fbbf24; font-weight: 700; }

/* Trader/Map quest pane layout */
.qbQuestPane { margin-top: 10px; display: grid; grid-template-columns: minmax(var(--qb-pane-list-min), 1fr) minmax(var(--qb-pane-detail-min), 1.4fr); gap: var(--qb-pane-gap); align-items: stretch; flex: 1 1 auto; min-height: 0; }
.qbQuestPaneList, .qbQuestPaneInfo { border: 1px solid #3b4558; border-radius: 12px; background: #121622; min-height: 0; display: flex; flex-direction: column; }
.qbQuestPaneList { overflow: hidden; }
.qbQuestPaneInfo { overflow: hidden; position: sticky; top: var(--qb-pane-sticky-top); align-self: start; height: calc(100dvh - var(--qb-pane-sticky-top) - var(--qb-main-pad-block)); max-height: calc(100dvh - var(--qb-pane-sticky-top) - var(--qb-main-pad-block)); }
.qbQuestPaneListHeader { padding: 12px 14px; border-bottom: 2px solid #3b4558; font-weight: 600; flex: 0 0 auto; }
.qbQuestPaneRows { display: flex; flex-direction: column; overflow-y: auto; overflow-x: hidden; min-height: 0; }
.qbQuestPaneSectionHeader { position: sticky; top: 0; z-index: 1; padding: 8px 12px; border-top: 1px solid #344055; border-bottom: 1px solid #344055; background: #1a2233; color: #c7d2fe; font-size: 12px; font-weight: 700; letter-spacing: 0.04em; text-transform: uppercase; }
.qbQuestPaneRow { width: 100%; box-sizing: border-box; border: 0; border-bottom: 1px solid #344055; background: transparent; color: inherit; text-align: left; padding: 10px 12px; cursor: pointer; }
.qbQuestPaneRow:hover { background: #0f1115; }
.qbQuestPaneRow.active { background: #0b1a3a; box-shadow: 0 0 0 1px #1d4ed8 inset; }
.qbQuestPaneRowTop { display: grid; grid-template-columns: minmax(0, 1fr) var(--qb-pane-meta-width); align-items: start; column-gap: 12px; }
.qbQuestPaneRowMain { min-width: 0; flex: 1; display: flex; flex-direction: column; align-items: flex-start; gap: 4px; overflow: hidden; }
.qbQuestPaneRowTitle { display: flex; flex-wrap: wrap; align-items: baseline; gap: 8px; min-width: 0; }
.qbQuestPaneMinLevel { font-size: 13px; color: #a9b1c1; }
.qbQuestPaneRowStatus { grid-column: 2; margin-top: 4px; display: inline-flex; align-items: center; gap: 6px; white-space: nowrap; justify-self: end; }
.qbQuestPaneRowStatus .qbQuestStatusBadge { margin-left: 0; font-size: 12px; border: 0; background: transparent; padding: 0; }
.qbQuestPaneRowStatus .qbQuestStatusBadge.is-status-complete { color: #86efac; border: 0; background: transparent; }
.qbQuestPaneRowStatus .qbQuestStatusBadge.is-status-active { color: #fef08a; border: 0; background: transparent; }
.qbQuestPaneRowStatus .qbQuestStatusBadge.is-status-inactive { color: #d1d5db; border: 0; background: transparent; }
.qbQuestPaneRowStatus .qbQuestStatusBadge.is-status-failed { color: #fca5a5; border: 0; background: transparent; }
.qbQuestStatusDot { width: 8px; height: 8px; border-radius: 999px; display: inline-block; background: #6b7280; }
.qbQuestStatusDot.is-status-complete { background: #22c55e; }
.qbQuestStatusDot.is-status-active { background: #eab308; }
.qbQuestStatusDot.is-status-inactive { background: #9ca3af; }
.qbQuestStatusDot.is-status-failed { background: #ef4444; }
.qbQuestPaneRowMeta { font-size: 13px; color: #a9b1c1; display: flex; flex-direction: column; gap: 4px; }
.qbQuestPaneRowMetaTop { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
.qbQuestPaneRowMetaBottom { display: flex; align-items: center; gap: 10px; }
.qbQuestPaneMetaMap, .qbQuestPaneMetaTrader, .qbQuestPaneMetaLevel { white-space: nowrap; font-size: 12px; color: #a9b1c1; }
.qbQuestPaneMetaPillRow { grid-column: 2; width: var(--qb-pane-meta-width); display: inline-flex; gap: 8px; justify-content: flex-end; justify-self: end; align-items: center; align-content: flex-start; margin-bottom: 4px; flex-wrap: wrap; }
.qbQuestPaneMetaLevelLine { font-size: 12px; color: #a9b1c1; margin-top: -1px; }
.qbQuestPaneMetaPill { display: inline-flex; align-items: center; justify-content: center; min-height: 22px; padding: 4px 9px; border: 1px solid #3b4558; border-radius: 8px; background: #111827; font-size: 13px; line-height: 1; }
.qbQuestPaneMetaTrader.qbQuestPaneMetaPill { min-width: clamp(63px, 6vw, 84px); }
.qbQuestPaneMetaMap.qbQuestPaneMetaPill { min-width: clamp(78px, 8vw, 102px); }
.qbQuestPaneMetaObjectives { grid-column: 2; display: grid; grid-template-columns: repeat(10, 1.2em); gap: 2px 4px; width: var(--qb-pane-meta-width); align-items: center; justify-items: start; justify-self: end; }
.qbQuestPaneMetaObjectiveState { display: inline-block; width: 1.2em; text-align: center; }
.qbQuestPaneInfoInner { padding: var(--qb-pane-detail-pad); display: flex; flex: 1 1 auto; flex-direction: column; gap: 12px; overflow-y: auto; overflow-x: hidden; min-height: 0; scrollbar-gutter: stable; }
.qbQuestPaneDetail { display: none; min-height: 0; }
.qbQuestPaneDetail.active { display: flex; flex-direction: column; gap: 12px; min-height: 100%; }
.qbQuestPaneDetailTitle { display: flex; flex-wrap: wrap; gap: 6px; align-items: baseline; margin-bottom: 6px; }
.qbQuestPaneDetailTitle .name { font-size: 18px; font-weight: 700; margin-right: 6px; }
.qbQuestPaneDetailMeta { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; margin-bottom: 10px; font-size: 13px; color: #a9b1c1; }
.qbQuestPaneDetailMeta .qbQuestStatusBadge { margin-left: 0; padding: 0; border: 0; background: transparent; font-size: 13px; }
.qbQuestPaneDetailQuestId { opacity: 0.8; }
.qbQuestPaneDetailDelay { color: #a9b1c1; }
.qbQuestPaneDetailHeader { display: flex; flex-direction: column; gap: 12px; position: sticky; top: calc(-1 * var(--qb-pane-detail-pad)); z-index: 2; margin: calc(-1 * var(--qb-pane-detail-pad)) calc(-1 * var(--qb-pane-detail-pad)) 0; padding: var(--qb-pane-detail-pad) var(--qb-pane-detail-pad) 12px; background: linear-gradient(180deg, #121622 0%, #121622 82%, rgba(18, 22, 34, 0.96) 100%); border-bottom: 1px solid #253042; }
.qbQuestPaneDetailBody { display: flex; flex-direction: column; gap: 12px; min-height: 0; padding-top: 2px; }
.qbQuestPaneDetailColumns { display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 10px; align-items: stretch; }
.qbQuestPaneDetailColumns > .qbQuestPaneInfoSection { height: 100%; box-sizing: border-box; }
.qbQuestPaneInfoSection { border: 1px solid #3b4558; border-radius: 10px; background: #0f1115; padding: 9px 10px; }
.qbFamilyHidden { display: none !important; }
.qbQuestPaneRewardGroupTitle { margin: 10px 0 6px 0; font-size: 11px; font-weight: 600; color: #a9b1c1; text-transform: uppercase; letter-spacing: 0.04em; }
.qbQuestPaneInfoSectionTitle { margin: 0 0 8px 0; font-size: 13px; font-weight: 700; color: #c7d2fe; }
.qbQuestPaneInfoList { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 6px; }
.qbQuestPaneInfoItem { font-size: 13px; display: flex; flex-wrap: wrap; align-items: baseline; gap: 6px; }
.qbQuestPaneInfoBadge { display: inline-block; padding: 2px 6px; border: 1px solid #2f2f2f; border-radius: 999px; background: #111827; color: #d1d5db; font-size: 11px; }
.qbQuestPaneFailSection { display: flex; flex-direction: column; gap: 8px; }
.qbQuestPaneFailGroupTitle { margin: 2px 0 0 0; font-size: 11px; font-weight: 700; color: #a9b1c1; text-transform: uppercase; letter-spacing: 0.04em; }
.qbQuestPaneFailGroupList { gap: 8px; }
.qbQuestPaneFailRuleItem { display: flex; flex-direction: column; align-items: stretch; gap: 4px; padding: 8px; border: 1px solid #253042; border-radius: 8px; background: #0c1016; }
.qbQuestPaneFailRuleBadges { display: flex; flex-wrap: wrap; gap: 6px; }
.qbQuestPaneFailBadge { font-weight: 700; letter-spacing: 0.02em; }
.qbQuestPaneFailBadgeTrigger { border-color: #92400e; color: #fdba74; }
.qbQuestPaneFailBadgeEffect { border-color: #1d4ed8; color: #93c5fd; }
.qbQuestPaneFailRulePrimary { font-size: 13px; line-height: 1.45; color: #e5ecf5; }
.qbQuestPaneFailRuleMeta { font-size: 11px; line-height: 1.35; color: #93a4b8; }
.qbQuestPaneObjectiveSummary { margin: 0; font-size: 12px; color: #a9b1c1; font-variant-numeric: tabular-nums; }
.qbQuestPaneRewardItem { align-items: center; }
.qbQuestRewardBadge { display: inline-flex; align-items: center; justify-content: center; min-width: 56px; padding: 2px 8px; border: 1px solid #3b4558; border-radius: 8px; background: #111827; color: #dbe5f5; font-size: 11px; font-weight: 700; letter-spacing: 0.02em; }
.qbQuestRewardAmount { display: inline-block; min-width: 44px; text-align: right; font-variant-numeric: tabular-nums; }
.qbQuestRewardAmountInline { min-width: 20px; text-align: left; }
.qbQuestRewardLabel { flex: 1 1 auto; }
.qbQuestRewardLabelInline { flex: 0 1 auto; }
.qbRewardKind-Achievement .qbQuestRewardBadge { border-color: #4f46e5; color: #c7d2fe; }
.qbRewardKind-SpecialItem .qbQuestRewardBadge { border-color: #b91c1c; color: #fecaca; }
.qbRewardKind-TraderStandingPositive .qbQuestRewardBadge { border-color: #166534; color: #86efac; }
.qbRewardKind-TraderStandingNegative .qbQuestRewardBadge { border-color: #7f1d1d; color: #fca5a5; }
.qbRewardKind-Unlock .qbQuestRewardBadge { border-color: #1d4ed8; color: #93c5fd; }
.qbRewardKind-QuestUnlock .qbQuestRewardBadge { border-color: #c2410c; color: #fdba74; }
.qbRewardKind-TraderUnlock .qbQuestRewardBadge { border-color: #7c3aed; color: #ddd6fe; }
.qbRewardKind-Service .qbQuestRewardBadge { border-color: #0f766e; color: #99f6e4; }
.qbQuestPaneObjectiveDivider { margin-top: 8px; border-top: 1px solid #253042; }
.qbQuestPaneObjectiveList { display: flex; flex-direction: column; gap: 8px; }
.qbQuestPaneStartingItemsWrap { margin: 0; }
.qbQuestPaneRewardsWrap { margin-top: 0; }
.qbQuestPaneObjective { border: 1px solid #3b4558; border-radius: 10px; padding: 9px 10px; background: #0f1115; }
.qbQuestPaneObjective.qbQuestPaneObjectiveOffMap { opacity: 0.48; }
.qbQuestPaneObjectiveLine { display: grid; grid-template-columns: var(--qb-objective-status-width) minmax(120px, var(--qb-objective-map-width)) minmax(72px, var(--qb-objective-qty-width)) minmax(0, 1fr); gap: 8px; align-items: center; font-size: 14px; }
.qbQuestConditionStatus { color: #a9b1c1; font-size: 13px; display: inline-flex; justify-content: center; align-items: center; }
.qbObjectiveQuantity { display: inline-block; min-width: 86px; font-variant-numeric: tabular-nums; white-space: nowrap; }
.qbQuestConditionMap { color: #ffffff; font-size: 16px; line-height: 1.2; display: inline-flex; justify-content: center; align-items: center; text-align: center; padding: 2px 8px; border: 1px solid #3b4558; border-radius: 8px; background: #111827; }
.qbQuestConditionMapGroup { position: relative; display: inline-flex; justify-content: center; }
.qbQuestConditionMapMulti { cursor: default; }
.qbQuestConditionMapDropdown { display: none; position: absolute; top: calc(100% + 4px); left: 50%; transform: translateX(-50%); min-width: max-content; z-index: 9; padding: 6px; border: 1px solid #3b4558; border-radius: 8px; background: #0b1220; box-shadow: 0 8px 20px rgba(0, 0, 0, 0.4); }
.qbQuestConditionMapGroup:hover .qbQuestConditionMapDropdown, .qbQuestConditionMapGroup:focus-within .qbQuestConditionMapDropdown { display: flex; flex-direction: column; gap: 4px; }
.qbQuestConditionMapDropdownItem { font-size: 13px; color: #dbe5f5; white-space: nowrap; text-align: left; padding: 2px 4px; border-radius: 4px; }
.qbQuestConditionDesc { font-size: 15px; }


.qbCol-questid,
.qbCol-objid,
.qbQuestIdCell,
.qbObjectiveIdCell { display: none; }
body.qb-show-quest-ids .qbCol-questid,
body.qb-show-quest-ids .qbCol-objid { display: table-column; }
body.qb-show-quest-ids td.qbQuestIdCell,
body.qb-show-quest-ids th.qbQuestIdCell,
body.qb-show-quest-ids td.qbObjectiveIdCell,
body.qb-show-quest-ids th.qbObjectiveIdCell { display: table-cell; }
body.qb-show-quest-ids .qbQuestPaneDetailQuestId.qbQuestIdCell,
body.qb-show-quest-ids .qbQuestPaneObjectiveMeta .qbObjectiveIdCell { display: inline-block; }

body.qb-hide-quest-type[data-qb-view='map'] .qbCol-type,
body.qb-hide-quest-type[data-qb-view='trader'] .qbCol-type { display: none; }
body.qb-hide-quest-type[data-qb-view='map'] .qbTable-cols7 th:nth-child(5),
body.qb-hide-quest-type[data-qb-view='map'] .qbTable-cols7 td:nth-child(5),
body.qb-hide-quest-type[data-qb-view='trader'] .qbTable-cols7 th:nth-child(5),
body.qb-hide-quest-type[data-qb-view='trader'] .qbTable-cols7 td:nth-child(5) { display: none; }
body.qb-hide-quest-type[data-qb-view='map'] .qbQuestPaneObjective .qbQuestTypeCell,
body.qb-hide-quest-type[data-qb-view='trader'] .qbQuestPaneObjective .qbQuestTypeCell { display: none; }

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
@media (max-width: 1600px) {
  :root {
    --qb-page-pad-inline: 16px;
    --qb-pane-gap: 14px;
    --qb-pane-meta-width: 13.25rem;
    --qb-objective-map-width: 152px;
    --qb-objective-qty-width: 80px;
    --qb-pick-width: 98px;
    --qb-pick-image-size: 52px;
    --qb-map-pick-image-width: 78px;
    --qb-map-pick-image-height: 47px;
  }
}

@media (max-width: 1366px) {
  :root {
    --qb-page-pad-inline: 14px;
    --qb-pane-gap: 12px;
    --qb-pane-list-min: 260px;
    --qb-pane-detail-min: 360px;
    --qb-pane-meta-width: 11.75rem;
    --qb-objective-map-width: 136px;
    --qb-objective-qty-width: 72px;
    --qb-pick-width: 90px;
    --qb-pick-padding: 8px;
    --qb-pick-image-size: 46px;
    --qb-map-pick-image-width: 70px;
    --qb-map-pick-image-height: 42px;
    --qb-pane-detail-pad: 12px;
  }

  .qbPickLbl { font-size: 11px; }
  .qbQuestPaneRow { padding: 9px 10px; }
  .qbQuestPaneListHeader { padding-left: 12px; padding-right: 12px; }
  .qbQuestPaneDetailTitle .name { font-size: 17px; }
  .qbQuestConditionMap { font-size: 14px; }
  .qbQuestConditionDesc { font-size: 14px; }
}

@media (max-width: 1200px) {
  .qbQuestPaneMetaPill { min-height: 21px; padding: 4px 8px; }
  .qbQuestPaneMetaTrader.qbQuestPaneMetaPill { min-width: 66px; }
  .qbQuestPaneMetaMap.qbQuestPaneMetaPill { min-width: 84px; }
}

@media (max-width: 900px) {
  header { padding: 10px 12px 12px 12px; }
  .qbHeaderTop { align-items: stretch; }
  .qbBrand { width: 100%; }
  .qbProfileCard { margin-left: 0; width: 100%; min-width: 0; }
  .qbItemsLayout { grid-template-columns: 1fr; flex: 0 0 auto; }
  .qbItemsList, .qbItemsInfo { max-height: none; }
  .qbItemsGroups, .qbItemsInfoInner { overflow: visible; }
  .qbQuestPane { grid-template-columns: 1fr; flex: 0 0 auto; }
  .qbQuestPaneInfo { position: static; top: auto; align-self: stretch; height: auto; max-height: none; }
  .qbQuestPaneRows, .qbQuestPaneInfoInner { overflow-y: visible; overflow-x: hidden; }
  .qbQuestPaneMetaPillRow, .qbQuestPaneMetaObjectives, .qbQuestPaneRowStatus { grid-column: 1; width: auto; justify-self: start; }
  .qbQuestPaneMetaObjectives { margin-right: 0; }
  .qbQuestPaneObjectiveLine { grid-template-columns: 1fr; gap: 4px; }
  .qbTraderNav { flex-wrap: wrap; }
  .qbTraderNavListWrap { flex-basis: 100%; }
  .qbGraphPane { grid-template-columns: 1fr; }
  .qbGraphCanvasCard .graphwrap, .qbGraphInspector .qbQuestPaneInfoInner { height: auto; max-height: none; }
  .qbGraphPane.qbGraphPaneCollapsed .qbGraphCanvasCard .graphwrap { height: calc(100dvh - var(--qbhdr, 70px) - 150px); }
  .qbProgressHeader { grid-template-columns: 1fr; align-items: flex-start; }
  .qbProgressUnlockRow { width: 100%; min-width: 0; }
  .qbProgressBody { grid-template-columns: 1fr; }
  .qbProgressMedia { justify-content: flex-start; }
  .qbProgressBarRow { grid-template-columns: auto 1fr; }
  .qbProgressPercent, .qbProgressCount { justify-self: end; }
}

/* Progress view (Hideout) */
.qbHideoutLayout { margin-top: 10px; display: grid; grid-template-columns: minmax(var(--qb-pane-list-min), 1fr) minmax(var(--qb-pane-detail-min), 1.4fr); gap: var(--qb-pane-gap); align-items: stretch; flex: 1 1 auto; min-height: 0; }
.qbHideoutList, .qbHideoutInfo { border: 1px solid #2a2f3a; border-radius: 12px; background: #121622; overflow: hidden; min-height: 0; display: flex; flex-direction: column; }
.qbHideoutListHeader { padding: 12px 14px; border-bottom: 1px solid #2a2f3a; font-weight: 600; flex: 0 0 auto; }
.qbHideoutAreas { display: flex; flex-direction: column; overflow-y: auto; min-height: 0; }
.qbHideoutAreaRow { padding: 10px 12px; border-bottom: 1px solid #1f2430; cursor: pointer; }
.qbHideoutAreaRow:hover { background: #0f1115; }
.qbHideoutAreaRow.active { background: #0b1a3a; box-shadow: 0 0 0 1px #1d4ed8 inset; }
.qbHideoutAreaTop { display:flex; justify-content: space-between; gap: 10px; align-items: baseline; flex-wrap: wrap; }
.qbHideoutAreaName { font-weight: 600; }
.qbHideoutAreaMeta { font-size: 15px; color: #a9b1c1; }
.qbHideoutProgressRow { margin-top: 8px; display: grid; grid-template-columns: minmax(200px, 1fr) auto; gap: 8px; align-items: center; }
.qbHideoutBar { height: 10px; background: #0f1115; border: 1px solid #2a2f3a; border-radius: 999px; overflow: hidden; }
.qbHideoutFill { height: 100%; width: 0; background: linear-gradient(90deg, #2563eb, #38bdf8); transition: width 0.2s ease; }
.qbHideoutProgressPercent { font-size: 15px; font-weight: 600; color: #a9b1c1; }
.qbHideoutInfoInner { padding: 14px; display:flex; flex-direction: column; gap: 12px; overflow-y: auto; min-height: 0; }
.qbHideoutDetail { display: block; }
.qbHideoutInfoTitle { display:flex; flex-wrap: wrap; gap: 10px; align-items: baseline; }
.qbHideoutInfoTitle .name { font-size: 18px; font-weight: 700; }
.qbHideoutDetailProgress { margin-bottom: 10px; display: grid; grid-template-columns: minmax(220px, 1fr) auto; gap: 8px; align-items: center; }
.qbHideoutDetailProgress .qbHideoutBar { height: 14px; }
.qbHideoutDetailProgress .qbHideoutProgressPercent { font-size: 16px; }
.qbHideoutChip { display:inline-block; font-size: 12px; padding: 2px 8px; border-radius: 999px; border: 1px solid #2a2f3a; color: #a9b1c1; }
.qbHideoutChip.is-constructing { border-color: #a16207; color: #fef08a; background: #422006; }
.qbHideoutReqs { display:flex; flex-direction: column; gap: 6px; }
.qbHideoutReq { display:flex; justify-content: space-between; gap: 10px; align-items: baseline; padding: 8px 10px; border: 1px solid #2a2f3a; border-radius: 10px; background: #0f1115; }
.qbHideoutReq.is-met { border-color: #166534; background: #052e16; }
.qbHideoutReq .lhs { display:flex; flex-direction: column; gap: 2px; }
.qbHideoutStageList { display: flex; flex-direction: column; gap: 10px; }
.qbHideoutStage { border: 1px solid #2a2f3a; border-radius: 10px; background: #0f1115; padding: 10px; display: flex; flex-direction: column; gap: 8px; }
.qbHideoutStageHdr { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 8px; }
.qbHideoutStageTitle { font-weight: 600; }
.qbHideoutStageSection { display: flex; flex-direction: column; gap: 6px; }
.qbHideoutSectionTitle { font-size: 11px; letter-spacing: 0.04em; text-transform: uppercase; color: #a9b1c1; }
.qbHideoutReqText { display: inline-flex; align-items: center; gap: 6px; }
.qbHideoutFirCheck { color: #fbbf24; font-weight: 700; font-size: 12px; }
.qbHideoutReq .kind { font-size: 11px; color: #a9b1c1; }
.qbHideoutReq .text { font-size: 14px; }
.qbHideoutReq .rhs { font-size: 12px; color: #a9b1c1; white-space: nowrap; }
@media (max-width: 900px) {
  .qbHideoutLayout { grid-template-columns: 1fr; flex: 0 0 auto; }
  .qbHideoutList, .qbHideoutInfo { max-height: none; }
  .qbHideoutAreas, .qbHideoutInfoInner { overflow: visible; }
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
.qbAdvancedBox { margin-top: 10px; padding: 10px; border: 1px dashed #2a2f3a; border-radius: 10px; background: #0b0d12; display: none; }
.qbAdvancedBox.qb-advanced-open { display: block; }

/* Progress view (Items) */
.qbItemsToolbar { margin: 0 0 12px 0; display: flex; gap: 8px; }
.qbHidden { display: none !important; }
.qbCollectorGroup .qbItemsGroupName { color: #93c5fd; }

/* Progress view (Skills) */
.qbSkillsLayout { display: grid; grid-template-columns: minmax(280px, 420px) minmax(0, 1fr); gap: 14px; align-items: stretch; }
.qbSkillsList, .qbSkillsInfo { border: 1px solid #2a2f3a; border-radius: 12px; background: #121622; min-height: 0; display: flex; flex-direction: column; }
.qbSkillsListHeader { padding: 12px 14px; border-bottom: 2px solid #3b4558; font-weight: 600; flex: 0 0 auto; }
.qbSkillsGroups { display: flex; flex-direction: column; min-height: 0; overflow-y: auto; }
.qbSkillsGroupRow { border-bottom: 1px solid #344055; padding: 10px 12px; cursor: pointer; }
.qbSkillsGroupRow:hover { background: #0f1115; }
.qbSkillsGroupRow.active { background: #0b1a3a; box-shadow: 0 0 0 1px #1d4ed8 inset; }
.qbSkillsGroupTop { display: flex; align-items: baseline; justify-content: space-between; gap: 12px; }
.qbSkillsGroupName { font-weight: 600; }
.qbSkillsGroupMeta, .qbSkillsGroupSub, .qbSkillsQuestMeta { font-size: 13px; color: #a9b1c1; }
.qbSkillsInfoInner { padding: 14px; display: flex; flex-direction: column; gap: 12px; }
.qbSkillsDetailProgress { margin: 10px 0; display: grid; grid-template-columns: minmax(200px,1fr) auto; gap: 8px; align-items: center; }
.qbSkillsReqTable .qbItemProgressRow { min-width: 240px; }
.qbSkillsQuestName { font-weight: 600; }

/* Progress view (Hideout tweaks) */
.qbHideoutReq { display: block; padding: 10px 12px; border: 1px solid #3b4558; border-radius: 10px; background: #0f1115; }
.qbHideoutReqText { display: inline-flex; align-items: center; gap: 6px; font-size: 14px; }
.qbHideoutReq.is-met { border-color: #1f6f43; background: #0f1712; }


";
}
