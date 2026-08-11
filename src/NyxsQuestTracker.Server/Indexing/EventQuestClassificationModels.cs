using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

public sealed record EventQuestGraphNode(
    string QuestId,
    IReadOnlyList<string> PrerequisiteQuestIds);

public sealed record EventQuestGateDefinition(
    string QuestId,
    IReadOnlyList<string> Categories);

public enum EventQuestCategoryHintSource
{
    Legacy = 0,
    Explicit = 1
}

public sealed record EventQuestCategoryHint(
    string QuestId,
    string Category,
    EventQuestCategoryHintSource Source);

public sealed record EventQuestClassificationSnapshot(
    string Revision,
    IReadOnlyList<EventQuestGateDefinition> InjectedGates,
    IReadOnlyList<EventQuestGateDefinition> AdditionalGates,
    IReadOnlyList<EventQuestCategoryHint> CategoryHints);

public sealed record EventQuestClassificationResult(
    string Revision,
    IReadOnlyDictionary<string, QuestEventMetadataDto> MetadataByQuestId);

internal static class EventQuestCategoryTokens
{
    internal const string General = "general";
    internal const string Christmas = "christmas";
    internal const string Halloween = "halloween";
    internal const string MortarStrikes = "mortarStrikes";
}
