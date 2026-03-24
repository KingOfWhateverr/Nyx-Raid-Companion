using System.Text;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal sealed class QuestBoardMainRenderer
{
    internal static void RenderMain(StringBuilder sb, RenderContext ctx)
        => new QuestBoardMainRenderer().RenderMainCore(sb, ctx);

    private void RenderMainCore(StringBuilder sb, RenderContext ctx)
    {
        sb.Append("<main>");

        var selection = ctx.ViewSelection;
        var snapshot = ctx.Snapshot;
        var rows = ctx.Rows;

        switch (selection.ViewKey)
        {
            case QuestBoardViewKey.GlobalGraph:
                if (snapshot is null)
                {
                    sb.Append("<p class=\"dim\">No snapshot available.</p>");
                }
                else
                {
                    QuestBoardGlobalGraphViewRenderer.Render(sb, ctx);
                }

                break;

            case QuestBoardViewKey.Progress:
                switch (selection.ProgressTabKey)
                {
                    case QuestBoardProgressTabKey.Items:
                        QuestBoardItemsViewRenderer.Render(sb, ctx);
                        break;
                    case QuestBoardProgressTabKey.Quests:
                        QuestBoardProgressQuestsViewRenderer.Render(sb, ctx);
                        break;
                    case QuestBoardProgressTabKey.Hideout:
                        QuestBoardProgressHideoutViewRenderer.Render(sb, ctx);
                        break;
                    case QuestBoardProgressTabKey.Skills:
                        QuestBoardProgressSkillsViewRenderer.Render(sb);
                        break;
                    case QuestBoardProgressTabKey.Gunsmith:
                        QuestBoardProgressGunsmithViewRenderer.Render(sb);
                        break;
                    default:
                        sb.Append("<p class=\"dim\">Unknown progress tab.</p>");
                        break;
                }

                break;

            case QuestBoardViewKey.Settings:
                QuestBoardSettingsViewRenderer.Render(sb, ctx);
                break;

            case QuestBoardViewKey.Trader:
                if (rows.Count == 0)
                {
                    sb.Append("<p class=\"dim\">No objectives matched the current filters.</p>");
                }
                else
                {
                    QuestBoardByTraderViewRenderer.Render(sb, ctx);
                }

                break;

            case QuestBoardViewKey.Name:
                if (rows.Count == 0)
                {
                    sb.Append("<p class=\"dim\">No objectives matched the current filters.</p>");
                }
                else
                {
                    QuestBoardByNameViewRenderer.Render(sb, ctx);
                }

                break;

            case QuestBoardViewKey.Map:
            default:
                if (rows.Count == 0)
                {
                    sb.Append("<p class=\"dim\">No objectives matched the current filters.</p>");
                }
                else
                {
                    QuestBoardByMapViewRenderer.Render(sb, ctx);
                }

                break;
        }

        sb.Append("</main>");
    }
}
