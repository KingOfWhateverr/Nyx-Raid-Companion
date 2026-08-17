namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardResponsiveCss
{
    internal const string Value = """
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
  .qbHeaderTop { grid-template-columns: minmax(0, 1fr) auto; align-items: center; }
  .qbProfileCard { width: auto; min-width: 0; }
  .qbHeaderBalance { display: none; }
  .qbItemsLayout { grid-template-columns: 1fr; flex: 0 0 auto; }
  .qbItemsList, .qbItemsInfo { max-height: none; }
  .qbItemsInfo { position: static; top: auto; align-self: stretch; height: auto; }
  .qbItemsGroups, .qbItemsInfoInner { overflow: visible; }
  .qbQuestPane { grid-template-columns: 1fr; flex: 0 0 auto; }
  .qbQuestPaneInfo { position: static; top: auto; align-self: stretch; height: auto; max-height: none; }
  .qbQuestPaneRows, .qbQuestPaneInfoInner { overflow-y: visible; overflow-x: hidden; }
  .qbQuestPaneMetaPillRow, .qbQuestPaneMetaObjectives, .qbQuestPaneRowStatus { grid-column: 1; width: auto; justify-self: start; }
  .qbQuestPaneMetaObjectives { margin-right: 0; }
  .qbQuestPaneObjectiveLine { grid-template-columns: 1fr; gap: 4px; }
  .qbGraphExplorer { --qb-graph-surface-height: clamp(420px, 62dvh, 600px); }
  .qbGraphControlsSpacer { flex-basis: 100%; height: 0; }
  .qbGraphCanvasCard .graphwrap { height: auto; min-height: 0; max-height: none; }
  .qbGraphDialog, .qbGraphShortcutDialog { width: calc(100vw - 20px); max-height: calc(100dvh - 20px); }
  .qbGraphDialogSurface { max-height: calc(100dvh - 20px); }
  .qbProgressHeader { grid-template-columns: 1fr; align-items: flex-start; }
  .qbProgressUnlockRow { width: 100%; min-width: 0; }
  .qbProgressBody { grid-template-columns: 1fr; }
  .qbProgressMedia { justify-content: flex-start; }
  .qbProgressBarRow { grid-template-columns: auto 1fr; }
  .qbProgressPercent, .qbProgressCount { justify-self: end; }
}

@media (max-width: 560px) {
  .qbHeaderTop { grid-template-columns: 1fr; }
  .qbHeaderPageTitle { grid-row: 1; }
  .qbProfileCard { grid-row: 2; width: 100%; box-sizing: border-box; }
  .qbGraphToolbarDivider { flex-basis: 100%; width: auto; min-height: 1px; height: 1px; }
  .qbGraphZoomControls { order: 2; }
  .qbGraphViewportBar { align-items: flex-start; flex-direction: column; gap: 4px; }
  .qbGraphSelectionContext { justify-content: flex-start; }
  .qbGraphShortcutList > div { grid-template-columns: 1fr; gap: 5px; }
}
""";
}
