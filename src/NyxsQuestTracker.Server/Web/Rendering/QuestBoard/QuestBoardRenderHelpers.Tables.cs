using System;
using System.Text;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static partial class QuestBoardRenderHelpers
{
    internal static void AppendSectionHeader(StringBuilder sb, Func<string?, string> html, string title, int leafCount, bool isModded = false)
    {
        _ = leafCount;
        sb.Append("<section class=\"map\"")
            .Append(isModded ? " data-qb-modded=\"1\"" : string.Empty)
            .Append(">");
        sb.Append("<div class=\"maphdr\"><div class=\"name\">")
            .Append(html(title));
        if (isModded)
        {
            sb.Append(" <span class=\"qbModdedTag\">Modded</span>");
        }

        sb.Append("</div></div>");
    }

    internal static void AppendTableStart(StringBuilder sb, params string[] headers)
    {
        sb.Append("<table class=\"qbTable qbTable-cols")
            .Append(headers.Length)
            .Append("\">");

        AppendColumnGroup(sb, headers.Length);
        sb.Append("<thead><tr>");
        foreach (var h in headers)
        {
            var headerClass = ResolveHeaderClass(h);
            if (headerClass is null)
            {
                sb.Append("<th>");
            }
            else
            {
                sb.Append("<th class=\"").Append(headerClass).Append("\">");
            }

            sb.Append(h).Append("</th>");
        }

        sb.Append("</tr></thead><tbody>");
    }

    private static string? ResolveHeaderClass(string header)
    {
        if (string.Equals(header, "Quest ID", StringComparison.OrdinalIgnoreCase))
        {
            return "qbQuestIdCell";
        }

        if (string.Equals(header, "Condition ID", StringComparison.OrdinalIgnoreCase))
        {
            return "qbObjectiveIdCell";
        }

        return null;
    }

    private static void AppendColumnGroup(StringBuilder sb, int columnCount)
    {
        if (columnCount == 5)
        {
            sb.Append("<colgroup>");
            sb.Append("<col class=\"qbCol-spacer\">");
            sb.Append("<col class=\"qbCol-quest\">");
            sb.Append("<col class=\"qbCol-trader\">");
            sb.Append("<col class=\"qbCol-desc\">");
            sb.Append("<col class=\"qbCol-type\">");
            sb.Append("</colgroup>");
            return;
        }

        if (columnCount == 4)
        {
            sb.Append("<colgroup>");
            sb.Append("<col class=\"qbCol-map\">");
            sb.Append("<col class=\"qbCol-trader\">");
            sb.Append("<col class=\"qbCol-desc\">");
            sb.Append("<col class=\"qbCol-type\">");
            sb.Append("</colgroup>");
        }

        if (columnCount == 7)
        {
            sb.Append("<colgroup>");
            sb.Append("<col class=\"qbCol-spacer\">");
            sb.Append("<col class=\"qbCol-quest\">");
            sb.Append("<col class=\"qbCol-map\">");
            sb.Append("<col class=\"qbCol-desc\">");
            sb.Append("<col class=\"qbCol-type\">");
            sb.Append("<col class=\"qbCol-questid\">");
            sb.Append("<col class=\"qbCol-objid\">");
            sb.Append("</colgroup>");
        }
    }

    internal static void AppendObjectiveStateAndTextCell(
        StringBuilder sb,
        Func<string?, string> html,
        int depth,
        string? objectiveId,
        string? conditionText)
    {
        var indentPx = depth <= 0 ? 0 : depth * 18;
        sb.Append("<td><span class=\"qbObjState\" data-objective-id=\"")
            .Append(html(objectiveId ?? ""))
            .Append("\">·</span> ")
            .Append("<span style=\"margin-left:")
            .Append(indentPx)
            .Append("px\">")
            .Append("<span class=\"qbObjectiveQuantity\" data-objective-quantity=\"")
            .Append(html(objectiveId ?? ""))
            .Append("\"></span>")
            .Append(html(conditionText ?? "(No description)"))
            .Append("</span></td>");
    }

    internal static void AppendObjectiveStateAndTextCell(StringBuilder sb, Func<string?, string> html, Row r)
    {
        var indentPx = r.Depth <= 0 ? 0 : r.Depth * 18;

        sb.Append("<td><span class=\"qbObjState\" data-objective-id=\"")
            .Append(html(r.Objective.ObjectiveId ?? ""))
            .Append("\">·</span>");

        sb.Append(' ')
            .Append("<span style=\"margin-left:")
            .Append(indentPx)
            .Append("px\">");

        if (!string.IsNullOrWhiteSpace(r.ObjectiveNumber))
        {
            sb.Append("<span class=\"dim\">")
                .Append(r.ObjectiveNumber)
                .Append(".</span> ");
        }

        sb.Append("<span class=\"qbObjectiveQuantity\" data-objective-quantity=\"")
            .Append(html(r.Objective.ObjectiveId ?? ""))
            .Append("\"></span>");

        sb.Append(html(r.Objective.ConditionText ?? "(No description)"));

        if (r.IsOptional)
        {
            sb.Append(" <span class=\"badge\">Optional</span>");
        }

        sb.Append("</span>");
        sb.Append("</td>");
    }

    internal static void AppendTableEndAndSectionEnd(StringBuilder sb)
    {
        sb.Append("</tbody></table>");
        sb.Append("</section>");
    }
}
