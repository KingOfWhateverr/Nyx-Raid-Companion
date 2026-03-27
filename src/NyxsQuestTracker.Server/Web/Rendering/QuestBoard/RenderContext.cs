using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

/// <summary>
/// Render-time inputs shared across the QuestBoard UI renderers.
/// </summary>
internal sealed class RenderContext
{
    private static readonly Func<string, string> UnknownMapDisplayName = _ => "Unknown";

    private static readonly StringComparer QueryKeyComparer = StringComparer.OrdinalIgnoreCase;

    private Dictionary<string, string>? _htmlCache;

    private RenderContext(
        string url,
        string css,
        string bodyClass,
        RenderFlags flags,
        bool hideCompleted,
        bool hideLocked,
        QuestTreeIndexResponseDto? snapshot,
        IReadOnlyList<Row> allRows,
        IReadOnlyList<Row> rows,
        QuestBoardViewSelection viewSelection,
        string? trader,
        string? map,
        IReadOnlyList<string> traderIds,
        IReadOnlyDictionary<string, string> traderNameById,
        IReadOnlyList<string> mapIds,
        bool hasUnresolvedMapBucket,
        Func<string, string> mapDisplayName,
        Func<string, string?> globalLocaleValue,
        Func<string, bool> isSpecialItemTpl,
        IReadOnlyDictionary<string, string> traderAvatarById,
        QuestIndexProvider.IndexBuildStateSnapshot? indexState)
    {
        Url = url;
        Css = css;
        BodyClass = bodyClass;

        Flags = flags;

        HideCompleted = hideCompleted;
        HideLocked = hideLocked;

        Snapshot = snapshot;
        AllRows = allRows;
        Rows = rows;
        ViewSelection = viewSelection;
        View = viewSelection.CanonicalViewValue;
        Trader = trader;
        Map = map;
        ProgressTab = viewSelection.CanonicalProgressTabValue;
        TraderIds = traderIds;
        TraderNameById = traderNameById;
        MapIds = mapIds;
        HasUnresolvedMapBucket = hasUnresolvedMapBucket;
        MapDisplayName = mapDisplayName;
        GlobalLocaleValue = globalLocaleValue;
        IsSpecialItemTpl = isSpecialItemTpl;
        TraderAvatarById = traderAvatarById;

        IndexState = indexState;
    }

    public string Url { get; }

    /// <summary>
    /// CSS applied to the rendered page. Kept on the context so layout renderers do not need an extra parameter list.
    /// </summary>
    public string Css { get; }

    /// <summary>
    /// Body class applied to the rendered page.
    /// </summary>
    public string BodyClass { get; }

    /// <summary>
    /// Optional query-driven render flags.
    /// </summary>
    public RenderFlags Flags { get; }

    public bool DenseMode => Flags.DenseMode;

    public bool ShowObjectiveDetails => Flags.ShowObjectiveDetails;

    public bool ShowItemObjectives => Flags.ShowItemObjectives;

    public bool GraphCompactMode => Flags.GraphCompactMode;

    /// <summary>
    /// Whether the UI should hide completed quests (default on).
    /// </summary>
    public bool HideCompleted { get; }

    /// <summary>
    /// Whether the UI should hide locked/not-started quests (default on).
    /// </summary>
    public bool HideLocked { get; }

    /// <summary>
    /// Quest tree snapshot used by the main QuestBoard UI.
    /// </summary>
    public QuestTreeIndexResponseDto? Snapshot { get; }

    /// <summary>
    /// Full flattened objective list (before filtering).
    /// </summary>
    public IReadOnlyList<Row> AllRows { get; }

    /// <summary>
    /// Filtered working set used by the current view.
    /// </summary>
    public IReadOnlyList<Row> Rows { get; }

    public QuestBoardViewSelection ViewSelection { get; }

    /// <summary>
    /// Current canonical view key (map/trader/name/globalgraph/progress/settings).
    /// </summary>
    public string View { get; }

    public string? Trader { get; }

    public string? Map { get; }

    /// <summary>
    /// Progress sub-tab key when <see cref="View"/> is "progress".
    /// </summary>
    public string? ProgressTab { get; }

    public IReadOnlyList<string> TraderIds { get; }

    public IReadOnlyDictionary<string, string> TraderNameById { get; }

    public IReadOnlyList<string> MapIds { get; }

    public bool HasUnresolvedMapBucket { get; }

    public Func<string, string> MapDisplayName { get; }

    public Func<string, string?> GlobalLocaleValue { get; }

    public Func<string, bool> IsSpecialItemTpl { get; }

    public IReadOnlyDictionary<string, string> TraderAvatarById { get; }

    /// <summary>
    /// Index build state snapshot used by the Settings page.
    /// </summary>
    public QuestIndexProvider.IndexBuildStateSnapshot? IndexState { get; }

    internal static RenderContext ForQuestBoardPage(
        string url,
        string css,
        string bodyClass,
        bool hideCompleted,
        bool hideLocked,
        QuestTreeIndexResponseDto snapshot,
        IReadOnlyList<Row> allRows,
        IReadOnlyList<Row> rows,
        QuestBoardViewSelection viewSelection,
        string? trader,
        string? map,
        IReadOnlyList<string> traderIds,
        IReadOnlyDictionary<string, string> traderNameById,
        IReadOnlyList<string> mapIds,
        bool hasUnresolvedMapBucket,
        Func<string, string> mapDisplayName,
        Func<string, string?> globalLocaleValue,
        Func<string, bool> isSpecialItemTpl,
        IReadOnlyDictionary<string, string> traderAvatarById,
        QuestIndexProvider.IndexBuildStateSnapshot? indexState = null)
    {
        var flags = RenderFlags.FromUrl(url);
        var fullBodyClass = AppendFlagBodyClasses(bodyClass, flags);

        return new RenderContext(
            url: url,
            css: css,
            bodyClass: fullBodyClass,
            flags: flags,
            hideCompleted: hideCompleted,
            hideLocked: hideLocked,
            snapshot: snapshot,
            allRows: allRows,
            rows: rows,
            viewSelection: viewSelection,
            trader: trader,
            map: map,
            traderIds: traderIds,
            traderNameById: traderNameById,
            mapIds: mapIds,
            hasUnresolvedMapBucket: hasUnresolvedMapBucket,
            mapDisplayName: mapDisplayName,
            globalLocaleValue: globalLocaleValue,
            isSpecialItemTpl: isSpecialItemTpl,
            traderAvatarById: traderAvatarById,
            indexState: indexState);
    }

    internal static RenderContext ForSettingsPage(
        string url,
        string css,
        QuestIndexProvider.IndexBuildStateSnapshot state)
    {
        var flags = RenderFlags.FromUrl(url);

        return new RenderContext(
            url: url,
            css: css,
            bodyClass: "",
            flags: flags,
            hideCompleted: true,
            hideLocked: true,
            snapshot: null,
            allRows: Array.Empty<Row>(),
            rows: Array.Empty<Row>(),
            viewSelection: QuestBoardViewSelection.Parse("settings", null),
            trader: null,
            map: null,
            traderIds: Array.Empty<string>(),
            traderNameById: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            mapIds: Array.Empty<string>(),
            hasUnresolvedMapBucket: false,
            mapDisplayName: UnknownMapDisplayName,
            globalLocaleValue: _ => null,
            isSpecialItemTpl: _ => false,
            traderAvatarById: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            indexState: state);
    }

    private static string AppendFlagBodyClasses(string baseBodyClass, RenderFlags flags)
    {
        if (!flags.HasAny)
        {
            return baseBodyClass;
        }

        var s = baseBodyClass;

        if (flags.DenseMode)
        {
            s = string.IsNullOrWhiteSpace(s) ? "mode-dense" : s + " mode-dense";
        }

        if (flags.ShowObjectiveDetails)
        {
            s = string.IsNullOrWhiteSpace(s) ? "show-objective-details" : s + " show-objective-details";
        }

        if (flags.ShowItemObjectives)
        {
            s = string.IsNullOrWhiteSpace(s) ? "show-item-objectives" : s + " show-item-objectives";
        }

        if (flags.GraphCompactMode)
        {
            s = string.IsNullOrWhiteSpace(s) ? "graph-compact" : s + " graph-compact";
        }

        return s;
    }

    internal string Html(string? value)
    {
        var s = value ?? string.Empty;
        // Fast path: empty string is common (nulls/empties); skip caching.
        if (s.Length == 0)
        {
            return string.Empty;
        }

        _htmlCache ??= new Dictionary<string, string>(StringComparer.Ordinal);
        if (_htmlCache.TryGetValue(s, out var encoded))
        {
            return encoded;
        }

        encoded = HtmlEscaper.Encode(s);
        _htmlCache[s] = encoded;
        return encoded;
    }

    internal readonly record struct RenderFlags(
        bool DenseMode,
        bool ShowObjectiveDetails,
        bool ShowItemObjectives,
        bool GraphCompactMode)
    {
        public bool HasAny => DenseMode || ShowObjectiveDetails || ShowItemObjectives || GraphCompactMode;

        public static RenderFlags FromUrl(string url)
        {
            var query = ExtractQuery(url);
            if (string.IsNullOrWhiteSpace(query))
            {
                return default;
            }

            var kv = ParseQuery(query);

            return new RenderFlags(
                DenseMode: GetBool(kv, "dense"),
                ShowObjectiveDetails: GetBool(kv, "showObjectiveDetails") || GetBool(kv, "objectives"),
                ShowItemObjectives: GetBool(kv, "showItemObjectives") || GetBool(kv, "itemObjectives"),
                GraphCompactMode: GetBool(kv, "graphCompact") || GetBool(kv, "graphcompact"));
        }

        private static bool GetBool(IReadOnlyDictionary<string, string?> kv, string key)
        {
            if (!kv.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            var v = raw.Trim();
            return v == "1" ||
                   v.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                   v.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                   v.Equals("on", StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractQuery(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return "";
            }

            var idx = url.IndexOf('?', StringComparison.Ordinal);
            if (idx < 0)
            {
                return "";
            }

            var q = url[(idx + 1)..];
            var hashIdx = q.IndexOf('#', StringComparison.Ordinal);
            if (hashIdx >= 0)
            {
                q = q[..hashIdx];
            }
            return q;
        }

        private static IReadOnlyDictionary<string, string?> ParseQuery(string query)
        {
            var dict = new Dictionary<string, string?>(QueryKeyComparer);

            // query is expected to be a raw querystring without the leading '?'
            var parts = query.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var part in parts)
            {
                var eq = part.IndexOf('=', StringComparison.Ordinal);
                if (eq < 0)
                {
                    var kOnly = Uri.UnescapeDataString(part);
                    if (!string.IsNullOrWhiteSpace(kOnly))
                    {
                        dict[kOnly] = "1";
                    }
                    continue;
                }

                var k = Uri.UnescapeDataString(part[..eq]);
                var v = Uri.UnescapeDataString(part[(eq + 1)..]);
                if (string.IsNullOrWhiteSpace(k))
                {
                    continue;
                }
                dict[k] = v;
            }

            return dict;
        }
    }
}
