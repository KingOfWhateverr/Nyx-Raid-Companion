using System;

namespace NyxsQuestTracker.Server.Web.Requests;

/// <summary>
/// Parsed request parameters for the QuestBoard UI.
/// This is intentionally transport-agnostic (no HttpContext dependency).
/// </summary>
internal readonly record struct QuestBoardRequest(
    string? Trader,
    string? Map,
    string? View)
{
    internal static QuestBoardRequest Empty => new(null, null, null);

    internal string EffectiveView => string.IsNullOrWhiteSpace(View) ? "map" : View!;
}
