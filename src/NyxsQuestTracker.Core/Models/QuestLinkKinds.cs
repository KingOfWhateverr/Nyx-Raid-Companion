namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Canonical string values for <see cref="QuestLinkDto.Kind"/>.
/// </summary>
public static class QuestLinkKinds
{
    /// <summary>
    /// Link derived from <c>conditions.AvailableForStart</c> where <c>conditionType == "Quest"</c>.
    /// Interpreted as: this quest requires the target quest to be in one of the provided statuses.
    /// </summary>
    public const string Prerequisite = "Prerequisite";

    /// <summary>
    /// Link derived from <c>conditions.Fail</c> where <c>conditionType == "Quest"</c>.
    /// Interpreted as: this quest fails when the target quest enters one of the provided statuses.
    /// </summary>
    public const string FailsWhenTargetStatus = "FailsWhenTargetStatus";

    /// <summary>
    /// Link derived from Lightkeeper dialogue.json triggers/actions.
    /// Interpreted as: this quest is implicitly gated by the target quest via dialogue visibility.
    /// </summary>
    public const string DialoguePrerequisite = "DialoguePrerequisite";
}
