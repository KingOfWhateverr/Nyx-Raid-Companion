namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardGunsmithCss
{
    internal const string Value = """
.qbGunsmithPane{margin-top:0}
.qbGunsmithRow.is-complete{border-color:rgba(83,205,130,.35);background:rgba(83,205,130,.06)}
.qbGunsmithObjectiveLine{grid-template-columns:20px 24px minmax(0,1fr)}
.qbGunsmithObjectiveNumber{font:700 12px/1.4 ui-monospace,SFMono-Regular,Consolas,monospace;color:#a9b1c1}
.qbGunsmithGuide{margin:10px 0 0 44px;padding:12px 14px;border:1px solid #31405a;border-radius:9px;background:#0b1019}
.qbGunsmithGuideTitle{margin:0 0 10px;font-size:14px;color:#c7d2fe}
.qbGunsmithSpecTable{width:100%;font-size:13px}
.qbGunsmithSpecTable th:first-child{width:35%}
.qbGunsmithSpecTable tbody td{color:#edf2f8;font-weight:650}
.qbGunsmithWeapon th,.qbGunsmithWeapon td{padding-top:2px;padding-bottom:10px}
@media(max-width:720px){.qbGunsmithGuide{margin-left:0}.qbGunsmithSpecTable th:first-child{width:42%}}
""";
}
