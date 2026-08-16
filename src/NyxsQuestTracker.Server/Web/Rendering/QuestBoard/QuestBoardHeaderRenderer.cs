using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal sealed class QuestBoardHeaderRenderer
{
    private const string UnresolvedMapBucketKey = "__unresolved__";

    internal static void Render(HtmlWriter w, RenderContext ctx)
    {
        var rowsForTraderCounts = ctx.ViewSelection.ViewKey == QuestBoardViewKey.Trader
            && !string.IsNullOrWhiteSpace(ctx.Map)
            ? ctx.AllRows
                .Where(row => GetRowMapBucketIds(row).Contains(ctx.Map, StringComparer.OrdinalIgnoreCase))
                .ToList()
            : ctx.AllRows;
        var traderQuestCounts = ctx.ViewSelection.ViewKey == QuestBoardViewKey.Trader
            ? BuildTraderQuestCounts(rowsForTraderCounts)
            : null;
        var rowsForMapCounts = ctx.ViewSelection.ViewKey == QuestBoardViewKey.Trader
            && !string.IsNullOrWhiteSpace(ctx.Trader)
            ? ctx.AllRows
                .Where(row => string.Equals(row.Trader.TraderId, ctx.Trader, StringComparison.OrdinalIgnoreCase))
                .ToList()
            : ctx.AllRows;
        var mapQuestCounts = ctx.ViewSelection.ViewKey is QuestBoardViewKey.Map or QuestBoardViewKey.Trader
            ? BuildMapQuestCounts(rowsForMapCounts)
            : null;

        Render(
            w,
            ctx.ViewSelection,
            ctx.Trader,
            ctx.Map,
            ctx.HideCompleted,
            ctx.HideLocked,
            ctx.TraderIds,
            ctx.TraderNameById,
            ctx.TraderAvatarById,
            ctx.MapIds,
            ctx.HasUnresolvedMapBucket,
            ctx.MapDisplayName,
            traderQuestCounts,
            mapQuestCounts,
            ResolvePageTitle(ctx));
    }

    internal static void Render(
        HtmlWriter w,
        QuestBoardViewSelection selection,
        string? trader,
        string? map,
        bool hideCompleted,
        bool hideLocked,
        IReadOnlyList<string> traderIds,
        IReadOnlyDictionary<string, string> traderNameById,
        IReadOnlyDictionary<string, string> traderAvatarById,
        IReadOnlyList<string> mapIds,
        bool hasUnresolvedMapBucket,
        Func<string, string> mapDisplayName,
        TraderQuestCounts? traderQuestCounts = null,
        MapQuestCounts? mapQuestCounts = null,
        string pageTitle = "Quest Board")
    {
        w.Append("<header>");

        w.Append("<div class=\"qbHeaderTop\">");
        w.Append("<div class=\"qbProfileCard\" aria-live=\"polite\">");
        w.Append("<div class=\"qbProfileIdentity\">");
        w.Append("<div id=\"qbProfileName\" class=\"qbProfileName\">—</div>");
        w.Append("<span id=\"qbProfileSide\" class=\"qbProfileChip\">—</span>");
        w.Append("<span id=\"qbProfileLevel\" class=\"qbProfileChip\">Lvl —</span>");
        w.Append("</div>");
        w.Append("<div id=\"qbProfileMeta\" class=\"qbProfileMeta\">Profile —</div>");
        w.Append("</div>");
        w.Append("<h1 class=\"qbHeaderPageTitle\">").AppendEscaped(pageTitle).Append("</h1>");
        w.Append("<div class=\"qbHeaderBalance\" aria-hidden=\"true\"></div>");
        w.Append("</div>");

        w.Append("<form class=\"filters\" method=\"get\" action=\"/questboard/\">");
        w.Append("<input type=\"hidden\" name=\"view\" value=\"").AppendEscaped(selection.CanonicalViewValue).Append("\"/>");
        if (!string.IsNullOrWhiteSpace(trader))
        {
            w.Append("<input type=\"hidden\" name=\"trader\" value=\"").AppendEscaped(trader).Append("\"/>");
        }

        if (!string.IsNullOrWhiteSpace(map))
        {
            w.Append("<input type=\"hidden\" name=\"map\" value=\"").AppendEscaped(map).Append("\"/>");
        }

        w.Append("<div class=\"viewbar\">");
        w.Append("<div class=\"viewgroup\" role=\"navigation\" aria-label=\"View\">");

        RenderViewLink(w, selection, trader, map, hideCompleted, hideLocked, QuestBoardViewKey.Trader, "By Trader");
        RenderViewLink(w, selection, trader, map, hideCompleted, hideLocked, QuestBoardViewKey.Map, "By Map");
        RenderViewLink(w, selection, null, null, hideCompleted, hideLocked, QuestBoardViewKey.GlobalGraph, "Quest Tree");
        RenderViewLink(w, selection, null, null, hideCompleted, hideLocked, QuestBoardViewKey.Progress, "Progress");

        var settingsActive = selection.ViewKey == QuestBoardViewKey.Settings;
        w.Append("<a class=\"viewbtn");
        if (settingsActive) w.Append(" active");
        w.Append("\" href=\"")
            .AppendEscaped(BuildViewHref(QuestBoardViewKey.Settings, null, null, null, hideCompleted, hideLocked))
            .Append("\">Settings</a>");
        w.Append("</div>");
        w.Append("</div>");

        // Progress sub-tabs (shown only within the Progress view).
        if (selection.IsProgressView)
        {
            RenderProgressTabs(w, selection.ProgressTabKey, hideCompleted, hideLocked);
        }

        // View-specific filter UI.
        if (selection.ViewKey == QuestBoardViewKey.Trader)
        {
            RenderQuestVisibilityToggles(w, hideCompleted, hideLocked);
            RenderTraderPicker(
                w,
                trader,
                hideCompleted,
                hideLocked,
                traderIds,
                traderNameById,
                traderAvatarById,
                map,
                mapIds,
                mapDisplayName,
                traderQuestCounts ?? TraderQuestCounts.Empty,
                mapQuestCounts ?? MapQuestCounts.Empty);
        }
        else if (selection.ViewKey == QuestBoardViewKey.Map)
        {
            RenderQuestVisibilityToggles(w, hideCompleted, hideLocked);
            RenderMapPicker(
                w,
                map,
                hideCompleted,
                hideLocked,
                mapIds,
                hasUnresolvedMapBucket,
                mapDisplayName,
                mapQuestCounts ?? MapQuestCounts.Empty);
        }

        w.Append("</form>");
        w.Append("</header>");
    }

    private static string ResolvePageTitle(RenderContext ctx)
    {
        return ctx.ViewSelection.ViewKey switch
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
    }

    private static string BuildViewHref(
        QuestBoardViewKey viewKey,
        string? trader,
        string? map,
        QuestBoardProgressTabKey? progressTabKey,
        bool hideCompleted,
        bool hideLocked)
    {
        var parts = new List<string>(3)
        {
            "view=" + Uri.EscapeDataString(QuestBoardViewSelection.GetCanonicalViewValue(viewKey)),
        };

        if (!string.IsNullOrWhiteSpace(trader)) parts.Add("trader=" + Uri.EscapeDataString(trader));
        if (!string.IsNullOrWhiteSpace(map)) parts.Add("map=" + Uri.EscapeDataString(map));

        if (viewKey == QuestBoardViewKey.Progress && progressTabKey.HasValue)
        {
            var progressValue = QuestBoardViewSelection.GetCanonicalProgressTabValue(progressTabKey.Value);
            if (!string.IsNullOrWhiteSpace(progressValue))
            {
                parts.Add("progress=" + Uri.EscapeDataString(progressValue));
            }
        }

        parts.Add("hideCompleted=" + (hideCompleted ? "1" : "0"));
        parts.Add("hideLocked=" + (hideLocked ? "1" : "0"));
        return "/questboard/" + (parts.Count > 0 ? "?" + string.Join("&", parts) : "");
    }

    private static void RenderViewLink(HtmlWriter w, QuestBoardViewSelection selection, string? trader, string? map, bool hideCompleted, bool hideLocked, QuestBoardViewKey viewKey, string label)
    {
        var active = selection.ViewKey == viewKey;
        var targetTrader = viewKey == QuestBoardViewKey.Trader ? trader : null;
        var preservedActivityMap = !string.Equals(map, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(map) || IsActivityMapBucket(map))
            ? map
            : null;
        var targetMap = viewKey is QuestBoardViewKey.Trader or QuestBoardViewKey.Map ? preservedActivityMap : null;
        w.Append("<a class=\"viewbtn");
        if (active) w.Append(" active");
        w.Append("\" href=\"")
            .AppendEscaped(BuildViewHref(
                viewKey,
                targetTrader,
                targetMap,
                viewKey == QuestBoardViewKey.Progress
                    ? (selection.HasUnknownProgressTab ? QuestBoardProgressTabKey.Items : selection.ProgressTabKey)
                    : null,
                hideCompleted,
                hideLocked))
            .Append("\">")
            .AppendEscaped(label)
            .Append("</a>");
    }

    private static void RenderQuestVisibilityToggles(HtmlWriter w, bool hideCompleted, bool hideLocked)
    {
        w.Append("<div class=\"qbToggles\">");

        // Ensure an explicit 0/1 value is always posted (unchecked checkboxes are omitted by default).
        w.Append("<input type=\"hidden\" name=\"hideCompleted\" value=\"0\"/>");
        w.Append("<label class=\"qbToggle\"><input id=\"qbHideCompleted\" type=\"checkbox\" name=\"hideCompleted\" value=\"1\"");
        if (hideCompleted) w.Append(" checked");
        w.Append("/> Hide completed</label>");

        w.Append("<input type=\"hidden\" name=\"hideLocked\" value=\"0\"/>");
        w.Append("<label class=\"qbToggle\"><input id=\"qbHideLocked\" type=\"checkbox\" name=\"hideLocked\" value=\"1\"");
        if (hideLocked) w.Append(" checked");
        w.Append("/> Hide locked/not-started</label>");

        w.Append("</div>");
    }

    private static void RenderProgressTabs(HtmlWriter w, QuestBoardProgressTabKey activeTab, bool hideCompleted, bool hideLocked)
    {

        w.Append("<div class=\"viewbar\">");
        w.Append("<div class=\"viewgroup\" role=\"navigation\" aria-label=\"Progress\">");

        RenderProgressTabLink(w, activeTab, hideCompleted, hideLocked, QuestBoardProgressTabKey.Items, "Items");
        RenderProgressTabLink(w, activeTab, hideCompleted, hideLocked, QuestBoardProgressTabKey.Quests, "Traders");
        RenderProgressTabLink(w, activeTab, hideCompleted, hideLocked, QuestBoardProgressTabKey.Skills, "Skills");
        RenderProgressTabLink(w, activeTab, hideCompleted, hideLocked, QuestBoardProgressTabKey.Hideout, "Hideout");
        RenderProgressTabLink(w, activeTab, hideCompleted, hideLocked, QuestBoardProgressTabKey.Gunsmith, "Gunsmith");

        w.Append("</div>");
        w.Append("</div>");
    }

    private static void RenderProgressTabLink(HtmlWriter w, QuestBoardProgressTabKey activeTab, bool hideCompleted, bool hideLocked, QuestBoardProgressTabKey tabKey, string label)
    {
        var active = activeTab == tabKey;
        var progressValue = QuestBoardViewSelection.GetCanonicalProgressTabValue(tabKey) ?? "items";
        var href = "/questboard/?view=progress&progress=" + Uri.EscapeDataString(progressValue) +
                   "&hideCompleted=" + (hideCompleted ? "1" : "0") +
                   "&hideLocked=" + (hideLocked ? "1" : "0");

        w.Append("<a class=\"viewbtn");
        if (active) w.Append(" active");
        w.Append("\" href=\"")
            .AppendEscaped(href)
            .Append("\">")
            .AppendEscaped(label)
            .Append("</a>");
    }


    private static void RenderTraderPicker(
        HtmlWriter w,
        string? selectedTrader,
        bool hideCompleted,
        bool hideLocked,
        IReadOnlyList<string> traderIds,
        IReadOnlyDictionary<string, string> traderNameById,
        IReadOnlyDictionary<string, string> traderAvatarById,
        string? selectedMap,
        IReadOnlyList<string> mapIds,
        Func<string, string> mapDisplayName,
        TraderQuestCounts traderQuestCounts,
        MapQuestCounts mapQuestCounts)
    {
        var activityIds = mapIds
            .Where(IsActivityMapBucket)
            .Where(id => !string.Equals(id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(QuestBoardRenderHelpers.MapUiOrderIndex)
            .ThenBy(id => QuestBoardRenderHelpers.GetMapBucketLabel(id, mapDisplayName), StringComparer.OrdinalIgnoreCase)
            .ToList();

        w.Append("<nav class=\"qbMapNav qbTraderNav\" aria-label=\"Quest trader filters\">");
        w.Append("<section class=\"qbMapNavGroup qbMapNavActivities\" aria-label=\"Activity filters\"><div class=\"qbMapActivityRail\">");
        RenderTraderActivityLink(
            w,
            selectedTrader,
            idValue: null,
            selected: string.IsNullOrWhiteSpace(selectedMap),
            label: "All",
            mapQuestCounts.AllQuestCount,
            hideCompleted,
            hideLocked);
        foreach (var activityId in activityIds)
        {
            RenderTraderActivityLink(
                w,
                selectedTrader,
                activityId,
                string.Equals(activityId, selectedMap, StringComparison.OrdinalIgnoreCase),
                QuestBoardRenderHelpers.GetMapBucketLabel(activityId, mapDisplayName),
                mapQuestCounts.Get(activityId),
                hideCompleted,
                hideLocked);
        }

        w.Append("</div></section><section class=\"qbMapNavGroup qbTraderNavTraders\" aria-label=\"Trader filters\"><div class=\"qbMapLocationRail qbTraderLocationRail\">");

        RenderTraderLocationLink(
            w,
            traderId: null,
            selected: string.IsNullOrWhiteSpace(selectedTrader),
            label: "All traders",
            color: "#475569",
            traderQuestCounts.AllQuestCount,
            hideCompleted,
            hideLocked,
            selectedMap,
            imageUrl: null);

        foreach (var id in traderIds)
        {
            var label = traderNameById.TryGetValue(id, out var n) ? n : "(Unknown trader)";
            var active = string.Equals(id, selectedTrader, StringComparison.OrdinalIgnoreCase);
            var color = TraderColor(label);
            traderAvatarById.TryGetValue(id, out var imageUrl);
            RenderTraderLocationLink(
                w,
                id,
                active,
                label,
                color,
                traderQuestCounts.Get(id),
                hideCompleted,
                hideLocked,
                selectedMap,
                imageUrl);
        }

        w.Append("</div></section></nav>");
    }

    private static void RenderTraderActivityLink(
        HtmlWriter w,
        string? selectedTrader,
        string? idValue,
        bool selected,
        string label,
        int questCount,
        bool hideCompleted,
        bool hideLocked)
    {
        w.Append("<a class=\"qbMapActivityChip");
        if (selected) w.Append(" active");
        w.Append("\" href=\"")
            .AppendEscaped(BuildTraderPickerHref(selectedTrader, idValue, hideCompleted, hideLocked))
            .Append("\" aria-label=\"")
            .AppendEscaped(BuildQuestCountAccessibleLabel(label, questCount))
            .Append("\"");
        if (selected) w.Append(" aria-current=\"page\"");
        w.Append("><span class=\"qbMapActivityLabel\">").AppendEscaped(label).Append("</span><span class=\"qbMapFilterCount\" aria-hidden=\"true\">")
            .Append(questCount.ToString(CultureInfo.InvariantCulture))
            .Append("</span></a>");
    }

    private static void RenderTraderLocationLink(
        HtmlWriter w,
        string? traderId,
        bool selected,
        string label,
        string color,
        int questCount,
        bool hideCompleted,
        bool hideLocked,
        string? selectedMap,
        string? imageUrl)
    {
        var hasAvatar = !string.IsNullOrWhiteSpace(imageUrl);
        var image = hasAvatar ? imageUrl! : SvgAvatarDataUri(label, color);

        w.Append("<a class=\"qbMapLocationCard qbTraderLocationCard");
        if (!hasAvatar) w.Append(" is-fallback");
        if (selected) w.Append(" active");
        w.Append("\" href=\"")
            .AppendEscaped(BuildTraderPickerHref(traderId, selectedMap, hideCompleted, hideLocked))
            .Append("\" aria-label=\"")
            .AppendEscaped(BuildQuestCountAccessibleLabel(label, questCount))
            .Append("\"");
        if (selected) w.Append(" aria-current=\"page\"");
        w.Append("><img class=\"qbMapLocationImage\" alt=\"\" aria-hidden=\"true\" src=\"")
            .AppendEscaped(image)
            .Append("\"/><span class=\"qbMapLocationShade\" aria-hidden=\"true\"></span><span class=\"qbMapLocationLabel\">")
            .AppendEscaped(label)
            .Append("</span><span class=\"qbMapFilterCount qbMapLocationCount\" aria-hidden=\"true\">")
            .Append(questCount.ToString(CultureInfo.InvariantCulture))
            .Append("</span></a>");
    }

    private static void RenderMapPicker(
        HtmlWriter w,
        string? selectedMap,
        bool hideCompleted,
        bool hideLocked,
        IReadOnlyList<string> mapIds,
        bool hasUnresolvedMapBucket,
        Func<string, string> mapDisplayName,
        MapQuestCounts questCounts)
    {
        var orderedMapIds = mapIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(QuestBoardRenderHelpers.MapUiOrderIndex)
            .ThenBy(id => QuestBoardRenderHelpers.GetMapBucketLabel(id, mapDisplayName), StringComparer.OrdinalIgnoreCase)
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var activityIds = orderedMapIds.Where(IsActivityMapBucket).ToList();
        var diagnosticIds = orderedMapIds
            .Where(IsDiagnosticMapBucket)
            .Where(id => !string.Equals(id, UnresolvedMapBucketKey, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var locationIds = orderedMapIds.Where(id => !IsActivityMapBucket(id) && !IsDiagnosticMapBucket(id)).ToList();

        w.Append("<nav class=\"qbMapNav\" aria-label=\"Quest map filters\">");
        w.Append("<section class=\"qbMapNavGroup qbMapNavActivities\" aria-label=\"Activity filters\">");
        w.Append("<div class=\"qbMapActivityRail\">");

        RenderMapActivityLink(
            w,
            idValue: null,
            selected: string.IsNullOrWhiteSpace(selectedMap),
            label: "All",
            questCount: questCounts.AllQuestCount,
            hideCompleted: hideCompleted,
            hideLocked: hideLocked,
            diagnostic: false);

        foreach (var id in activityIds)
        {
            RenderMapActivityLink(
                w,
                idValue: id,
                selected: string.Equals(id, selectedMap, StringComparison.OrdinalIgnoreCase),
                label: QuestBoardRenderHelpers.GetMapBucketLabel(id, mapDisplayName),
                questCount: questCounts.Get(id),
                hideCompleted: hideCompleted,
                hideLocked: hideLocked,
                diagnostic: false);
        }

        foreach (var id in diagnosticIds)
        {
            RenderMapActivityLink(
                w,
                idValue: id,
                selected: string.Equals(id, selectedMap, StringComparison.OrdinalIgnoreCase),
                label: QuestBoardRenderHelpers.GetMapBucketLabel(id, mapDisplayName),
                questCount: questCounts.Get(id),
                hideCompleted: hideCompleted,
                hideLocked: hideLocked,
                diagnostic: true);
        }

        if (hasUnresolvedMapBucket)
        {
            RenderMapActivityLink(
                w,
                idValue: UnresolvedMapBucketKey,
                selected: string.Equals(selectedMap, UnresolvedMapBucketKey, StringComparison.OrdinalIgnoreCase),
                label: "Unresolved",
                questCount: questCounts.Get(UnresolvedMapBucketKey),
                hideCompleted: hideCompleted,
                hideLocked: hideLocked,
                diagnostic: true);
        }

        w.Append("</div></section>");

        if (locationIds.Count > 0)
        {
            w.Append("<section class=\"qbMapNavGroup qbMapNavLocations\" aria-label=\"Location filters\">");
            w.Append("<div class=\"qbMapLocationRail\">");

            foreach (var id in locationIds)
            {
                var label = QuestBoardRenderHelpers.GetMapBucketLabel(id, mapDisplayName);
                var active = string.Equals(id, selectedMap, StringComparison.OrdinalIgnoreCase);
                QuestBoardRenderHelpers.TryGetMapBannerAssetUrl(id, out var imageUrl);
                RenderMapLocationLink(
                    w,
                    id,
                    active,
                    label,
                    questCounts.Get(id),
                    hideCompleted,
                    hideLocked,
                    imageUrl);
            }

            w.Append("</div></section>");
        }

        w.Append("</nav>");
    }

    private static void RenderMapActivityLink(
        HtmlWriter w,
        string? idValue,
        bool selected,
        string label,
        int questCount,
        bool hideCompleted,
        bool hideLocked,
        bool diagnostic)
    {
        w.Append("<a class=\"qbMapActivityChip");
        if (diagnostic) w.Append(" is-diagnostic");
        if (selected) w.Append(" active");
        w.Append("\" href=\"")
            .AppendEscaped(BuildPickerHref("map", "map", idValue, hideCompleted, hideLocked))
            .Append("\" aria-label=\"")
            .AppendEscaped(BuildMapLinkAccessibleLabel(label, questCount))
            .Append("\"");
        if (selected) w.Append(" aria-current=\"page\"");
        w.Append("><span class=\"qbMapActivityLabel\">")
            .AppendEscaped(label)
            .Append("</span><span class=\"qbMapFilterCount\" aria-hidden=\"true\">")
            .Append(questCount.ToString(CultureInfo.InvariantCulture))
            .Append("</span></a>");
    }

    private static void RenderMapLocationLink(
        HtmlWriter w,
        string idValue,
        bool selected,
        string label,
        int questCount,
        bool hideCompleted,
        bool hideLocked,
        string? imageUrl)
    {
        var hasBanner = !string.IsNullOrWhiteSpace(imageUrl);
        var image = hasBanner ? imageUrl! : SvgAvatarDataUri(label, "#475569");

        w.Append("<a class=\"qbMapLocationCard");
        if (!hasBanner) w.Append(" is-fallback");
        if (selected) w.Append(" active");
        w.Append("\" href=\"")
            .AppendEscaped(BuildPickerHref("map", "map", idValue, hideCompleted, hideLocked))
            .Append("\" aria-label=\"")
            .AppendEscaped(BuildMapLinkAccessibleLabel(label, questCount))
            .Append("\"");
        if (selected) w.Append(" aria-current=\"page\"");
        w.Append("><img class=\"qbMapLocationImage\" alt=\"\" aria-hidden=\"true\" src=\"")
            .AppendEscaped(image)
            .Append("\"/><span class=\"qbMapLocationShade\" aria-hidden=\"true\"></span>")
            .Append("<span class=\"qbMapLocationLabel\">")
            .AppendEscaped(label)
            .Append("</span><span class=\"qbMapFilterCount qbMapLocationCount\" aria-hidden=\"true\">")
            .Append(questCount.ToString(CultureInfo.InvariantCulture))
            .Append("</span></a>");
    }

    private static string BuildMapLinkAccessibleLabel(string label, int questCount)
        => BuildQuestCountAccessibleLabel(label, questCount);

    private static string BuildQuestCountAccessibleLabel(string label, int questCount)
        => FormattableString.Invariant($"{label}, {questCount} {(questCount == 1 ? "quest" : "quests")}");

    private static bool IsActivityMapBucket(string id)
        => string.Equals(id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.SellId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase);

    private static bool IsDiagnosticMapBucket(string id)
        => string.Equals(id, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, UnresolvedMapBucketKey, StringComparison.OrdinalIgnoreCase);

    private static MapQuestCounts BuildMapQuestCounts(IReadOnlyList<Row> rows)
    {
        if (rows.Count == 0)
        {
            return MapQuestCounts.Empty;
        }

        var allQuestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var questIdsByBucket = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            var questId = row.Quest.QuestId;
            if (string.IsNullOrWhiteSpace(questId))
            {
                continue;
            }

            allQuestIds.Add(questId);
            foreach (var bucketId in GetRowMapBucketIds(row))
            {
                if (!questIdsByBucket.TryGetValue(bucketId, out var questIds))
                {
                    questIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    questIdsByBucket[bucketId] = questIds;
                }

                questIds.Add(questId);
            }
        }

        return new MapQuestCounts(
            allQuestIds.Count,
            questIdsByBucket.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Count,
                StringComparer.OrdinalIgnoreCase));
    }

    private static TraderQuestCounts BuildTraderQuestCounts(IReadOnlyList<Row> rows)
    {
        if (rows.Count == 0)
        {
            return TraderQuestCounts.Empty;
        }

        var allQuestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var questIdsByTrader = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var questId = row.Quest.QuestId;
            var traderId = row.Trader.TraderId;
            if (string.IsNullOrWhiteSpace(questId) || string.IsNullOrWhiteSpace(traderId))
            {
                continue;
            }

            allQuestIds.Add(questId);
            if (!questIdsByTrader.TryGetValue(traderId, out var questIds))
            {
                questIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                questIdsByTrader[traderId] = questIds;
            }

            questIds.Add(questId);
        }

        return new TraderQuestCounts(
            allQuestIds.Count,
            questIdsByTrader.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Count,
                StringComparer.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<string> GetRowMapBucketIds(Row row)
    {
        var ids = row.Objective.Map?.Ids;
        if (ids is not null && ids.Count > 0)
        {
            var keys = ids
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => QuestBoardRenderHelpers.NormalizeMapBucketId(id!) ?? id!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (keys.Count > 0)
            {
                return keys;
            }
        }

        var id = row.Objective.Map?.Id;
        if (!string.IsNullOrWhiteSpace(id))
        {
            return [QuestBoardRenderHelpers.NormalizeMapBucketId(id) ?? id];
        }

        return [UnresolvedMapBucketKey];
    }

    private static string BuildPickerHref(
        string view,
        string idKey,
        string? idValue,
        bool hideCompleted,
        bool hideLocked)
    {
        var hrefParts = new List<string>(6)
        {
            "view=" + Uri.EscapeDataString(view),
            "hideCompleted=" + (hideCompleted ? "1" : "0"),
            "hideLocked=" + (hideLocked ? "1" : "0"),
        };

        if (!string.IsNullOrWhiteSpace(idValue))
        {
            hrefParts.Add(idKey + "=" + Uri.EscapeDataString(idValue));
        }

        return "/questboard/?" + string.Join("&", hrefParts);
    }

    private static string BuildTraderPickerHref(
        string? traderId,
        string? activityMapId,
        bool hideCompleted,
        bool hideLocked)
    {
        var hrefParts = new List<string>(5)
        {
            "view=trader",
            "hideCompleted=" + (hideCompleted ? "1" : "0"),
            "hideLocked=" + (hideLocked ? "1" : "0"),
        };

        if (!string.IsNullOrWhiteSpace(traderId))
        {
            hrefParts.Add("trader=" + Uri.EscapeDataString(traderId));
        }

        if (!string.IsNullOrWhiteSpace(activityMapId))
        {
            hrefParts.Add("map=" + Uri.EscapeDataString(activityMapId));
        }

        return "/questboard/?" + string.Join("&", hrefParts);
    }

    private static string TraderColor(string traderName)
    {
        // Matches graph edge colors in QuestBoardPageRenderer.css.
        if (string.Equals(traderName, "Prapor", StringComparison.OrdinalIgnoreCase)) return "#f97316";
        if (string.Equals(traderName, "Therapist", StringComparison.OrdinalIgnoreCase)) return "#22c55e";
        if (string.Equals(traderName, "Skier", StringComparison.OrdinalIgnoreCase)) return "#06b6d4";
        if (string.Equals(traderName, "Peacekeeper", StringComparison.OrdinalIgnoreCase)) return "#3b82f6";
        if (string.Equals(traderName, "Mechanic", StringComparison.OrdinalIgnoreCase)) return "#a855f7";
        if (string.Equals(traderName, "Ragman", StringComparison.OrdinalIgnoreCase)) return "#ec4899";
        if (string.Equals(traderName, "Jaeger", StringComparison.OrdinalIgnoreCase)) return "#eab308";
        if (string.Equals(traderName, "Fence", StringComparison.OrdinalIgnoreCase)) return "#9ca3af";
        if (string.Equals(traderName, "Lightkeeper", StringComparison.OrdinalIgnoreCase)) return "#14b8a6";
        if (string.Equals(traderName, "BTR Driver", StringComparison.OrdinalIgnoreCase)) return "#ef4444";
        if (string.Equals(traderName, "Ref", StringComparison.OrdinalIgnoreCase)) return "#84cc16";
        return "#64748b";
    }

    private static string SvgAvatarDataUri(string label, string color)
    {
        var text = Initials(label);

        // NOTE: Use a URL-escaped SVG (utf8) so we don't need base64.
        var svg = $"<svg xmlns='http://www.w3.org/2000/svg' width='64' height='64' viewBox='0 0 64 64'>" +
                  $"<rect x='2' y='2' width='60' height='60' rx='14' ry='14' fill='#0f1115' stroke='{color}' stroke-width='3'/>" +
                  $"<text x='32' y='38' text-anchor='middle' font-family='system-ui,Segoe UI,Roboto,Helvetica,Arial,sans-serif' font-size='18' fill='#e6e6e6'>{HtmlEscaper.Encode(text)}</text>" +
                  "</svg>";

        return "data:image/svg+xml;utf8," + Uri.EscapeDataString(svg);
    }

    private static string Initials(string label)
    {
        if (string.IsNullOrWhiteSpace(label)) return "?";

        var parts = label.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        if (parts.Length == 1)
        {
            var s = parts[0];
            return s.Length <= 2 ? s.ToUpperInvariant() : s.Substring(0, 2).ToUpperInvariant();
        }

        return (parts[0].Substring(0, 1) + parts[^1].Substring(0, 1)).ToUpperInvariant();
    }

    internal sealed record MapQuestCounts(int AllQuestCount, IReadOnlyDictionary<string, int> QuestCountByBucket)
    {
        internal static MapQuestCounts Empty { get; } = new(0, new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        internal int Get(string bucketId)
            => QuestCountByBucket.TryGetValue(bucketId, out var count) ? count : 0;
    }

    internal sealed record TraderQuestCounts(int AllQuestCount, IReadOnlyDictionary<string, int> QuestCountByTrader)
    {
        internal static TraderQuestCounts Empty { get; } = new(0, new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        internal int Get(string traderId)
            => QuestCountByTrader.TryGetValue(traderId, out var count) ? count : 0;
    }
}
