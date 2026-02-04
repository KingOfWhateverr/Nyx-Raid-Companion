namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Quest status values used by EFT/SPT profiles and referenced by quest prerequisite/fail conditions.
/// Values match the canonical quest status table in the SPT modding reference.
/// </summary>
public enum QuestStatus
{
    /// <summary>
    /// Quest is locked and not yet eligible to become available.
    /// </summary>
    Locked = 0,

    /// <summary>
    /// Quest is eligible to be offered/started (prerequisites satisfied).
    /// </summary>
    AvailableForStart = 1,

    /// <summary>
    /// Quest has been accepted and is currently active.
    /// </summary>
    Started = 2,

    /// <summary>
    /// Quest objectives are complete and the quest is ready to be turned in.
    /// </summary>
    AvailableForFinish = 3,

    /// <summary>
    /// Quest completed successfully.
    /// </summary>
    Success = 4,

    /// <summary>
    /// Quest failed.
    /// </summary>
    Fail = 5,

    /// <summary>
    /// Quest failed but is restartable.
    /// </summary>
    FailRestartable = 6,

    /// <summary>
    /// Quest is marked as failed.
    /// </summary>
    MarkedAsFailed = 7,

    /// <summary>
    /// Quest expired.
    /// </summary>
    Expired = 8,

    /// <summary>
    /// Quest is not yet available; becomes available after a delay.
    /// </summary>
    AvailableAfter = 9,
}

/// <summary>
/// Helpers for working with <see cref="QuestStatus"/> integer values used by the profile/DB.
/// </summary>
public static class QuestStatusExtensions
{
    /// <summary>
    /// Returns <see langword="true"/> if the integer maps to a known <see cref="QuestStatus"/> value.
    /// </summary>
    public static bool TryFromInt(int value, out QuestStatus status)
    {
        if (value is >= 0 and <= 9)
        {
            status = (QuestStatus)value;
            return true;
        }

        status = default;
        return false;
    }
}
