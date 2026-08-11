namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardItemsProgressCss
{
    internal const string Value = """
/* Progress view: required-item workspace */
.qbHidden { display: none !important; }
.qbItemsWorkspace { min-height: 0; display: flex; flex-direction: column; }
.qbItemsHeading { display: flex; justify-content: space-between; align-items: flex-start; gap: 16px; }
.qbItemsHeading h2 { margin: 0; }
.qbItemsHeading p { margin: 5px 0 0; color: #98a4b8; }
.qbItemsSync { flex: 0 0 auto; min-height: 27px; padding: 5px 10px; border: 1px solid #313b4c; border-radius: 999px; color: #aab5c8; background: #101621; font-size: 12px; }
.qbItemsSync.is-ready { border-color: #235c49; color: #7dd3b0; background: #0d201a; }
.qbItemsSync.is-error { border-color: #7c3038; color: #f3a5ad; background: #261114; }

.qbItemsSummary { margin-top: 14px; display: grid; grid-template-columns: repeat(3, minmax(150px, 1fr)); gap: 9px; }
.qbItemsSummaryMetric { padding: 10px 12px; border: 1px solid #293344; border-radius: 10px; background: #101520; display: flex; align-items: baseline; justify-content: space-between; gap: 10px; }
.qbItemsSummaryMetric span { color: #96a2b5; font-size: 12px; }
.qbItemsSummaryMetric strong { color: #edf2f8; font-size: 18px; font-variant-numeric: tabular-nums; }

.qbItemsToolbar { margin-top: 10px; padding: 10px; border: 1px solid #293344; border-radius: 11px; background: #101520; display: grid; grid-template-columns: minmax(230px, 1.5fr) repeat(3, minmax(145px, .65fr)) auto; gap: 9px; align-items: end; }
.qbItemsToolbar label { min-width: 0; display: grid; gap: 5px; color: #98a4b8; font-size: 11px; font-weight: 650; letter-spacing: .02em; }
.qbItemsToolbar input[type="search"], .qbItemsToolbar select { width: 100%; min-width: 0; height: 36px; padding: 7px 9px; border: 1px solid #344053; border-radius: 8px; color: #e7ebf1; background: #0c1119; font: inherit; font-size: 13px; }
.qbItemsToolbar input[type="search"]:focus, .qbItemsToolbar select:focus { outline: 2px solid #3b82f6; outline-offset: 1px; }
.qbItemsNeededToggle { min-height: 36px; padding: 0 4px; display: flex !important; align-items: center; gap: 7px !important; color: #c0c9d8 !important; white-space: nowrap; }
.qbItemsNeededToggle input { width: 16px; min-width: 0; height: 16px; padding: 0; }

.qbItemsEmptyState { margin-top: 12px; padding: 25px; border: 1px dashed #354155; border-radius: 11px; display: grid; gap: 5px; place-items: center; color: #9aa7ba; text-align: center; }
.qbItemsEmptyState strong { color: #dbe2ed; }
.qbItemsEmptyState span { font-size: 13px; }

.qbItemInventoryProgress { margin-top: 9px; display: grid; grid-template-columns: minmax(120px, 1fr) 40px; gap: 8px; align-items: center; }
.qbItemInventoryProgress > span { color: #9aa7ba; font-size: 12px; font-variant-numeric: tabular-nums; text-align: right; }
.qbItemsGroupRow.is-ready .qbItemProgressFill, .qbItemsDetail.is-ready .qbItemProgressFill[data-qb-item-inventory-fill] { background: linear-gradient(90deg, #15845c, #34d399); }
.qbItemsGroupRow.is-ready [data-qb-item-remaining], .qbItemsDetail.is-ready [data-qb-item-metric="remaining"] { color: #6ee7b7; }

.qbItemsAccepted { margin-bottom: 14px; padding: 10px 12px; border: 1px solid #293344; border-radius: 9px; background: #0f141e; }
.qbItemsAccepted > strong { font-size: 12px; color: #9facbf; text-transform: uppercase; letter-spacing: .04em; }
.qbItemsInventoryMetrics { display: grid; grid-template-columns: repeat(auto-fit, minmax(105px, 1fr)); gap: 8px; }
.qbItemsInventoryMetric { padding: 10px; border: 1px solid #2b3547; border-radius: 9px; background: #0f141e; display: grid; gap: 5px; }
.qbItemsInventoryMetric span { color: #909db1; font-size: 11px; }
.qbItemsInventoryMetric strong { font-size: 18px; font-variant-numeric: tabular-nums; }
.qbItemsDetailInventoryBar { margin-top: 2px; }
.qbItemsDetailInventoryBar .qbItemProgressBar { height: 13px; }
.qbItemsInventoryHint { margin-top: 6px; color: #8996a9; font-size: 12px; }
.qbItemsUsageHeader { margin: 20px 0 7px; display: flex; align-items: baseline; justify-content: space-between; gap: 8px; }
.qbItemsUsageHeader h3 { margin: 0; font-size: 15px; }
.qbItemsUsageHeader span { color: #909db1; font-size: 12px; }
.qbItemsUsageEmpty { padding: 18px; border: 1px dashed #354155; border-radius: 9px; color: #9aa7ba; text-align: center; }
.qbItemsTableWrap { overflow-x: auto; }
.qbItemsQuestName { font-weight: 600; }

@media (max-width: 1250px) {
  .qbItemsToolbar { grid-template-columns: minmax(230px, 1fr) repeat(3, minmax(135px, .6fr)); }
  .qbItemsNeededToggle { grid-column: 1 / -1; }
}

@media (max-width: 900px) {
  .qbItemsHeading { flex-direction: column; }
  .qbItemsSummary { grid-template-columns: 1fr; }
  .qbItemsToolbar { grid-template-columns: 1fr 1fr; }
  .qbItemsSearch { grid-column: 1 / -1; }
  .qbItemsNeededToggle { grid-column: 1 / -1; }
  .qbItemsInventoryMetrics { grid-template-columns: 1fr 1fr; }
  .qbItemsInfoInner { padding: 13px; }
}

@media (max-width: 560px) {
  .qbItemsToolbar { grid-template-columns: 1fr; }
  .qbItemsSearch, .qbItemsNeededToggle { grid-column: auto; }
  .qbItemsInventoryMetrics { grid-template-columns: 1fr; }
  .qbItemObjectiveProgress { min-width: 220px; }
}
""";
}
