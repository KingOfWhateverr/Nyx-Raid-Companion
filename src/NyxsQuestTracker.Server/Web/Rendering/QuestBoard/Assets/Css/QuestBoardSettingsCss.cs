namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

/// <summary>
/// Settings view card and state styling.
/// </summary>
internal static class QuestBoardSettingsCss
{
    internal const string Value = """
/* Settings view */
.card { border: 1px solid #2a2f3a; border-radius: 12px; padding: 12px; background: #0f1115; }
.row { display:flex; flex-wrap:wrap; gap: 10px 18px; align-items: baseline; }
.row > div { min-width: 220px; }
.ok { color: #86efac; }
.warn { color: #fde68a; }
.err { color: #fca5a5; }
.qb-disabled { opacity: 0.45; }
/* Ensure labels also look disabled (Firefox does not always gray label text automatically). */
.qb-disabled input { opacity: 0.9; }
.qbAdvancedBox { margin-top: 10px; padding: 10px; border: 1px dashed #2a2f3a; border-radius: 10px; background: #0b0d12; display: none; }
.qbAdvancedBox.qb-advanced-open { display: block; }
""";
}
