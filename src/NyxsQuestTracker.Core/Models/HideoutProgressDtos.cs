using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Hideout upgrade progress snapshot.
/// </summary>
public sealed record HideoutProgressResponseDto(
    IReadOnlyList<HideoutAreaProgressDto> Areas);

/// <summary>
/// Summary + detail for a single hideout area.
/// </summary>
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

/// <summary>
/// Next upgrade stage details.
/// </summary>
public sealed record HideoutNextStageDto(
    int Level,
    string Description,
    IReadOnlyList<HideoutRequirementDto> Requirements);

/// <summary>
/// Evaluated requirement for a stage.
/// </summary>
public sealed record HideoutRequirementDto(
    string Kind,
    string Display,
    int? Required,
    int? Current,
    bool IsMet,
    bool RequiresFoundInRaid);
