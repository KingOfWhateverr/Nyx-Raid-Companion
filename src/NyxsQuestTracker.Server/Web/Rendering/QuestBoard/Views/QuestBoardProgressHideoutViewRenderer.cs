using System.Text;

using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardProgressHideoutViewRenderer
{
    internal static void Render(StringBuilder sb, RenderContext ctx)
    {
        sb.Append("<h2>Hideout</h2>");
        sb.Append("<div class=\"qbHideoutLayout\">");

        // Left: list
        sb.Append("<div class=\"qbHideoutList\">");
        sb.Append("<div class=\"qbHideoutListHeader\">Areas</div>");
        sb.Append("<div id=\"qbHideoutAreas\" class=\"qbHideoutAreas\">");
        sb.Append("<div class=\"dim\">Loading…</div>");
        sb.Append("</div>");
        sb.Append("</div>");

        // Right: info
        sb.Append("<div class=\"qbHideoutInfo\">");
        sb.Append("<div id=\"qbHideoutInfo\" class=\"qbHideoutInfoInner\">");
        sb.Append("<section class=\"qbHideoutDetail active\">");
        sb.Append("<div class=\"dim\">Select an area.</div>");
        sb.Append("</section>");
        sb.Append("</div>");
        sb.Append("</div>");

        sb.Append("</div>");
    }
}
