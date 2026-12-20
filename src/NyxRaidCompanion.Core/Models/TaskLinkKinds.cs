namespace NyxRaidCompanion.Core.Models;

public static class TaskLinkKinds
{
    // conditions.AvailableForStart task prerequisite.
    public const string Prerequisite = "Prerequisite";

    // conditions.Fail task dependency that causes this task to fail when the target hits one of the listed statuses.
    public const string FailsWhenTargetStatus = "FailsWhenTargetStatus";
}
