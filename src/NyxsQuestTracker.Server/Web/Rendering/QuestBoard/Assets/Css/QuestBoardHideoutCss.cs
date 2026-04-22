namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

/// <summary>
/// Hideout progress layout and requirement styling.
/// </summary>
internal static class QuestBoardHideoutCss
{
    internal const string Value = """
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
/* Progress view (Hideout tweaks) */
.qbHideoutReq { display: block; padding: 10px 12px; border: 1px solid #3b4558; border-radius: 10px; background: #0f1115; }
.qbHideoutReqText { display: inline-flex; align-items: center; gap: 6px; font-size: 14px; }
.qbHideoutReq.is-met { border-color: #1f6f43; background: #0f1712; }
""";
}
