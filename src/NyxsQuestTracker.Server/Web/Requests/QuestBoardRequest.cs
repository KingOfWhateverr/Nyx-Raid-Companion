namespace NyxsQuestTracker.Server.Web.Requests;

internal readonly record struct QuestBoardRequest(
    string? Trader,
    string? Map,
    string? View,
    string? Progress)
{
    internal static QuestBoardRequest Empty => new(null, null, null, null);
}
