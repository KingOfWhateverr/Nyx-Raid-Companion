namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Coarse objective progress state used by the status snapshot endpoint.
/// </summary>
public enum ObjectiveProgressState
{
    /// <summary>
    /// Objective is complete.
    /// </summary>
    Complete = 0,

    /// <summary>
    /// Objective is in progress.
    /// </summary>
    InProgress = 1,

    /// <summary>
    /// Objective progress is unknown.
    /// </summary>
    Unknown = 2,
}
