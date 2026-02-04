using System;
using NyxsQuestTracker.Server.Web.Rendering;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal sealed class QuestBoardLayoutRenderer
{
    internal static void RenderDocumentStart(HtmlWriter w, string css, string bodyClass)
    {
        w.Append("<!doctype html><html lang=\"en\"><head>");
        w.Append("<meta charset=\"utf-8\"/>");
        w.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"/>");
        w.Append("<title>Nyx's Quest Tracker</title>");
        w.Append("<style>").Append(css).Append("</style>");

        w.Append("</head><body class=\"").AppendEscaped(bodyClass).Append("\">");
    }

    internal static void RenderDocumentStart(HtmlWriter w, RenderContext ctx)
    {
        var view = (ctx.View ?? string.Empty).Trim();

        var isTableView =
            view.Equals("trader", StringComparison.OrdinalIgnoreCase) ||
            view.Equals("map", StringComparison.OrdinalIgnoreCase) ||
            view.Equals("name", StringComparison.OrdinalIgnoreCase);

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
        w.Append("<style>").Append(ctx.Css).Append("</style>");

        w.Append("</head><body class=\"")
            .AppendEscaped(bodyClass)
            .Append("\" data-qb-view=\"")
            .AppendEscaped(view)
            .Append("\" data-qb-progress-tab=\"")
            .AppendEscaped(ctx.ProgressTab ?? "")
            .Append("\">");

        // Optional, query-driven render flags. Default (no flags) must remain byte-identical to the baseline output.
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
