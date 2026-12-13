namespace NyxRaidCompanion.Core.Models;

// Values match EFT/SPT quest status ids because profile data and prerequisite/fail checks use the numeric form.
public enum QuestStatus
{
    Locked = 0,
    AvailableForStart = 1,
    Started = 2,
    AvailableForFinish = 3,
    Success = 4,
    Fail = 5,
    FailRestartable = 6,
    MarkedAsFailed = 7,
    Expired = 8,
    AvailableAfter = 9,
}
