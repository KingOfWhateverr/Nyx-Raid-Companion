namespace NyxsQuestTracker.Core.Models;

public static class QuestLinkKinds
{
    // conditions.AvailableForStart quest prerequisite.
    public const string Prerequisite = "Prerequisite";

    // conditions.Fail quest dependency that causes this quest to fail when the target hits one of the listed statuses.
    public const string FailsWhenTargetStatus = "FailsWhenTargetStatus";
}
