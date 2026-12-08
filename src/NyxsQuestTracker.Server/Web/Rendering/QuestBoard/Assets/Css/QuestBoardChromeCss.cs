namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardChromeCss
{
    internal const string Value = """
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
.qbHeaderTop { display: grid; grid-template-columns: minmax(220px, 1fr) auto minmax(220px, 1fr); gap: 12px 18px; align-items: center; }
.qbHeaderPageTitle { margin: 0; color: #edf2f8; font-size: 22px; font-weight: 750; line-height: 1.2; text-align: center; }
.qbHeaderBalance { min-width: 220px; }

.qbProfileCard { justify-self: start; min-width: 220px; padding: 8px 10px; border: 1px solid #2a2f3a; border-radius: 12px; background: #0f1115; display: flex; flex-direction: column; gap: 4px; }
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
/* Keep table content covered until the first profile snapshot and visibility pass are complete. */
body.qb-prehide main { visibility: hidden; }
.qbInitialLoad {
  position: fixed;
  inset: var(--qbhdr, 70px) 0 0;
  z-index: 19;
  display: grid;
  place-items: start center;
  box-sizing: border-box;
  padding: clamp(28px, 8vh, 88px) var(--qb-page-pad-inline) 24px;
  background: #0f1115;
}
.qbInitialLoad[hidden], body:not(.qb-prehide) .qbInitialLoad { display: none; }
.qbInitialLoadCard {
  width: min(520px, 100%);
  box-sizing: border-box;
  display: flex;
  align-items: center;
  gap: 14px;
  padding: 16px 18px;
  border: 1px solid #2a2f3a;
  border-radius: 12px;
  background: #121622;
  box-shadow: 0 14px 36px rgb(0 0 0 / 0.28);
}
.qbInitialLoadSpinner {
  flex: 0 0 auto;
  width: 20px;
  height: 20px;
  box-sizing: border-box;
  border: 2px solid #334155;
  border-top-color: #60a5fa;
  border-radius: 50%;
  animation: qbInitialLoadSpin 0.8s linear infinite;
}
.qbInitialLoadCopy { min-width: 0; flex: 1 1 auto; display: flex; flex-direction: column; gap: 3px; }
.qbInitialLoadCopy strong { font-size: 15px; color: #e6e6e6; }
.qbInitialLoadCopy span { font-size: 13px; color: #a9b1c1; line-height: 1.35; }
.qbInitialLoadRetry { flex: 0 0 auto; white-space: nowrap; }
.qbInitialLoadRetry[hidden] { display: none; }
.qbInitialLoad.is-error .qbInitialLoadCard { border-color: #7f1d1d; }
.qbInitialLoad.is-error .qbInitialLoadSpinner {
  animation: none;
  border-color: #ef4444;
  position: relative;
}
.qbInitialLoad.is-error .qbInitialLoadSpinner::after {
  content: "!";
  position: absolute;
  inset: -2px;
  display: grid;
  place-items: center;
  color: #fecaca;
  font-size: 13px;
  font-weight: 700;
}
@keyframes qbInitialLoadSpin { to { transform: rotate(360deg); } }
@media (prefers-reduced-motion: reduce) {
  .qbInitialLoadSpinner { animation: none; border-top-color: #60a5fa; }
}
@media (max-width: 560px) {
  .qbInitialLoadCard { align-items: flex-start; flex-wrap: wrap; }
  .qbInitialLoadRetry { margin-left: 34px; }
}

form.filters { display: flex; flex-wrap: wrap; gap: 10px 14px; align-items: end; margin-top: 10px; }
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
.qbItemsUsageTable { min-width: 720px; }
.qbItemsUsageTable .qbItemCol-qty { width: 12%; }
.qbItemsUsageTable .qbItemCol-quest { width: 33%; }
.qbItemsUsageTable .qbItemCol-trader { width: 17%; }
.qbItemsUsageTable .qbItemCol-fir { width: 8%; }
.qbItemsUsageTable .qbItemCol-requirements { width: 30%; }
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
.qbModdedTag { display:inline-block; margin-left:6px; font-size:11px; padding: 1px 7px; border-radius:999px; border:1px solid #0d9488; color:#99f6e4; background:#134e4a; }
.qbQuestStatusBadge { margin-left: 6px; font-size: 11px; padding: 1px 7px; border-radius:999px; border: 1px solid #2a2f3a; }
.qbQuestStatusBadge.is-status-complete { color: #86efac; border-color: #166534; background: #052e16; }
.qbQuestStatusBadge.is-status-active { color: #fef08a; border-color: #a16207; background: #422006; }
.qbQuestStatusBadge.is-status-inactive { color: #d1d5db; border-color: #4b5563; background: #111827; }
.qbQuestStatusBadge.is-status-failed { color: #fecaca; border-color: #991b1b; background: #450a0a; }

.graphwrap { border: 1px solid #2a2f3a; border-radius: 12px; overflow: auto; background: #0b0d12; }
.graphnote { font-size: 14px; color: #a9b1c1; margin: 10px 0 10px 0; }

.graphcontrols { display:flex; flex-wrap:wrap; gap: 10px 16px; align-items: center; margin: 0 0 12px 0; }
""";
}
