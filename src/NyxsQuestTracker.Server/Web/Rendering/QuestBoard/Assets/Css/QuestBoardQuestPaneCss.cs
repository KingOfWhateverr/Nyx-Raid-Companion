namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardQuestPaneCss
{
    internal const string Value = """
/* Trader/Map quest pane layout */
.qbRaidPrepCard { margin-top: 10px; border: 1px solid #3b4558; border-radius: 12px; background: #121622; padding: 8px 12px; }
.qbRaidPrepSummary { cursor: pointer; display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px; font-weight: 600; font-size: 14px; color: #e5ecf5; }
.qbRaidPrepCounts { font-size: 12px; font-weight: 500; color: #a9b1c1; }
.qbRaidPrepGrid { margin-top: 10px; padding-top: 10px; border-top: 1px solid #253042; display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 10px; }
.qbRaidPrepSection { border: 1px solid #253042; border-radius: 8px; background: #0f1115; padding: 8px 10px; }
.qbRaidPrepSectionTitle { font-size: 12px; font-weight: 700; color: #c7d2fe; text-transform: uppercase; letter-spacing: 0.04em; margin-bottom: 6px; }
.qbRaidPrepList { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 4px; font-size: 13px; }
.qbRaidPrepItem { line-height: 1.4; }
.qbRaidPrepQty { font-weight: 700; color: #93c5fd; font-variant-numeric: tabular-nums; }
.qbRaidPrepBadge { display: inline-block; padding: 1px 6px; border: 1px solid #3b4558; border-radius: 999px; background: #111827; color: #cbd5e1; font-size: 11px; }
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
.qbQuestPaneDetailHeadingLine { display: flex; flex-wrap: wrap; align-items: baseline; gap: 8px 14px; }
.qbQuestPaneDetailTitle { display: flex; flex-wrap: wrap; gap: 6px; align-items: baseline; }
.qbQuestPaneDetailTitle .name { font-size: 18px; font-weight: 700; margin-right: 6px; }
.qbQuestPaneDetailMeta { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; margin-bottom: 10px; font-size: 13px; color: #a9b1c1; }
.qbQuestPaneDetailMetaInline { margin-bottom: 0; }
.qbQuestPaneDetailMeta .qbQuestStatusBadge { margin-left: 0; padding: 0; border: 0; background: transparent; font-size: 13px; }
.qbQuestPaneDetailQuestId { opacity: 0.8; }
.qbQuestPaneDetailDelay { color: #a9b1c1; }
.qbQuestPaneDetailHeader { display: flex; flex-direction: column; gap: 12px; position: sticky; top: calc(-1 * var(--qb-pane-detail-pad)); z-index: 2; margin: calc(-1 * var(--qb-pane-detail-pad)) calc(-1 * var(--qb-pane-detail-pad)) 0; padding: var(--qb-pane-detail-pad) var(--qb-pane-detail-pad) 12px; background: linear-gradient(180deg, #121622 0%, #121622 82%, rgba(18, 22, 34, 0.96) 100%); border-bottom: 1px solid #253042; }
.qbQuestPaneDetailBody { display: flex; flex-direction: column; gap: 12px; min-height: 0; padding-top: 2px; }
.qbQuestPaneDetailColumns { display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 10px; align-items: stretch; }
.qbQuestPaneDetailColumnsSingle { grid-template-columns: minmax(0, 1fr); }
.qbQuestPaneDetailColumns > .qbQuestPaneInfoSection { height: 100%; box-sizing: border-box; }
.qbQuestPaneFailConditionsWrap, .qbQuestPaneStartingItemsWrap { width: 100%; }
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
.qbQuestPaneFailRuleItem { display: block; padding: 8px; border: 1px solid #253042; border-radius: 8px; background: #0c1016; }
.qbQuestPaneFailBadge { font-weight: 700; letter-spacing: 0.02em; }
.qbQuestPaneFailBadgeTrigger { margin-right: 7px; border-color: #92400e; color: #fdba74; }
.qbQuestPaneFailRulePrimary { font-size: 13px; line-height: 1.45; color: #e5ecf5; }
.qbQuestPaneFailRuleMeta { margin-top: 4px; font-size: 11px; line-height: 1.35; color: #93a4b8; }
.qbQuestReference { color: #93c5fd; text-decoration: none; border-bottom: 1px dotted #60a5fa; }
.qbQuestReference:hover, .qbQuestReference:focus-visible { color: #dbeafe; border-bottom-style: solid; }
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
""";
}
