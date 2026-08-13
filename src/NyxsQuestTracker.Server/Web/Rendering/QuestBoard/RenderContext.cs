using System;
using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal sealed class RenderContext
{
    private static readonly Func<string, string> UnknownMapDisplayName = _ => "Unknown";

    private Dictionary<string, string>? _htmlCache;

    private RenderContext(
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
        QuestIndexProvider.IndexBuildStateSnapshot? indexState,
        HideoutProgressResponseDto? hideoutProgress)
    {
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
        HideoutProgress = hideoutProgress;
    }

    public string BodyClass { get; }

    public RenderFlags Flags { get; }

    public bool DenseMode => Flags.DenseMode;

    public bool ShowObjectiveDetails => Flags.ShowObjectiveDetails;

    public bool ShowItemObjectives => Flags.ShowItemObjectives;

    public bool GraphCompactMode => Flags.GraphCompactMode;

    public bool HideCompleted { get; }

    public bool HideLocked { get; }

    public QuestTreeIndexResponseDto? Snapshot { get; }

    public IReadOnlyList<Row> AllRows { get; }

    public IReadOnlyList<Row> Rows { get; }

    public QuestBoardViewSelection ViewSelection { get; }

    public string View { get; }

    public string? Trader { get; }

    public string? Map { get; }

    public string? ProgressTab { get; }

    public IReadOnlyList<string> TraderIds { get; }

    public IReadOnlyDictionary<string, string> TraderNameById { get; }

    public IReadOnlyList<string> MapIds { get; }

    public bool HasUnresolvedMapBucket { get; }

    public Func<string, string> MapDisplayName { get; }

    public Func<string, string?> GlobalLocaleValue { get; }

    public Func<string, bool> IsSpecialItemTpl { get; }

    public IReadOnlyDictionary<string, string> TraderAvatarById { get; }

    public QuestIndexProvider.IndexBuildStateSnapshot? IndexState { get; }

    public HideoutProgressResponseDto? HideoutProgress { get; }

    internal static RenderContext ForQuestBoardPage(
        string bodyClass,
        RenderFlags flags,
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
        QuestIndexProvider.IndexBuildStateSnapshot? indexState = null,
        HideoutProgressResponseDto? hideoutProgress = null)
    {
        var fullBodyClass = AppendFlagBodyClasses(bodyClass, flags);

        return new RenderContext(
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
            indexState: indexState,
            hideoutProgress: hideoutProgress);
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
    }
}
