using NyxsQuestTracker.Server.Web.Rendering;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal sealed class QuestBoardFooterRenderer
{
    internal static void RenderDocumentEnd(HtmlWriter w)
    {
        w.Append("</body></html>");
    }

    internal static void RenderDocumentEnd(HtmlWriter w, RenderContext ctx)
        => RenderDocumentEnd(w);
}
