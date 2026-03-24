namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static class QuestBoardViewDispatch
{
    internal const string MapView = "map";
    internal const string TraderView = "trader";
    internal const string NameView = "name";
    internal const string GlobalGraphView = "globalgraph";
    internal const string ProgressView = "progress";
    internal const string SettingsView = "settings";

    internal const string ItemsProgressTab = "items";
    internal const string QuestsProgressTab = "quests";
    internal const string SkillsProgressTab = "skills";
    internal const string HideoutProgressTab = "hideout";
    internal const string GunsmithProgressTab = "gunsmith";

    internal static QuestBoardViewSelection Parse(string? rawView, string? rawProgressTab)
        => QuestBoardViewSelection.Parse(rawView, rawProgressTab);

    internal static string GetViewValue(QuestBoardViewKey viewKey)
        => QuestBoardViewSelection.GetCanonicalViewValue(viewKey);

    internal static string? GetProgressTabValue(QuestBoardProgressTabKey progressTabKey)
        => QuestBoardViewSelection.GetCanonicalProgressTabValue(progressTabKey);
}
