namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardRoutes
{
    public const string UiRoot = "/questboard";
    public const string ControllerRoot = "questboard";

    public static string Root => UiRoot;


    public static string UnderRoot(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return UiRoot;
        }

        return relativePath[0] == '/'
            ? $"{UiRoot}{relativePath}"
            : $"{UiRoot}/{relativePath}";
    }
}
