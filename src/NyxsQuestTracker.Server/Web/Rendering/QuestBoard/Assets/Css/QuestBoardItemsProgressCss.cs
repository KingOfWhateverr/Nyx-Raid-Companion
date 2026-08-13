namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardItemsProgressCss
{
    internal const string Value = """
/* Progress view: required-item workspace */
.qbHidden { display: none !important; }
.qbItemsWorkspace { min-height: 0; display: flex; flex-direction: column; }
.qbItemsHeading { display: block; }
.qbItemsHeading h2 { margin: 0; }

.qbItemsToolbar { padding: 10px; border: 1px solid #293344; border-radius: 11px; background: #101520; display: flex; flex-wrap: wrap; gap: 10px 12px; align-items: end; }
.qbItemsFilterTitle { align-self: center; margin-right: 2px; color: #e2e8f0; font-size: 13px; font-weight: 700; }
.qbItemsToolbar label { min-width: 0; display: grid; gap: 5px; color: #98a4b8; font-size: 11px; font-weight: 650; letter-spacing: .02em; }
.qbItemsToolbar select { min-width: 175px; height: 36px; padding: 7px 9px; border: 1px solid #344053; border-radius: 8px; color: #e7ebf1; background: #0c1119; font: inherit; font-size: 13px; }
.qbItemsToolbar select:focus { outline: 2px solid #3b82f6; outline-offset: 1px; }
.qbItemsFilterToggle { min-height: 36px; padding: 0; display: flex !important; align-items: center; color: #c0c9d8 !important; white-space: nowrap; cursor: pointer; }
.qbItemsFilterToggle input { position: absolute; width: 1px; min-width: 0; height: 1px; padding: 0; opacity: 0; pointer-events: none; }
.qbItemsFilterToggle span { display: inline-flex; min-height: 36px; box-sizing: border-box; align-items: center; padding: 7px 11px; border: 1px solid #344053; border-radius: 8px; background: #0c1119; color: #b9c5d6; font-size: 13px; }
.qbItemsFilterToggle input:checked + span { border-color: #2563eb; background: #12316a; color: #eff6ff; box-shadow: 0 0 0 1px rgb(59 130 246 / .24) inset; }
.qbItemsFilterToggle input:focus-visible + span { outline: 2px solid #60a5fa; outline-offset: 2px; }
.qbItemsFilterToggle input:disabled + span { opacity: .45; cursor: not-allowed; }
.qbItemsSourceToggleGroup { min-width: 0; margin: 0; padding: 0; border: 0; display: inline-flex; align-items: flex-end; }
.qbItemsSourceToggleGroup legend { float: left; width: auto; margin: 0 7px 0 0; align-self: center; color: #98a4b8; font-size: 11px; font-weight: 650; }
.qbItemsSourceToggleGroup .qbItemsSourceToggle span { border-radius: 0; }
.qbItemsSourceToggleGroup .qbItemsSourceToggle:first-of-type span { border-radius: 8px 0 0 8px; }
.qbItemsSourceToggleGroup .qbItemsSourceToggle:last-of-type span { margin-left: -1px; border-radius: 0 8px 8px 0; }
.qbItemsTotals { margin-top: 10px; display: grid; grid-template-columns: repeat(4, minmax(130px, 1fr)); gap: 8px; }
.qbItemsTotal { padding: 9px 11px; border: 1px solid #293344; border-radius: 9px; background: #101520; display: flex; align-items: baseline; justify-content: space-between; gap: 10px; }
.qbItemsTotal span { color: #98a4b8; font-size: 12px; }
.qbItemsTotal strong { color: #edf2f8; font-size: 17px; font-variant-numeric: tabular-nums; }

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
.qbItemsUsageEmpty { padding: 18px; border: 1px dashed #354155; border-radius: 9px; color: #9aa7ba; text-align: center; }
.qbItemsTableWrap { margin-top: 16px; overflow-x: auto; }
.qbItemsQuestName { font-weight: 600; }

@media (max-width: 1250px) {
  .qbItemsToolbar { align-items: center; }
}

@media (max-width: 900px) {
  .qbItemsToolbar { align-items: center; }
  .qbItemsInventoryMetrics { grid-template-columns: 1fr 1fr; }
  .qbItemsInfoInner { padding: 13px; }
  .qbItemsTotals { grid-template-columns: 1fr 1fr; }
}

@media (max-width: 560px) {
  .qbItemsToolbar { align-items: stretch; flex-direction: column; }
  .qbItemsFilterTitle { align-self: flex-start; }
  .qbItemsToolbar select { width: 100%; }
  .qbItemsInventoryMetrics { grid-template-columns: 1fr; }
  .qbItemsTotals { grid-template-columns: 1fr; }
  .qbItemObjectiveProgress { min-width: 220px; }
}
""";
}
