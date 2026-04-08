using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Models;

public sealed record HideoutProgressResponseDto(
    IReadOnlyList<HideoutAreaProgressDto> Areas);

public sealed record HideoutAreaProgressDto(
    int Type,
    string Name,
    int CurrentLevel,
    int MaxLevel,
    double Progress01,
    bool IsConstructing,
    string CurrentStageDescription,
    HideoutNextStageDto? NextStage,
    IReadOnlyList<HideoutNextStageDto> UpcomingStages);

public sealed record HideoutNextStageDto(
    int Level,
    string Description,
    IReadOnlyList<HideoutRequirementDto> Requirements);

public sealed record HideoutRequirementDto(
    string Kind,
    string Display,
    int? Required,
    int? Current,
    bool IsMet,
    bool RequiresFoundInRaid);
