namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardGunsmithCss
{
    internal const string Value = """
.qbGunsmithSummary{border:1px solid #3b4558;border-radius:12px;background:linear-gradient(135deg,rgba(35,28,51,.94),rgba(20,18,29,.96));padding:16px 18px;box-shadow:0 14px 30px rgba(0,0,0,.16)}
.qbGunsmithSummaryTop{display:flex;align-items:flex-start;justify-content:space-between;gap:18px}
.qbGunsmithSummaryTitle{font-size:18px;font-weight:800;color:#e5ecf5}
.qbGunsmithSummaryCount{font:800 20px/1 ui-monospace,SFMono-Regular,Consolas,monospace;color:#cfadff}
.qbGunsmithSummaryProgress{display:grid;grid-template-columns:minmax(0,1fr) 50px;align-items:center;gap:12px;margin-top:14px}
.qbGunsmithSummaryPercent{font:700 13px/1 ui-monospace,SFMono-Regular,Consolas,monospace;text-align:right;color:#a9b1c1}
.qbGunsmithPane{margin-top:16px}
.qbGunsmithRow.is-complete{border-color:rgba(83,205,130,.35);background:rgba(83,205,130,.06)}
.qbGunsmithObjectiveLine{grid-template-columns:20px 24px minmax(0,1fr)}
.qbGunsmithObjectiveNumber{font:700 12px/1.4 ui-monospace,SFMono-Regular,Consolas,monospace;color:#a9b1c1}
.qbGunsmithGuide{margin:10px 0 0 44px;padding:12px 14px;border:1px solid #31405a;border-radius:9px;background:#0b1019}
.qbGunsmithGuideTitle{margin:0 0 10px;font-size:14px;color:#c7d2fe}
.qbGunsmithSpecTable{width:min(100%,720px);border-collapse:collapse;font-size:13px}
.qbGunsmithSpecTable th,.qbGunsmithSpecTable td{padding:6px 10px;border-bottom:1px solid #253042;text-align:left;vertical-align:top}
.qbGunsmithSpecTable th{width:190px;color:#9cabc0;font-weight:500}
.qbGunsmithSpecTable td{color:#edf2f8;font-weight:650}
.qbGunsmithSpecTable tr:last-child th,.qbGunsmithSpecTable tr:last-child td{border-bottom:0}
.qbGunsmithWeapon th,.qbGunsmithWeapon td{padding-top:2px;padding-bottom:10px}
.qbGunsmithGuideNote{margin:11px 0 0;color:#77869b;font-size:11px;line-height:1.4}
@media(max-width:720px){.qbGunsmithSummary{padding:14px}.qbGunsmithSummaryTop{gap:10px}.qbGunsmithSummaryTitle{font-size:16px}}
@media(max-width:720px){.qbGunsmithGuide{margin-left:0}.qbGunsmithSpecTable th{width:42%}}
""";
}
