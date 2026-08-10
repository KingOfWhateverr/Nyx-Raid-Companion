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
.qbGunsmithPartTag{display:inline-flex;align-items:center;flex:0 0 auto;padding:2px 7px;border:1px solid rgba(178,124,255,.35);border-radius:999px;background:rgba(178,124,255,.12);font:700 10px/1.4 ui-monospace,SFMono-Regular,Consolas,monospace;letter-spacing:.02em;color:#cfadff}
.qbGunsmithRow.is-complete{border-color:rgba(83,205,130,.35);background:rgba(83,205,130,.06)}
.qbGunsmithObjectiveLine{grid-template-columns:20px 24px minmax(0,1fr)}
.qbGunsmithObjectiveNumber{font:700 12px/1.4 ui-monospace,SFMono-Regular,Consolas,monospace;color:#a9b1c1}
.qbGunsmithGuide{margin:10px 0 0 44px;padding:12px 14px;border:1px solid #31405a;border-radius:9px;background:#0b1019}
.qbGunsmithGuideTitle{margin:0 0 10px;font-size:14px;color:#c7d2fe}
.qbGunsmithWeapon{display:flex;align-items:baseline;justify-content:space-between;gap:14px;padding-bottom:9px;margin-bottom:8px;border-bottom:1px solid #253042;font-size:13px}
.qbGunsmithWeapon span,.qbGunsmithSpecList span{color:#9cabc0}
.qbGunsmithWeapon strong,.qbGunsmithSpecList strong{color:#edf2f8;font-weight:650;text-align:right}
.qbGunsmithSpecList{display:grid;grid-template-columns:repeat(auto-fit,minmax(210px,1fr));gap:7px 18px;list-style:none;margin:0;padding:0}
.qbGunsmithSpecList li{display:flex;align-items:baseline;justify-content:space-between;gap:12px;font-size:13px}
.qbGunsmithGuideNote{margin:11px 0 0;color:#77869b;font-size:11px;line-height:1.4}
@media(max-width:720px){.qbGunsmithSummary{padding:14px}.qbGunsmithSummaryTop{gap:10px}.qbGunsmithSummaryTitle{font-size:16px}}
@media(max-width:720px){.qbGunsmithGuide{margin-left:0}.qbGunsmithSpecList{grid-template-columns:1fr}.qbGunsmithWeapon{align-items:flex-start;flex-direction:column;gap:3px}.qbGunsmithWeapon strong,.qbGunsmithSpecList strong{text-align:left}}
""";
}
