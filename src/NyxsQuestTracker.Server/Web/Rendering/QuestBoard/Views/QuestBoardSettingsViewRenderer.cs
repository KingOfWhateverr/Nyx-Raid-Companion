using System;
using System.Text;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardSettingsViewRenderer
{
    internal static void Render(StringBuilder sb, RenderContext ctx)
    {
        if (ctx.IndexState is null)
        {
            sb.Append("<p class=\"dim\">Settings view requires IndexState.</p>");
            return;
        }

        var state = ctx.IndexState;

        var w = new HtmlWriter(sb);

        // Profile selection (server-side profiles; no client-side mod required).
        w.Append("<section class=\"card\" style=\"margin-top:12px;\">\n");
        w.Append("<h2 style=\"margin:0 0 10px 0; font-size:16px;\">Active profile</h2>");
        w.Append("<div class=\"row\">");
        w.Append("<div><label for=\"qbProfile\">Profile</label><select id=\"qbProfile\" style=\"width:100%;\"><option value=\"\">Loading…</option></select></div>");
        w.Append("<div><div class=\"mono\" id=\"qbProfilePreview\">—</div></div>");
        w.Append("</div>");
        w.Append("</section>");

        // Locale selection (detected options; only English is enabled for now).
        w.Append("<section class=\"card\" style=\"margin-top:12px;\">\n");
        w.Append("<h2 style=\"margin:0 0 10px 0; font-size:16px;\">Language</h2>");
        w.Append("<div class=\"row\">");
        w.Append("<div><label for=\"qbLocale\">Locale</label><select id=\"qbLocale\" style=\"width:100%;\"><option value=\"\">Loading…</option></select></div>");
        w.Append("</div>");
        w.Append("</section>");

        // Quest visibility
        w.Append("<section class=\"card\" style=\"margin-top:12px;\">\n");
        w.Append("<h2 style=\"margin:0 0 10px 0; font-size:16px;\">Quest visibility</h2>");
        w.Append("<div class=\"row\">");
        w.Append("<div><label class=\"qbToggle\" id=\"qbLblShowArenaQuests\"><input type=\"checkbox\" id=\"qbShowArenaQuests\"/> Show Arena quests</label></div>");
        w.Append("<div><label class=\"qbToggle\" id=\"qbLblShowChristmasEvents\"><input type=\"checkbox\" id=\"qbShowChristmasEvents\"/> Show Christmas event quests</label></div>");
        w.Append("<div><label class=\"qbToggle\" id=\"qbLblShowHalloweenEvents\"><input type=\"checkbox\" id=\"qbShowHalloweenEvents\"/> Show Halloween event quests</label></div>");
        w.Append("<div><label class=\"qbToggle\" id=\"qbLblShowMortarStrikesEvents\"><input type=\"checkbox\" id=\"qbShowMortarStrikesEvents\"/> Show Mortar Strikes event quests</label></div>");
        w.Append("<div><label class=\"qbToggle\" id=\"qbLblShowAllEvents\"><input type=\"checkbox\" id=\"qbShowAllEvents\"/> Misc Event Quests</label></div>");
        w.Append("</div>");
        w.Append("</section>");
        // Advanced settings
        w.Append("<section class=\"card\" style=\"margin-top:12px;\">\n");
        w.Append("<h2 style=\"margin:0 0 10px 0; font-size:16px;\">Advanced settings</h2>");
        w.Append("<div class=\"row\">");
        w.Append("<div><label class=\"qbToggle\"><input type=\"checkbox\" id=\"qbToggleAdvanced\"/> Show advanced settings</label></div>");
        w.Append("</div>");
        w.Append("<div id=\"qbAdvancedBox\" class=\"qbAdvancedBox\">");
        w.Append("<div class=\"row\" style=\"margin-top:10px;\">");
        w.Append("<div><label class=\"qbToggle\"><input type=\"checkbox\" id=\"qbShowQuestIds\"/> Display quest IDs</label></div>");
        w.Append("<div><label class=\"qbToggle\"><input type=\"checkbox\" id=\"qbShowQuestType\"/> Show quest type column</label></div>");
        w.Append("<div><label class=\"qbToggle\"><input type=\"checkbox\" id=\"qbShowOppositeSideQuests\"/> Show opposite-side quests</label></div>");
        w.Append("</div>");
        w.Append("<section class=\"card\" style=\"margin-top:10px;\">\n");
        w.Append("<h3 style=\"margin:0 0 10px 0; font-size:14px;\">Index status</h3>");
        w.Append("<div class=\"row\">");
        w.Append("<div><label>State</label><div class=\"mono\" id=\"qbState\">").AppendEscaped(state.State).Append("</div></div>");
        w.Append("<div><label>StartedUtc</label><div class=\"mono\" id=\"qbStarted\">").AppendEscaped(state.StartedUtc ?? "").Append("</div></div>");
        w.Append("<div><label>CompletedUtc</label><div class=\"mono\" id=\"qbCompleted\">").AppendEscaped(state.CompletedUtc ?? "").Append("</div></div>");
        w.Append("</div>");
        w.Append("<div style=\"margin-top:10px;\"><label>LastError</label><div class=\"mono\" id=\"qbError\">").AppendEscaped(state.LastError ?? "").Append("</div></div>");
        w.Append("<div style=\"margin-top:14px; display:flex; gap:10px; flex-wrap:wrap;\">\n");
        w.Append("<button type=\"button\" id=\"qbRebuild\">Rebuild index</button>\n");
        w.Append("<button type=\"button\" class=\"secondary\" id=\"qbRefresh\">Refresh status</button>\n");
        w.Append("</div>\n");
        w.Append("</section>");
        w.Append("</div>");
        w.Append("</section>");
        QuestBoardInlineAssetRenderer.AppendScript(w, QuestBoardSettingsScript.Value);
    }
}
