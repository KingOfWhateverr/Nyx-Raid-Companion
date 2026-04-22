using System;

namespace NyxsQuestTracker.Core.Indexing;

/// <summary>
/// Thrown when quest data is missing fields the tracker depends on.
/// </summary>
public sealed class QuestDataBoundsException : Exception
{
    /// <summary>
    /// Creates a bounds exception with optional quest-condition diagnostics.
    /// </summary>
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

    /// <summary>Quest id tied to the failure, if known.</summary>
    public string? QuestId { get; }

    /// <summary>Caller-supplied category such as finish, start, fail, visibility, or counter.</summary>
    public string? Category { get; }

    /// <summary>Condition type tied to the failure, if known.</summary>
    public string? ConditionType { get; }

    /// <summary>Traversal path for the offending node, if available.</summary>
    public string? Path { get; }

    /// <summary>Raw JSON excerpt kept for diagnostics.</summary>
    public string? RawJsonExcerpt { get; }
}
