using System.Collections.Generic;

namespace NyxRaidCompanion.Core.Status;

public sealed record QuestStatusProjection(
    string IndexVersion,
    IReadOnlyList<QuestStatusProjectionQuest> Quests,
    int QuestCount,
    int ObjectiveCount);

public sealed record QuestStatusProjectionQuest(
    string QuestId,
    IReadOnlyList<QuestStatusProjectionObjective> Objectives);

public sealed record QuestStatusProjectionObjective(
    string ObjectiveId,
    string ConditionId,
    string? QuestType,
    int RequiredCount);
