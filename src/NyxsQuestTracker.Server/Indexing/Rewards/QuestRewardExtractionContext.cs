using System.Collections.Generic;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class QuestRewardExtractionContext
{
    public QuestRewardExtractionContext(
        QuestRewardHandlerContext helpers,
        string? defaultTraderId,
        IReadOnlyList<string> notificationPopupSummaries)
    {
        Helpers = helpers;
        DefaultTraderId = defaultTraderId;
        NotificationPopupSummaries = notificationPopupSummaries;
    }

    public QuestRewardHandlerContext Helpers { get; }

    public string? DefaultTraderId { get; }

    public IReadOnlyList<string> NotificationPopupSummaries { get; }
}
