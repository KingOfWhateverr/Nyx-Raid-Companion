using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Traders;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

/// <summary>
/// Shared helpers for QuestBoard HTML rendering.
/// Kept here so multiple renderers can share stable behavior without duplicating logic.
/// </summary>
internal static class QuestBoardRenderHelpers
{
    internal const string FactoryDayMapId = "factory4_day";
    internal const string FactoryNightMapId = "factory4_night";
    private static readonly Lazy<HashSet<string>> EventQuestIds = new(LoadEventQuestIds);
    private static readonly object MapBannerGate = new();
    private static readonly Dictionary<string, string?> MapBannerDataUriByMapId = new(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, string> MapBannerBaseNameByMapId =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["bigmap"] = "banner_bigmap",
            ["tarkovstreets"] = "banner_TarkovStreets",
            ["woods"] = "banner_woods",
            ["laboratory"] = "banner_laboratory",
            ["shoreline"] = "banner_shoreline",
            ["sandbox"] = "banner_Sandbox",
            ["rezervbase"] = "banner_RezervBase",
            ["lighthouse"] = "banner_lighthouse",
            ["interchange"] = "banner_interchange",
            ["labyrinth"] = "67eac0afef0822d52d09f6a5",
            [FactoryDayMapId] = "banner_factory4",
            [FactoryNightMapId] = "banner_factory4",
        };

    // NOTE: Keep behavior identical to the existing renderer; do not "improve" escaping rules here.
    internal static string Html(string? value) => HtmlEscaper.Encode(value);

    internal static string HtmlWithLineBreaks(string? value)
        => HtmlEscaper.Encode(value).Replace("\n", "<br/>");

    internal static string CssSlug(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "none";
        }

        Span<char> buf = stackalloc char[value.Length];
        var n = 0;

        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
            {
                buf[n++] = char.ToLowerInvariant(ch);
                continue;
            }

            if (ch is ' ' or '_' or '-')
            {
                if (n == 0 || buf[n - 1] == '-')
                {
                    continue;
                }

                buf[n++] = '-';
                continue;
            }

            // ignore everything else
        }

        if (n == 0)
        {
            return "none";
        }

        if (buf[n - 1] == '-')
        {
            n--;
        }

        return new string(buf[..n]);
    }

    internal static int TraderUiOrderIndex(string? traderIdOrAlias)
        => TraderIdentityRegistry.GetUiOrderIndex(traderIdOrAlias);

    internal static string MapDisplayName(string key)
    {
        if (string.Equals(key, "__unresolved__", StringComparison.OrdinalIgnoreCase))
        {
            return "Unresolved";
        }

        var canonical = MapIdentityRegistry.TryResolveCanonicalId(key) ?? key;
        var display = MapDisplayNameResolver.TryGetDisplayName(canonical);

        return display ?? canonical;
    }

    internal static bool IsFactoryNightMapId(string? mapId)
        => string.Equals(NormalizeMapId(mapId), FactoryNightMapId, StringComparison.OrdinalIgnoreCase);

    internal static string? NormalizeMapId(string? mapId)
    {
        if (string.IsNullOrWhiteSpace(mapId))
        {
            return null;
        }

        return MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;
    }

    internal static string? NormalizeMapBucketId(string? mapId)
    {
        var canonical = NormalizeMapId(mapId);
        if (canonical is null)
        {
            return null;
        }

        if (string.Equals(canonical, FactoryNightMapId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(canonical, FactoryDayMapId, StringComparison.OrdinalIgnoreCase))
        {
            return FactoryDayMapId;
        }

        return canonical;
    }

    internal static string GetMapBucketLabel(string mapBucketId, Func<string, string> mapDisplayName)
    {
        if (string.Equals(mapBucketId, FactoryDayMapId, StringComparison.OrdinalIgnoreCase))
        {
            return "Factory";
        }

        return mapDisplayName(mapBucketId);
    }

    internal static bool TryGetMapBannerDataUri(string? mapId, out string? dataUri)
    {
        dataUri = null;

        var normalized = NormalizeMapBucketId(mapId);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        lock (MapBannerGate)
        {
            if (MapBannerDataUriByMapId.TryGetValue(normalized, out dataUri))
            {
                return !string.IsNullOrWhiteSpace(dataUri);
            }
        }

        if (!MapBannerBaseNameByMapId.TryGetValue(normalized, out var bannerBaseName) || string.IsNullOrWhiteSpace(bannerBaseName))
        {
            CacheMapBannerDataUri(normalized, null);
            return false;
        }

        var bannersDir = Path.Combine(AppContext.BaseDirectory, "SPT_Data", "images", "banners");
        var bannerPath = ResolveFirstExistingBannerPath(bannersDir, bannerBaseName);
        if (string.IsNullOrWhiteSpace(bannerPath))
        {
            CacheMapBannerDataUri(normalized, null);
            return false;
        }

        try
        {
            var bytes = File.ReadAllBytes(bannerPath);
            if (bytes.Length == 0)
            {
                CacheMapBannerDataUri(normalized, null);
                return false;
            }

            var contentType = GetImageContentType(bannerPath);
            var base64 = Convert.ToBase64String(bytes);
            dataUri = $"data:{contentType};base64,{base64}";
            CacheMapBannerDataUri(normalized, dataUri);
            return true;
        }
        catch
        {
            CacheMapBannerDataUri(normalized, null);
            return false;
        }
    }

    private static void CacheMapBannerDataUri(string mapId, string? dataUri)
    {
        lock (MapBannerGate)
        {
            MapBannerDataUriByMapId[mapId] = dataUri;
        }
    }

    private static string? ResolveFirstExistingBannerPath(string bannersDir, string baseName)
    {
        if (string.IsNullOrWhiteSpace(bannersDir) || string.IsNullOrWhiteSpace(baseName))
        {
            return null;
        }

        try
        {
            foreach (var candidate in Directory.EnumerateFiles(bannersDir, baseName + ".*", SearchOption.TopDirectoryOnly))
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch
        {
            // Ignore enumeration failures and fall back to no-banner behavior.
        }

        return null;
    }

    private static string GetImageContentType(string path)
    {
        var ext = Path.GetExtension(path)?.ToLowerInvariant();
        return ext switch
        {
            ".png" => "image/png",
            ".jpg" => "image/jpeg",
            ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };
    }

    internal static string GetObjectiveMapLabel(string? mapId, Func<string, string> mapDisplayName)
    {
        if (IsFactoryNightMapId(mapId))
        {
            return "Factory(Night)";
        }

        var normalized = NormalizeMapBucketId(mapId);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return "Unresolved";
        }

        return GetMapBucketLabel(normalized, mapDisplayName);
    }

    internal static string GetObjectiveMapLabel(MapRefDto? map, Func<string, string> mapDisplayName)
    {
        if (map is null)
        {
            return "Unresolved";
        }

        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            return GetObjectiveMapLabel(map.Id, mapDisplayName);
        }

        if (map.Ids is not null && map.Ids.Count > 0)
        {
            var labels = map.Ids
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => GetMapBucketLabel(NormalizeMapBucketId(id) ?? id, mapDisplayName))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (labels.Count > 0)
            {
                return string.Join(" / ", labels);
            }
        }

        return "Unresolved";
    }

    internal static IReadOnlyList<string> GetObjectiveMapLabels(MapRefDto? map, Func<string, string> mapDisplayName)
    {
        if (map is null)
        {
            return new[] { "Unresolved" };
        }

        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            return new[] { GetObjectiveMapLabel(map.Id, mapDisplayName) };
        }

        if (map.Ids is null || map.Ids.Count == 0)
        {
            return new[] { "Unresolved" };
        }

        var labels = map.Ids
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => GetMapBucketLabel(NormalizeMapBucketId(id) ?? id, mapDisplayName))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return labels.Count > 0 ? labels : new[] { "Unresolved" };
    }

    internal static void AppendObjectiveMapBadge(
        StringBuilder sb,
        Func<string?, string> html,
        MapRefDto? map,
        Func<string, string> mapDisplayName,
        string? additionalBadgeClasses = null)
    {
        var labels = GetObjectiveMapLabels(map, mapDisplayName);
        var badgeClasses = "qbQuestConditionMap";
        if (!string.IsNullOrWhiteSpace(additionalBadgeClasses))
        {
            badgeClasses += " " + additionalBadgeClasses;
        }

        if (labels.Count <= 1)
        {
            sb.Append("<span class='").Append(badgeClasses).Append("'>").Append(html(labels[0])).Append("</span>");
            return;
        }

        sb.Append("<span class='qbQuestConditionMapGroup'>");
        sb.Append("<span class='").Append(badgeClasses).Append(" qbQuestConditionMapMulti' tabindex='0' aria-haspopup='true' aria-label='Multiple maps'>Multiple Maps</span>");
        sb.Append("<span class='qbQuestConditionMapDropdown' role='list'>");
        foreach (var label in labels)
        {
            sb.Append("<span class='qbQuestConditionMapDropdownItem' role='listitem'>").Append(html(label)).Append("</span>");
        }

        sb.Append("</span>");
        sb.Append("</span>");
    }

    internal static string GetQuestMapSummaryLabel(IEnumerable<QuestConditionNodeDto> objectives, Func<string, string> mapDisplayName)
    {
        var concreteMapIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasAnyLocation = false;

        foreach (var objective in objectives)
        {
            var map = objective.Map;
            if (map is null)
            {
                continue;
            }

            if (map.Source == MapSource.Unresolved ||
                map.Source == MapSource.CatalogUnavailable ||
                map.Source == MapSource.Unknown)
            {
                continue;
            }

            var rawIds = new List<string>();
            if (!string.IsNullOrWhiteSpace(map.Id))
            {
                rawIds.Add(map.Id);
            }

            if (map.Ids is not null)
            {
                foreach (var id in map.Ids)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        rawIds.Add(id);
                    }
                }
            }

            if (rawIds.Count == 0)
            {
                continue;
            }

            var normalizedIds = rawIds
                .Select(id => NormalizeMapBucketId(id) ?? id)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (normalizedIds.Count == 0)
            {
                continue;
            }

            if (normalizedIds.Any(id => string.Equals(id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)))
            {
                hasAnyLocation = true;
                continue;
            }

            if (map.Source == MapSource.MultipleMaps && normalizedIds.Count >= 3)
            {
                hasAnyLocation = true;
                continue;
            }

            foreach (var normalizedId in normalizedIds)
            {
                if (string.Equals(normalizedId, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(normalizedId, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase))
                {
                    concreteMapIds.Add(normalizedId);
                    continue;
                }

                concreteMapIds.Add(normalizedId);
            }
        }

        if (concreteMapIds.Count > 1)
        {
            return "Multiple Locations";
        }

        if (concreteMapIds.Count == 1)
        {
            return GetMapBucketLabel(concreteMapIds.First(), mapDisplayName);
        }

        if (hasAnyLocation)
        {
            return MapConstants.AnyLocationName;
        }

        return MapConstants.NoMapName;
    }

    internal static string MapSortKey(string key)
    {
        if (string.Equals(key, "__unresolved__", StringComparison.OrdinalIgnoreCase))
        {
            return "99___unresolved__";
        }

        var order = MapIdentityRegistry.GetUiOrderIndex(key);
        var canonical = MapIdentityRegistry.TryResolveCanonicalId(key) ?? key;

        if (order != int.MaxValue)
        {
            // The prefix provides stable ordering even when additional maps are appended later.
            return $"{order:D2}_{canonical}";
        }

        return $"50_{canonical}";
    }

    internal static int LeafCount(IEnumerable<Row> rows)
        => rows.Select(r => r.Objective.ObjectiveId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

    internal static string? FormatStartDelay(int? minSeconds, int? maxSeconds)
    {
        if (!minSeconds.HasValue || !maxSeconds.HasValue)
        {
            return null;
        }

        static int RoundToNearestMinute(int seconds)
        {
            if (seconds <= 0)
            {
                return 0;
            }

            return (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero);
        }

        static string? FmtMinutes(int minutes)
        {
            if (minutes <= 0)
            {
                return null;
            }

            var h = minutes / 60;
            var m = minutes % 60;

            if (h > 0 && m > 0)
            {
                return $"{h}h{m}m";
            }

            if (h > 0)
            {
                return $"{h}h";
            }

            return $"{m}m";
        }

        var minMins = RoundToNearestMinute(minSeconds.Value);
        var maxMins = RoundToNearestMinute(maxSeconds.Value);

        var minTxt = FmtMinutes(minMins);
        var maxTxt = FmtMinutes(maxMins);

        // If the delay rounds to 0 minutes, treat it as "no meaningful delay".
        if (minTxt is null && maxTxt is null)
        {
            return null;
        }

        // If one side rounds to 0 but the other does not, treat the result as a single value.
        if (minTxt is null)
        {
            return maxTxt;
        }

        if (maxTxt is null)
        {
            return minTxt;
        }

        if (minMins == maxMins)
        {
            return minTxt;
        }

        return $"{minTxt}-{maxTxt}";
    }

    internal static bool IsEventQuest(string? questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return false;
        }

        return EventQuestIds.Value.Contains(questId);
    }

    private static HashSet<string> LoadEventQuestIds()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var baseDir = AppContext.BaseDirectory;
            var assemblyDir = Path.GetDirectoryName(typeof(QuestBoardRenderHelpers).Assembly.Location) ?? string.Empty;
            var candidates = new[]
            {
                Path.Combine(baseDir, "Assets", "event-quests.master.json"),
                Path.Combine(baseDir, "event-quests.master.json"),
                Path.Combine(assemblyDir, "Assets", "event-quests.master.json"),
                Path.Combine(assemblyDir, "event-quests.master.json"),
                Path.Combine(Environment.CurrentDirectory, "Assets", "event-quests.master.json"),
                Path.Combine(Environment.CurrentDirectory, "src", "NyxsQuestTracker.Server", "Assets", "event-quests.master.json")
            };

            var path = candidates.FirstOrDefault(File.Exists);
            if (string.IsNullOrWhiteSpace(path))
            {
                return result;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            Add(root, "halloweenQuestIds");
            Add(root, "christmasQuestIds");
            Add(root, "generalQuestIds");
            Add(root, "mortarStrikesQuestIds");
        }
        catch
        {
            return result;
        }

        return result;

        void Add(JsonElement root, string key)
        {
            if (!root.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var item in arr.EnumerateArray())
            {
                var id = item.GetString();
                if (!string.IsNullOrWhiteSpace(id))
                {
                    result.Add(id);
                }
            }
        }
    }

    internal static void AppendSectionHeader(StringBuilder sb, Func<string?, string> html, string title, int leafCount)
    {
        _ = leafCount;
        sb.Append("<section class=\"map\">");
        sb.Append("<div class=\"maphdr\"><div class=\"name\">")
            .Append(html(title))
            .Append("</div></div>");
    }

    internal static void AppendTableStart(StringBuilder sb, params string[] headers)
    {
        sb.Append("<table class=\"qbTable qbTable-cols").Append(headers.Length).Append("\">");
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

    internal static void AppendObjectiveStateAndTextCell(StringBuilder sb, Func<string?, string> html, int depth, string? objectiveId, string? conditionText)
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
        // Intentionally not rendering a "Locked" badge yet; gating is still exposed via ordering
        // and (optional) unlock counts, but the UI does not currently present lock-state tags.

        sb.Append("</td>");
    }

    internal static void AppendTableEndAndSectionEnd(StringBuilder sb)
    {
        sb.Append("</tbody></table>");
        sb.Append("</section>");
    }
}
