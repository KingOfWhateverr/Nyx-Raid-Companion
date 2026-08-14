using System.Text;

using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardProgressHideoutViewRenderer
{
    internal static void Render(StringBuilder sb, RenderContext ctx)
    {
        sb.Append("<section class=\"qbHideoutDashboard\">");
        sb.Append("<div id=\"qbHideoutAreas\" class=\"qbHideoutAreaGrid\" role=\"listbox\" aria-label=\"Hideout areas\">");
        sb.Append("<div class=\"dim\">Loading…</div>");
        sb.Append("</div>");
        sb.Append("<div class=\"qbHideoutInfo\">");
        sb.Append("<div id=\"qbHideoutInfo\" class=\"qbHideoutInfoInner\">");
        sb.Append("<section class=\"qbHideoutDetail active\">");
        sb.Append("<div class=\"dim\">Select an area.</div>");
        sb.Append("</section>");
        sb.Append("</section>");
        sb.Append("</div>");

        sb.Append("</div>");
    }
}
