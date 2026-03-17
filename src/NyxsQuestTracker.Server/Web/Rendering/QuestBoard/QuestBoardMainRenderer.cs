using System;
using System.Collections.Generic;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal sealed class QuestBoardMainRenderer
{

    internal static void RenderMain(StringBuilder sb, RenderContext ctx)
        => new QuestBoardMainRenderer().RenderMainCore(sb, ctx);

    private void RenderMainCore(StringBuilder sb, RenderContext ctx)
    {
        sb.Append("<main>");

        var view = ctx.View;
        var snapshot = ctx.Snapshot;
        var rows = ctx.Rows;

        if (string.Equals(view, "globalgraph", StringComparison.OrdinalIgnoreCase))
        {
            if (snapshot is null)
            {
                sb.Append("<p class=\"dim\">No snapshot available.</p>");
            }
            else
            {
                QuestBoardGlobalGraphViewRenderer.Render(sb, ctx);
            }
        }
        else if (string.Equals(view, "progress", StringComparison.OrdinalIgnoreCase))
        {
            var tab = ctx.ProgressTab ?? "items";

            if (string.Equals(tab, "items", StringComparison.OrdinalIgnoreCase))
            {
                QuestBoardItemsViewRenderer.Render(sb, ctx);
            }
            else if (string.Equals(tab, "quests", StringComparison.OrdinalIgnoreCase))
            {
                QuestBoardProgressQuestsViewRenderer.Render(sb, ctx);
            }
            else if (string.Equals(tab, "hideout", StringComparison.OrdinalIgnoreCase))
            {
                QuestBoardProgressHideoutViewRenderer.Render(sb, ctx);
            }
            else if (string.Equals(tab, "skills", StringComparison.OrdinalIgnoreCase))
            {
                QuestBoardProgressSkillsViewRenderer.Render(sb);
            }
            else if (string.Equals(tab, "gunsmith", StringComparison.OrdinalIgnoreCase))
            {
                QuestBoardProgressGunsmithViewRenderer.Render(sb);
            }
            else
            {
                sb.Append("<p class=\"dim\">Unknown progress tab.</p>");
            }
        }
        else if (string.Equals(view, "settings", StringComparison.OrdinalIgnoreCase))
        {
            QuestBoardSettingsViewRenderer.Render(sb, ctx);
        }
        else if (rows.Count == 0)
        {
            sb.Append("<p class=\"dim\">No objectives matched the current filters.</p>");
        }
        else if (string.Equals(view, "trader", StringComparison.OrdinalIgnoreCase))
        {
            QuestBoardByTraderViewRenderer.Render(sb, ctx);
        }
        else if (string.Equals(view, "name", StringComparison.OrdinalIgnoreCase))
        {
            QuestBoardByNameViewRenderer.Render(sb, ctx);
        }
        else
        {
            QuestBoardByMapViewRenderer.Render(sb, ctx);
        }

        sb.Append("</main>");
    }
}
