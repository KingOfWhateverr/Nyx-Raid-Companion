using System;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal enum QuestBoardViewKey
{
    Map,
    Trader,
    Name,
    GlobalGraph,
    Progress,
    Settings,
}

internal enum QuestBoardProgressTabKey
{
    Items,
    Quests,
    Skills,
    Hideout,
    Gunsmith,
    Unknown,
}

internal sealed class QuestBoardViewSelection
{
    private QuestBoardViewSelection(
        QuestBoardViewKey viewKey,
        QuestBoardProgressTabKey progressTabKey,
        string canonicalViewValue,
        string? canonicalProgressTabValue,
        bool hasUnknownProgressTab)
    {
        ViewKey = viewKey;
        ProgressTabKey = progressTabKey;
        CanonicalViewValue = canonicalViewValue;
        CanonicalProgressTabValue = canonicalProgressTabValue;
        HasUnknownProgressTab = hasUnknownProgressTab;
    }

    public QuestBoardViewKey ViewKey { get; }

    public QuestBoardProgressTabKey ProgressTabKey { get; }

    public string CanonicalViewValue { get; }

    public string? CanonicalProgressTabValue { get; }

    public bool IsProgressView => ViewKey == QuestBoardViewKey.Progress;

    public bool IsTableView =>
        ViewKey == QuestBoardViewKey.Map ||
        ViewKey == QuestBoardViewKey.Trader ||
        ViewKey == QuestBoardViewKey.Name;

    public bool HasUnknownProgressTab { get; }

    public static QuestBoardViewSelection Parse(string? rawView, string? rawProgress)
    {
        var viewKey = ParseViewKey(rawView);
        var canonicalViewValue = GetCanonicalViewValue(viewKey);

        var progressTabKey = QuestBoardProgressTabKey.Items;
        var canonicalProgressTabValue = (string?)null;
        var hasUnknownProgressTab = false;

        if (viewKey == QuestBoardViewKey.Progress)
        {
            progressTabKey = ParseProgressTabKey(rawProgress);
            hasUnknownProgressTab = progressTabKey == QuestBoardProgressTabKey.Unknown;
            canonicalProgressTabValue = GetCanonicalProgressTabValue(progressTabKey);
        }

        return new QuestBoardViewSelection(
            viewKey,
            progressTabKey,
            canonicalViewValue,
            canonicalProgressTabValue,
            hasUnknownProgressTab);
    }

    public static string GetCanonicalViewValue(QuestBoardViewKey viewKey)
        => viewKey switch
        {
            QuestBoardViewKey.Map => "map",
            QuestBoardViewKey.Trader => "trader",
            QuestBoardViewKey.Name => "name",
            QuestBoardViewKey.GlobalGraph => "globalgraph",
            QuestBoardViewKey.Progress => "progress",
            QuestBoardViewKey.Settings => "settings",
            _ => "map",
        };

    public static string? GetCanonicalProgressTabValue(QuestBoardProgressTabKey progressTabKey)
        => progressTabKey switch
        {
            QuestBoardProgressTabKey.Items => "items",
            QuestBoardProgressTabKey.Quests => "quests",
            QuestBoardProgressTabKey.Skills => "skills",
            QuestBoardProgressTabKey.Hideout => "hideout",
            QuestBoardProgressTabKey.Gunsmith => "gunsmith",
            _ => null,
        };

    private static QuestBoardViewKey ParseViewKey(string? rawView)
    {
        var view = rawView?.Trim();

        if (string.IsNullOrWhiteSpace(view))
        {
            return QuestBoardViewKey.Map;
        }

        if (string.Equals(view, "trader", StringComparison.OrdinalIgnoreCase))
        {
            return QuestBoardViewKey.Trader;
        }

        if (string.Equals(view, "name", StringComparison.OrdinalIgnoreCase))
        {
            return QuestBoardViewKey.Name;
        }

        if (string.Equals(view, "globalgraph", StringComparison.OrdinalIgnoreCase))
        {
            return QuestBoardViewKey.GlobalGraph;
        }

        if (string.Equals(view, "progress", StringComparison.OrdinalIgnoreCase))
        {
            return QuestBoardViewKey.Progress;
        }

        if (string.Equals(view, "settings", StringComparison.OrdinalIgnoreCase))
        {
            return QuestBoardViewKey.Settings;
        }

        if (string.Equals(view, "map", StringComparison.OrdinalIgnoreCase))
        {
            return QuestBoardViewKey.Map;
        }

        return QuestBoardViewKey.Map;
    }

    private static QuestBoardProgressTabKey ParseProgressTabKey(string? rawProgress)
    {
        var progress = rawProgress?.Trim();

        if (string.IsNullOrWhiteSpace(progress))
        {
            return QuestBoardProgressTabKey.Items;
        }

        if (string.Equals(progress, "items", StringComparison.OrdinalIgnoreCase))
        {
            return QuestBoardProgressTabKey.Items;
        }

        if (string.Equals(progress, "quests", StringComparison.OrdinalIgnoreCase))
        {
            return QuestBoardProgressTabKey.Quests;
        }

        if (string.Equals(progress, "skills", StringComparison.OrdinalIgnoreCase))
        {
            return QuestBoardProgressTabKey.Skills;
        }

        if (string.Equals(progress, "hideout", StringComparison.OrdinalIgnoreCase))
        {
            return QuestBoardProgressTabKey.Hideout;
        }

        if (string.Equals(progress, "gunsmith", StringComparison.OrdinalIgnoreCase))
        {
            return QuestBoardProgressTabKey.Gunsmith;
        }

        return QuestBoardProgressTabKey.Unknown;
    }
}
