using System;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal sealed class QuestBoardLayoutRenderer
{
    internal static void RenderDocumentStart(HtmlWriter w, RenderContext ctx)
    {
        var view = ctx.ViewSelection.CanonicalViewValue;
        var progressTab = ctx.ViewSelection.CanonicalProgressTabValue ?? string.Empty;

        var isTableView = ctx.ViewSelection.IsTableView;

        var bodyClass = ctx.BodyClass;
        if (isTableView)
        {
            bodyClass = string.IsNullOrWhiteSpace(bodyClass)
                ? "qb-prehide"
                : bodyClass + " qb-prehide";
        }

        w.Append("<!doctype html><html lang=\"en\"><head>");
        w.Append("<meta charset=\"utf-8\"/>");
        w.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"/>");
        w.Append("<title>Nyx's Quest Tracker</title>");
        w.Append("<link rel=\"stylesheet\" href=\"/questboard/css/site.css").Append(QuestBoardAssetVersion.Query).Append("\"/>");

        w.Append("</head><body class=\"")
            .AppendEscaped(bodyClass)
            .Append("\" data-qb-view=\"")
            .AppendEscaped(view)
            .Append("\" data-qb-progress-tab=\"")
            .AppendEscaped(progressTab)
            .Append("\">");

        if (isTableView)
        {
            w.Append("<div class=\"qbInitialLoad\" id=\"qbInitialLoad\" role=\"status\" aria-live=\"polite\" aria-atomic=\"true\">");
            w.Append("<div class=\"qbInitialLoadCard\">");
            w.Append("<span class=\"qbInitialLoadSpinner\" aria-hidden=\"true\"></span>");
            w.Append("<div class=\"qbInitialLoadCopy\"><strong id=\"qbInitialLoadTitle\">Loading quest status</strong>");
            w.Append("<span id=\"qbInitialLoadMessage\">Applying your profile and visibility filters…</span></div>");
            w.Append("<button type=\"button\" class=\"secondary qbInitialLoadRetry\" id=\"qbInitialLoadRetry\" hidden>Retry now</button>");
            w.Append("</div></div>");
        }

        // Optional, query-driven render flags.
        if (ctx.DenseMode)
        {
            w.Append("<style>");
            w.Append(".mode-dense .page{padding:10px;}");
            w.Append(".mode-dense .topbar{margin-bottom:10px;}");
            w.Append(".mode-dense table td,.mode-dense table th{padding:6px 8px;}");
            w.Append(".mode-dense .quest-node{padding:6px 8px;}");
            w.Append("</style>");
        }
    }
}
