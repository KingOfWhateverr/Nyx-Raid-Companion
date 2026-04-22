namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

/// <summary>
/// Skills progress layout and detail styling.
/// </summary>
internal static class QuestBoardSkillsCss
{
    internal const string Value = """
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
""";
}
