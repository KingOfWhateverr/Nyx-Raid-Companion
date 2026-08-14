namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardProgressQuestsCss
{
    internal const string Value = """
/* Progress view (Quests) */
.qbProgressSection { margin-top: 4px; }
.qbProgressGrid { display: grid; grid-template-columns: repeat(auto-fit, minmax(390px, 1fr)); gap: 10px; }
.qbProgressCard { display: flex; flex-direction: column; gap: 7px; padding: 11px 12px; border: 1px solid #2a2f3a; border-radius: 10px; background: #121622; color: inherit; text-decoration: none; }
.qbProgressCard:hover { border-color: #46536a; background: #151a27; text-decoration: none; }
.qbProgressCard:focus-visible { outline: 2px solid #60a5fa; outline-offset: 2px; }
.qbProgressCard.qbProgressLocked { opacity: 0.55; }
.qbProgressHeader { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 12px; align-items: center; }
.qbProgressTitle { display: flex; align-items: baseline; gap: 9px; }
.qbProgressUnlockRow { display: grid; grid-template-columns: auto minmax(140px, 1fr) auto auto; gap: 10px; align-items: center; min-width: 260px; }
.qbProgressBody { display: grid; grid-template-columns: 54px minmax(0, 1fr); gap: 10px; align-items: center; min-width: 0; }
.qbProgressMedia { display: flex; align-items: center; justify-content: center; }
.qbProgressAvatar { width: 54px; height: 54px; border-radius: 10px; object-fit: cover; background: #0f1115; border: 1px solid #2a2f3a; }
.qbProgressContent { display: flex; flex-direction: column; gap: 10px; }
.qbProgressName { font-size: 15px; font-weight: 650; }
.qbProgressMeta { font-size: 12px; color: #a9b1c1; }
.qbProgressLoyalty { color: #d8dee9; font-weight: 750; letter-spacing: .03em; }
.qbProgressLoyalty.is-max { color: #f4df9b; font-size: 17px; line-height: 1; text-shadow: 0 0 8px rgb(244 223 155 / .35); }
.qbProgressBarRow { display: grid; grid-template-columns: auto 1fr auto auto; gap: 10px; align-items: center; }
.qbProgressBarLabel { font-size: 14px; color: #a9b1c1; }
.qbProgressBar { height: 14px; background: #0f1115; border: 1px solid #2a2f3a; border-radius: 999px; overflow: hidden; }
.qbProgressUnlockBar { width: 25%; min-width: 140px; max-width: 220px; justify-self: start; }
.qbProgressBarFill { height: 100%; background: linear-gradient(90deg, #1f7a1f, #22c55e); width: 0; transition: width 0.3s ease; }
.qbProgressUnlockFill { background: linear-gradient(90deg, #2563eb, #38bdf8); }
.qbProgressPercent { font-weight: 600; font-size: 14px; }
.qbProgressCount { font-size: 12px; color: #a9b1c1; }
@media(max-width:620px){.qbProgressGrid{grid-template-columns:1fr}.qbProgressBody{grid-template-columns:44px minmax(0,1fr)}.qbProgressAvatar{width:44px;height:44px}.qbProgressUnlockRow{min-width:0;grid-template-columns:auto minmax(80px,1fr) auto}.qbProgressUnlockRow .qbProgressCount{display:none}}
""";
}
