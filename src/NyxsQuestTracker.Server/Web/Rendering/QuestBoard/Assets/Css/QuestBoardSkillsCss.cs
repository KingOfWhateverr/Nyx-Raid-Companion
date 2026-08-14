namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardSkillsCss
{
    internal const string Value = """
/* Progress view (Skills) */
.qbSkillsDashboard { display: grid; gap: 14px; }
.qbSkillsCards { display: grid; grid-template-columns: repeat(auto-fit, minmax(210px, 1fr)); gap: 9px; }
.qbSkillsCard { min-width: 0; padding: 12px; border: 1px solid #303a4d; border-radius: 10px; background: #121622; color: inherit; display: grid; gap: 9px; text-align: left; }
.qbSkillsCard:hover { border-color: #46536a; background: #151a27; }
.qbSkillsCard.active { border-color: #3b82f6; background: #102044; box-shadow: 0 0 0 1px rgb(59 130 246 / .28) inset; }
.qbSkillsCardTop { display: flex; align-items: baseline; justify-content: space-between; gap: 10px; }
.qbSkillsCardTop strong { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.qbSkillsCardTop > span { color: #dbeafe; font-size: 12px; font-weight: 700; white-space: nowrap; }
.qbSkillsCardProgress { height: 6px; overflow: hidden; border-radius: 999px; background: #080b10; }
.qbSkillsCardFill { display: block; height: 100%; background: linear-gradient(90deg, #2563eb, #38bdf8); }
.qbSkillsCardMeta { color: #95a2b6; font-size: 11px; }
.qbSkillsInfo { border: 1px solid #303a4d; border-radius: 12px; background: #121622; overflow: hidden; }
.qbSkillsInfoInner { padding: 16px; }
.qbSkillsDetailTitle .name { font-size: 20px; font-weight: 750; }
.qbSkillsSummaryGrid { margin: 14px 0 10px; display: grid; grid-template-columns: repeat(4, minmax(120px, 1fr)); gap: 8px; }
.qbSkillsSummaryGrid > div { padding: 10px 12px; border: 1px solid #2b3547; border-radius: 9px; background: #0f141e; display: grid; gap: 4px; }
.qbSkillsSummaryGrid span { color: #909db1; font-size: 11px; }
.qbSkillsSummaryGrid strong { color: #edf2f8; font-size: 17px; }
.qbSkillsDetailProgress { margin: 10px 0 16px; display: grid; grid-template-columns: minmax(200px,1fr) auto; gap: 8px; align-items: center; }
.qbSkillsReqTable .qbItemProgressRow { min-width: 240px; }
.qbSkillsQuestName { display: flex; flex-wrap: wrap; align-items: center; gap: 5px 7px; font-weight: 600; }
@media(max-width:720px){.qbSkillsSummaryGrid{grid-template-columns:1fr 1fr}.qbSkillsReqTable{min-width:720px}}
""";
}
