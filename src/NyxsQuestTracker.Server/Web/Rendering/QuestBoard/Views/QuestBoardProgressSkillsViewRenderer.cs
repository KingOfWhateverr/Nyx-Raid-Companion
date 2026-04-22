using System.Text;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardProgressSkillsViewRenderer
{
    internal static void Render(StringBuilder sb)
    {
        sb.Append("<h2>Skills</h2>");
        sb.Append("<div class=\"qbSkillsLayout\">");
        sb.Append("<div class=\"qbSkillsList\"><div class=\"qbSkillsListHeader\">Skills</div><div id=\"qbSkillsGroups\" class=\"qbSkillsGroups\"><div class=\"dim\">Loading…</div></div></div>");
        sb.Append("<div class=\"qbSkillsInfo\"><div id=\"qbSkillsInfo\" class=\"qbSkillsInfoInner\"><section class=\"qbSkillsDetail active\"><div class=\"dim\">Select a skill.</div></section></div></div>");
        sb.Append("</div>");
    }
}
