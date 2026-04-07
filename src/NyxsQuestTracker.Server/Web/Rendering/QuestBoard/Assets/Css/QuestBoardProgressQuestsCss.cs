namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

/// <summary>
/// Quest progress card layout styling.
/// </summary>
internal static class QuestBoardProgressQuestsCss
{
    internal const string Value = """
/* Progress view (Quests) */
.qbProgressSection { margin-top: 16px; }
.qbProgressGrid { display: flex; flex-direction: column; gap: 14px; }
.qbProgressCard { display: flex; flex-direction: column; gap: 12px; padding: 16px; border: 1px solid #2a2f3a; border-radius: 12px; background: #121622; }
.qbProgressCard.qbProgressLocked { opacity: 0.55; }
.qbProgressHeader { display: grid; grid-template-columns: 140px 1fr; column-gap: 18px; row-gap: 10px; align-items: center; }
.qbProgressTitle { display: flex; flex-direction: column; gap: 4px; }
.qbProgressUnlockRow { display: grid; grid-template-columns: auto minmax(140px, 1fr) auto auto; gap: 10px; align-items: center; min-width: 260px; }
.qbProgressBody { display: grid; grid-template-columns: 140px 1fr; gap: 18px; align-items: center; }
.qbProgressMedia { display: flex; align-items: center; justify-content: center; }
.qbProgressAvatar { width: 120px; height: 120px; border-radius: 16px; object-fit: cover; background: #0f1115; border: 1px solid #2a2f3a; }
.qbProgressContent { display: flex; flex-direction: column; gap: 10px; }
.qbProgressName { font-size: 18px; font-weight: 600; }
.qbProgressMeta { font-size: 14px; color: #a9b1c1; }
.qbProgressBarRow { display: grid; grid-template-columns: auto 1fr auto auto; gap: 10px; align-items: center; }
.qbProgressBarLabel { font-size: 14px; color: #a9b1c1; }
.qbProgressBar { height: 14px; background: #0f1115; border: 1px solid #2a2f3a; border-radius: 999px; overflow: hidden; }
.qbProgressUnlockBar { width: 25%; min-width: 140px; max-width: 220px; justify-self: start; }
.qbProgressBarFill { height: 100%; background: linear-gradient(90deg, #1f7a1f, #22c55e); width: 0; transition: width 0.3s ease; }
.qbProgressUnlockFill { background: linear-gradient(90deg, #2563eb, #38bdf8); }
.qbProgressPercent { font-weight: 600; font-size: 14px; }
.qbProgressCount { font-size: 12px; color: #a9b1c1; }
""";
}
