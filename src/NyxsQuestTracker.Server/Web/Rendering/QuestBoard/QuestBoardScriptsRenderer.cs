using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal sealed class QuestBoardScriptsRenderer
{
    internal static void Render(HtmlWriter w)
    {
        QuestBoardInlineAssetRenderer.AppendScript(w, QuestBoardPreferenceScript.Value);
        QuestBoardInlineAssetRenderer.AppendScript(w, QuestBoardHeaderOffsetScript.Value);
        QuestBoardInlineAssetRenderer.AppendScript(w, QuestBoardLiveStateScript.Value);
    }

    internal static void Render(HtmlWriter w, RenderContext _)
    {
        Render(w);
    }
}
