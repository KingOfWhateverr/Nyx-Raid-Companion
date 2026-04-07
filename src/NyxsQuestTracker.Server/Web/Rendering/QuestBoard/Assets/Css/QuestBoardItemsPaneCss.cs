namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

/// <summary>
/// Shared item progress and item details pane styling.
/// </summary>
internal static class QuestBoardItemsPaneCss
{
    internal const string Value = """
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
""";
}
