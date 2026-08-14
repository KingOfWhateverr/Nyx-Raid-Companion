namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardHideoutCss
{
    internal const string Value = """
/* Progress view (Hideout) */
.qbHideoutDashboard { display: grid; gap: 14px; }
.qbHideoutAreaGrid { display: grid; grid-template-columns: repeat(auto-fit, minmax(190px, 1fr)); gap: 9px; }
.qbHideoutAreaCard { min-width: 0; overflow: hidden; padding: 12px; border: 1px solid #303a4d; border-radius: 10px; background: #121622; color: inherit; display: grid; gap: 9px; text-align: left; }
.qbHideoutAreaCard:hover { border-color: #46536a; background: #151a27; }
.qbHideoutAreaCard.active { border-color: #3b82f6; background: #102044; box-shadow: 0 0 0 1px rgb(59 130 246 / .28) inset; }
.qbHideoutAreaCard.is-constructing { border-color: #a16207; }
.qbHideoutAreaTop { min-width: 0; overflow: hidden; display:flex; justify-content: space-between; gap: 10px; align-items: baseline; }
.qbHideoutAreaTop strong { min-width: 0; flex: 1 1 auto; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.qbHideoutAreaTop > span { flex: 0 0 auto; color: #dbeafe; font-size: 11px; font-weight: 700; white-space: nowrap; }
.qbHideoutAreaFoot { color: #95a2b6; font-size: 11px; }
.qbHideoutBar { box-sizing: border-box; width: 100%; min-width: 0; height: 10px; background: #0f1115; border: 1px solid #2a2f3a; border-radius: 999px; overflow: hidden; }
.qbHideoutFill { display: block; height: 100%; width: 0; background: linear-gradient(90deg, #2563eb, #38bdf8); transition: width 0.2s ease; }
.qbHideoutProgressPercent { font-size: 15px; font-weight: 600; color: #a9b1c1; }
.qbHideoutInfo { border: 1px solid #303a4d; border-radius: 12px; background: #121622; overflow: hidden; }
.qbHideoutInfoInner { padding: 16px; }
.qbHideoutDetail { display: block; }
.qbHideoutInfoTitle { display:flex; flex-wrap: wrap; justify-content: space-between; gap: 10px; align-items: baseline; }
.qbHideoutInfoTitle .name { font-size: 18px; font-weight: 700; }
.qbHideoutDetailProgress { margin-bottom: 10px; display: grid; grid-template-columns: minmax(220px, 1fr) auto; gap: 8px; align-items: center; }
.qbHideoutDetailProgress .qbHideoutBar { height: 14px; }
.qbHideoutDetailProgress .qbHideoutProgressPercent { font-size: 16px; }
.qbHideoutChip { display:inline-block; font-size: 12px; padding: 2px 8px; border-radius: 999px; border: 1px solid #2a2f3a; color: #a9b1c1; }
.qbHideoutChip.is-constructing { border-color: #a16207; color: #fef08a; background: #422006; }
.qbHideoutFirCheck { color: #fbbf24; font-weight: 700; font-size: 12px; }
.qbHideoutTableWrap { margin-top: 14px; overflow-x: auto; }
.qbHideoutRequirementTable { min-width: 720px; }
.qbHideoutRequirementTable th:first-child { width: 16%; }
.qbHideoutRequirementTable th:nth-child(2) { width: 16%; }
.qbHideoutRequirementTable th:last-child { width: 14%; }
.qbHideoutRequirementTable tr.is-met td { background: rgb(5 46 22 / .2); }
.qbHideoutRequirementState { color: #fca5a5; font-size: 12px; font-weight: 700; }
.qbHideoutRequirementState.is-ready { color: #86efac; }
""";
}
