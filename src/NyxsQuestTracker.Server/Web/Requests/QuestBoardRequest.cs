namespace NyxsQuestTracker.Server.Web.Requests;

/// <summary>
/// Parsed request parameters for the QuestBoard UI.
/// </summary>
/// <remarks>
/// Kept transport-agnostic so parsing stays separate from ASP.NET request objects.
/// </remarks>
internal readonly record struct QuestBoardRequest(
    string? Trader,
    string? Map,
    string? View,
    string? Progress)
{
    internal static QuestBoardRequest Empty => new(null, null, null, null);
}
