using System;

namespace NyxsQuestTracker.Core.Indexing;

/// <summary>
/// Thrown when authoritative quest data violates invariants required by Nyx's Quest Tracker.
/// </summary>
public sealed class QuestDataBoundsException : Exception
{
    /// <summary>
    /// Creates a bounds exception with optional quest-condition diagnostics.
    /// </summary>
    /// <param name="message">Exception message describing the bounds violation.</param>
    /// <param name="questId">Optional quest id associated with the violation.</param>
    /// <param name="category">Optional category label for the violation.</param>
    /// <param name="conditionType">Optional condition type that caused the violation.</param>
    /// <param name="path">Optional traversal path to the offending node.</param>
    /// <param name="rawJsonExcerpt">Optional raw JSON excerpt for diagnostics.</param>
    /// <param name="innerException">Optional inner exception.</param>
    public QuestDataBoundsException(
        string message,
        string? questId = null,
        string? category = null,
        string? conditionType = null,
        string? path = null,
        string? rawJsonExcerpt = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        QuestId = questId;
        Category = category;
        ConditionType = conditionType;
        Path = path;
        RawJsonExcerpt = rawJsonExcerpt;
    }

    /// <summary>Optional quest id associated with the violation.</summary>
    public string? QuestId { get; }

    /// <summary>
    /// Optional category label (e.g., finish/start/fail/visibility/counter) used by callers.
    /// </summary>
    public string? Category { get; }

    /// <summary>Optional condition type associated with the violation.</summary>
    public string? ConditionType { get; }

    /// <summary>
    /// Optional traversal path used to identify which node violated bounds.
    /// </summary>
    public string? Path { get; }

    /// <summary>Optional raw JSON excerpt for diagnostics.</summary>
    public string? RawJsonExcerpt { get; }
}
