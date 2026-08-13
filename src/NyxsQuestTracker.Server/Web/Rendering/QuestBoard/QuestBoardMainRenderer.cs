using System.Text;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static class QuestBoardMainRenderer
{
    internal static void RenderContent(StringBuilder sb, RenderContext ctx)
    {
        var selection = ctx.ViewSelection;
        var snapshot = ctx.Snapshot;
        var rows = ctx.Rows;

        AppendPageHeading(sb, ctx);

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
                        QuestBoardProgressGunsmithViewRenderer.Render(sb, ctx);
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

    }

    private static void AppendPageHeading(StringBuilder sb, RenderContext ctx)
    {
        var title = ctx.ViewSelection.ViewKey switch
        {
            QuestBoardViewKey.Trader when !string.IsNullOrWhiteSpace(ctx.Trader)
                => ctx.TraderNameById.TryGetValue(ctx.Trader, out var traderName) ? traderName : "Quests by trader",
            QuestBoardViewKey.Trader => "Quests by trader",
            QuestBoardViewKey.Map when !string.IsNullOrWhiteSpace(ctx.Map)
                => QuestBoardRenderHelpers.GetMapBucketLabel(ctx.Map, ctx.MapDisplayName),
            QuestBoardViewKey.Map => "Quests by map",
            QuestBoardViewKey.GlobalGraph => "Quest Tree",
            QuestBoardViewKey.Name => "Quests by name",
            QuestBoardViewKey.Settings => "Settings",
            QuestBoardViewKey.Progress => ctx.ViewSelection.ProgressTabKey switch
            {
                QuestBoardProgressTabKey.Quests => "Traders",
                QuestBoardProgressTabKey.Skills => "Skills",
                QuestBoardProgressTabKey.Hideout => "Hideout",
                QuestBoardProgressTabKey.Gunsmith => "Gunsmith",
                _ => "Items"
            },
            _ => "Quest Board"
        };

        sb.Append("<h1 class=\"qbPageHeading\">").Append(ctx.Html(title)).Append("</h1>");
    }
}
