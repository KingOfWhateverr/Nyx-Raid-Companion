using System.Text;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardProgressSkillsViewRenderer
{
    internal static void Render(StringBuilder sb)
    {
        sb.Append("<section class=\"qbSkillsDashboard\">");
        sb.Append("<div id=\"qbSkillsGroups\" class=\"qbSkillsCards\" role=\"listbox\" aria-label=\"Skills with quest requirements\"><div class=\"dim\">Loading…</div></div>");
        sb.Append("<div class=\"qbSkillsInfo\"><div id=\"qbSkillsInfo\" class=\"qbSkillsInfoInner\"><section class=\"qbSkillsDetail active\"><div class=\"dim\">Select a skill.</div></section></div></div>");
        sb.Append("</section>");
    }
}
