namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardItemsPaneCss
{
    internal const string Value = """
.anyof-list { margin-top: 7px; display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 5px 16px; }
.anyof-item { color: #c3cad8; }

.qbItemProgressRow { margin-top: 8px; display: grid; grid-template-columns: minmax(120px, 1fr) auto auto; gap: 8px; align-items: center; }
.qbItemObjectiveProgress { margin-top: 0; min-width: 250px; }
.qbItemProgressBar { height: 10px; background: #0b0e14; border: 1px solid #2a3342; border-radius: 999px; overflow: hidden; }
.qbItemProgressFill { height: 100%; width: 0; background: linear-gradient(90deg, #2563eb, #38bdf8); transition: width 0.25s ease; }
.qbItemProgressMeta { display: flex; gap: 8px; align-items: center; }
.qbItemProgressPercent { font-size: 13px; font-weight: 600; color: #b7c1d4; }
.qbItemProgressCount { font-size: 13px; color: #8f9bb0; white-space: nowrap; }

.qbItemsLayout { margin-top: 14px; display: grid; grid-template-columns: minmax(330px, .82fr) minmax(560px, 1.6fr); gap: var(--qb-pane-gap); align-items: start; flex: 0 0 auto; min-height: 0; }
.qbItemsList, .qbItemsInfo { border: 1px solid #2a3342; border-radius: 12px; background: #121622; overflow: hidden; min-height: 0; display: flex; flex-direction: column; }
.qbItemsList { overflow: visible; }
.qbItemsInfo { position: sticky; top: var(--qb-pane-sticky-top); align-self: start; height: calc(100dvh - var(--qb-pane-sticky-top) - var(--qb-main-pad-block)); max-height: calc(100dvh - var(--qb-pane-sticky-top) - var(--qb-main-pad-block)); }
.qbItemsListHeader { padding: 12px 14px; border-bottom: 1px solid #2a3342; font-weight: 650; display: flex; justify-content: space-between; gap: 8px; flex: 0 0 auto; }
.qbItemsListCount { color: #8f9bb0; font-size: 13px; font-weight: 500; }
.qbItemsGroups { display: flex; flex-direction: column; overflow: visible; min-height: 0; }
.qbItemsCategory > h3 { margin: 0; padding: 8px 13px; border-bottom: 1px solid #2a3342; background: #171d2a; color: #aebbd0; font-size: 11px; letter-spacing: .06em; text-transform: uppercase; }
.qbItemsCategory + .qbItemsCategory > h3 { border-top: 1px solid #2a3342; }
.qbItemsCategoryRows { display: flex; flex-direction: column; }
.qbItemsGroupRow { padding: 12px 13px; border-bottom: 1px solid #202735; cursor: pointer; outline: none; }
.qbItemsGroupRow:hover { background: #101622; }
.qbItemsGroupRow:focus-visible { box-shadow: 0 0 0 2px #60a5fa inset; }
.qbItemsGroupRow.active { background: #0d2043; box-shadow: 3px 0 0 #3b82f6 inset; }
.qbItemsGroupTop { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 8px 10px; align-items: flex-start; }
.qbItemsGroupName { font-weight: 650; line-height: 1.35; }
.qbItemsGroupNumbers { margin-top: 8px; display: flex; flex-wrap: wrap; gap: 7px 16px; color: #93a0b5; font-size: 13px; }
.qbItemsGroupNumbers strong { color: #e4e9f2; font-variant-numeric: tabular-nums; }
.qbItemsInfoInner { padding: 17px; overflow-y: auto; min-height: 0; }
.qbItemsDetail { display: none; }
.qbItemsDetail.active { display: block; }
.qbItemsDetailTitle { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between; gap: 10px; margin-bottom: 13px; }
.qbItemsDetailTitle .name { font-size: 20px; font-weight: 700; line-height: 1.3; }
.qbItemsDetailSubtitle { margin-top: 4px; color: #9da9bb; font-size: 13px; }
.qbItemsChips { display: flex; flex-wrap: wrap; gap: 6px; justify-content: flex-end; }
.qbItemsChip { display: inline-flex; align-items: center; min-height: 23px; padding: 3px 8px; border: 1px solid #344052; border-radius: 999px; color: #b9c3d4; background: #111823; font-size: 12px; white-space: nowrap; }
.qbItemsChip.is-fir { border-color: #7a5b13; color: #f5cf68; background: #241d0d; }
.qbItemsFirCheck { min-height: 0; padding: 0; border: 0 !important; background: transparent !important; color: #f5c84c !important; font-size: 17px; font-weight: 800; }
.qbItemFirHead, .qbItemFirCell { text-align: center; }
.qbItemFirCell { color: #e9bd4d; font-weight: 700; }
.qbItemRequirementsCell { color: #b9c7d9; font-size: 12px; line-height: 1.35; }
""";
}
