using System;

namespace NyxsQuestTracker.Core.Indexing;

/// <summary>
/// Thrown when authoritative quest data violates invariants required by Nyx's Quest Tracker.
/// </summary>
public sealed class QuestDataBoundsException : Exception
{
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

    public string? QuestId { get; }

    /// <summary>
    /// Optional category label (e.g., finish/start/fail/visibility/counter) used by callers.
    /// </summary>
    public string? Category { get; }

    public string? ConditionType { get; }

    /// <summary>
    /// Optional traversal path used to identify which node violated bounds.
    /// </summary>
    public string? Path { get; }

    public string? RawJsonExcerpt { get; }
}
