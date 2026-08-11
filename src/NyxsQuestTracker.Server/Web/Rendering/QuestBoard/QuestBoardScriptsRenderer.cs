using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal sealed class QuestBoardScriptsRenderer
{
    internal static void Render(HtmlWriter w)
    {
        QuestBoardInlineAssetRenderer.AppendScriptReference(w, "/questboard/js/preference.js");
        QuestBoardInlineAssetRenderer.AppendScriptReference(w, "/questboard/js/header-offset.js");
        QuestBoardInlineAssetRenderer.AppendScriptReference(w, "/questboard/js/items-allocation.js");
        QuestBoardInlineAssetRenderer.AppendScriptReference(w, "/questboard/js/live-state.js");
    }

    internal static void Render(HtmlWriter w, RenderContext _)
    {
        Render(w);
    }
}
