using System.Collections.Generic;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Server.Indexing;

public sealed record EventTaskGraphNode(
    string TaskId,
    IReadOnlyList<string> PrerequisiteTaskIds);

public sealed record EventTaskGateDefinition(
    string TaskId,
    IReadOnlyList<string> Categories);

public enum EventTaskCategoryHintSource
{
    Legacy = 0,
    Explicit = 1
}

public sealed record EventTaskCategoryHint(
    string TaskId,
    string Category,
    EventTaskCategoryHintSource Source);

public sealed record EventTaskClassificationSnapshot(
    string Revision,
    IReadOnlyList<EventTaskGateDefinition> InjectedGates,
    IReadOnlyList<EventTaskGateDefinition> AdditionalGates,
    IReadOnlyList<EventTaskCategoryHint> CategoryHints);

public sealed record EventTaskClassificationResult(
    string Revision,
    IReadOnlyDictionary<string, TaskEventMetadataDto> MetadataByTaskId);

internal static class EventTaskCategoryTokens
{
    internal const string General = "general";
    internal const string Christmas = "christmas";
    internal const string Halloween = "halloween";
    internal const string MortarStrikes = "mortarStrikes";
}
