
using System.Text;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardProgressGunsmithViewRenderer
{
    internal static void Render(StringBuilder sb)
    {
        sb.Append("<h2>Gunsmith</h2>");
        sb.Append("<div class=\"qbProgressPlaceholder\">");
        sb.Append("<div class=\"dim\">Gunsmith progress tracking – WIP</div>");
        sb.Append("</div>");
    }
}
