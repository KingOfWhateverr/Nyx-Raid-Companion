using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record StoryIndexResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("storyIndexVersion")] string StoryIndexVersion,
    [property: JsonPropertyName("locale")] string Locale,
    [property: JsonPropertyName("generatedAtUtc")] DateTimeOffset GeneratedAtUtc,
    [property: JsonPropertyName("chapters")] IReadOnlyList<StoryChapterDto> Chapters,
    [property: JsonPropertyName("endings")] IReadOnlyList<StoryEndingDto> Endings,
    [property: JsonPropertyName("evidenceCatalog")] StoryEvidenceCatalogDto EvidenceCatalog,
    [property: JsonPropertyName("tapes")] IReadOnlyList<StoryTapeDto> Tapes,
    [property: JsonPropertyName("decisionForks")] IReadOnlyList<StoryDecisionForkDto> DecisionForks,
    [property: JsonPropertyName("sideTaskImpacts")] IReadOnlyList<StorySideTaskImpactDto> SideTaskImpacts,
    [property: JsonPropertyName("traderUnlocks")] IReadOnlyList<StoryTraderUnlockDto> TraderUnlocks,
    [property: JsonPropertyName("locationUnlocks")] IReadOnlyList<StoryLocationUnlockDto> LocationUnlocks,
    [property: JsonPropertyName("advisories")] IReadOnlyList<StoryFieldAdvisoryDto> Advisories);

public sealed record StoryChapterDto(
    [property: JsonPropertyName("chapterId")] string ChapterId,
    [property: JsonPropertyName("order")] int Order,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("noteCount")] int NoteCount,
    [property: JsonPropertyName("failPointCount")] int FailPointCount,
    [property: JsonPropertyName("majorEvidenceIds")] IReadOnlyList<string> MajorEvidenceIds,
    [property: JsonPropertyName("steps")] IReadOnlyList<StoryStepDto> Steps,
    [property: JsonPropertyName("imageUrl"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ImageUrl = null);

public sealed record StoryStepDto(
    [property: JsonPropertyName("stepId")] string StepId,
    [property: JsonPropertyName("order")] int Order,
    [property: JsonPropertyName("chapterId")] string ChapterId,
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("traderName")] string TraderName,
    [property: JsonPropertyName("map")] MapRefDto? Map,
    [property: JsonPropertyName("isFinisher")] bool IsFinisher,
    [property: JsonPropertyName("isHidden")] bool IsHidden,
    [property: JsonPropertyName("isOptional")] bool IsOptional,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("objectives")] IReadOnlyList<StoryObjectiveDto> Objectives,
    [property: JsonPropertyName("startRequirements")] IReadOnlyList<TaskStartRequirementDto> StartRequirements,
    [property: JsonPropertyName("failTriggers")] IReadOnlyList<StoryFailTriggerDto> FailTriggers,
    [property: JsonPropertyName("notes")] IReadOnlyList<StoryNoteDto> Notes,
    [property: JsonPropertyName("decisionForkId")] string? DecisionForkId,
    [property: JsonPropertyName("advisoryIds")] IReadOnlyList<string> AdvisoryIds);

public sealed record StoryObjectiveDto(
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("conditionType")] string ConditionType,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("hintText")] string? HintText,
    [property: JsonPropertyName("targetId")] string? TargetId,
    [property: JsonPropertyName("targetName")] string? TargetName,
    [property: JsonPropertyName("requiredCount")] double RequiredCount,
    [property: JsonPropertyName("isCompletableItem")] bool IsCompletableItem,
    [property: JsonPropertyName("isTape")] bool IsTape,
    [property: JsonPropertyName("variableGroupId")] string? VariableGroupId,
    [property: JsonPropertyName("noteId")] string? NoteId,
    [property: JsonPropertyName("parentId")] string? ParentId,
    [property: JsonPropertyName("map")] MapRefDto? Map,
    [property: JsonPropertyName("requiredItems")] IReadOnlyList<TaskItemRequirementDto> RequiredItems,
    [property: JsonPropertyName("compareMethod")] string? CompareMethod = null,
    [property: JsonPropertyName("showCounter")] bool ShowCounter = true,
    [property: JsonPropertyName("isOptional")] bool IsOptional = false,
    [property: JsonPropertyName("requiredStatuses")] IReadOnlyList<int>? RequiredStatuses = null,
    [property: JsonPropertyName("visibilityConditionIds")] IReadOnlyList<string>? VisibilityConditionIds = null);

public sealed record StoryFailTriggerDto(
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("triggerKind")] string TriggerKind,
    [property: JsonPropertyName("severity")] string Severity,
    [property: JsonPropertyName("sourceStepId")] string SourceStepId,
    [property: JsonPropertyName("targetId")] string? TargetId,
    [property: JsonPropertyName("targetLabel")] string? TargetLabel,
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("affectedEndingIds")] IReadOnlyList<string> AffectedEndingIds,
    [property: JsonPropertyName("affectedEvidenceIds")] IReadOnlyList<string> AffectedEvidenceIds);

public sealed record StoryNoteDto(
    [property: JsonPropertyName("noteId")] string NoteId,
    [property: JsonPropertyName("stage")] string Stage,
    [property: JsonPropertyName("conditionId")] string? ConditionId,
    [property: JsonPropertyName("text")] string Text);

public sealed record StoryEndingDto(
    [property: JsonPropertyName("endingId")] string EndingId,
    [property: JsonPropertyName("systemName")] string SystemName,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("subtitle")] string Subtitle,
    [property: JsonPropertyName("finaleStepId")] string FinaleStepId,
    [property: JsonPropertyName("consequences")] IReadOnlyList<string> Consequences,
    [property: JsonPropertyName("rewards")] IReadOnlyList<TaskRewardDto> Rewards);

public sealed record StoryEvidenceCatalogDto(
    [property: JsonPropertyName("majorGroupId")] string MajorGroupId,
    [property: JsonPropertyName("majorRequiredCount")] int MajorRequiredCount,
    [property: JsonPropertyName("minorGroupId")] string MinorGroupId,
    [property: JsonPropertyName("majorItems")] IReadOnlyList<StoryEvidenceItemDto> MajorItems,
    [property: JsonPropertyName("minorItems")] IReadOnlyList<StoryEvidenceItemDto> MinorItems);

public sealed record StoryEvidenceItemDto(
    [property: JsonPropertyName("variableId")] string VariableId,
    [property: JsonPropertyName("itemTpl")] string ItemTpl,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("tier")] string Tier,
    [property: JsonPropertyName("isTape")] bool IsTape,
    [property: JsonPropertyName("chapterId")] string? ChapterId,
    [property: JsonPropertyName("chapterName")] string? ChapterName,
    [property: JsonPropertyName("sourceStepId")] string? SourceStepId,
    [property: JsonPropertyName("missableWarning")] string? MissableWarning);

public sealed record StoryTapeDto(
    [property: JsonPropertyName("tapeId")] string TapeId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("chapterId")] string? ChapterId,
    [property: JsonPropertyName("chapterName")] string? ChapterName,
    [property: JsonPropertyName("stepIds")] IReadOnlyList<string> StepIds,
    [property: JsonPropertyName("isKermanEvidence")] bool IsKermanEvidence,
    [property: JsonPropertyName("evidenceTier")] string? EvidenceTier,
    [property: JsonPropertyName("hazardSeverity")] string? HazardSeverity,
    [property: JsonPropertyName("hazardNote")] string? HazardNote,
    [property: JsonPropertyName("subtitles")] IReadOnlyList<StoryTapeSubtitleDto> Subtitles);

public sealed record StoryTapeSubtitleDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("start")] double Start,
    [property: JsonPropertyName("end")] double End,
    [property: JsonPropertyName("text")] string Text);

public sealed record StoryDecisionForkDto(
    [property: JsonPropertyName("forkId")] string ForkId,
    [property: JsonPropertyName("chapterId")] string ChapterId,
    [property: JsonPropertyName("stepId")] string StepId,
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("traderName")] string TraderName,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("isPointOfNoReturn")] bool IsPointOfNoReturn,
    [property: JsonPropertyName("options")] IReadOnlyList<StoryDecisionOptionDto> Options);

public sealed record StoryDecisionOptionDto(
    [property: JsonPropertyName("optionId")] string OptionId,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("confirmationText")] string ConfirmationText,
    [property: JsonPropertyName("variableId")] string? VariableId,
    [property: JsonPropertyName("variableValue")] int? VariableValue,
    [property: JsonPropertyName("outcomeSummary")] string OutcomeSummary,
    [property: JsonPropertyName("leadsToEndingIds")] IReadOnlyList<string> LeadsToEndingIds,
    [property: JsonPropertyName("locksOutEndingIds")] IReadOnlyList<string> LocksOutEndingIds);

public sealed record StorySideTaskImpactDto(
    [property: JsonPropertyName("sideTaskId")] string SideTaskId,
    [property: JsonPropertyName("sideTaskTitle")] string SideTaskTitle,
    [property: JsonPropertyName("impactKind")] string ImpactKind,
    [property: JsonPropertyName("severity")] string Severity,
    [property: JsonPropertyName("chapterId")] string ChapterId,
    [property: JsonPropertyName("chapterName")] string ChapterName,
    [property: JsonPropertyName("affectedStepId")] string AffectedStepId,
    [property: JsonPropertyName("affectedEndingIds")] IReadOnlyList<string> AffectedEndingIds,
    [property: JsonPropertyName("summary")] string Summary);

public sealed record StoryTraderUnlockDto(
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("traderName")] string TraderName,
    [property: JsonPropertyName("chapterId")] string ChapterId,
    [property: JsonPropertyName("chapterName")] string ChapterName,
    [property: JsonPropertyName("stepId")] string StepId,
    [property: JsonPropertyName("stepTitle")] string StepTitle);

public sealed record StoryLocationUnlockDto(
    [property: JsonPropertyName("mapId")] string MapId,
    [property: JsonPropertyName("mapName")] string MapName,
    [property: JsonPropertyName("sourceKind")] string SourceKind,
    [property: JsonPropertyName("chapterId")] string? ChapterId,
    [property: JsonPropertyName("sourceId")] string SourceId,
    [property: JsonPropertyName("sourceTitle")] string SourceTitle);

public sealed record StoryFieldAdvisoryDto(
    [property: JsonPropertyName("advisoryId")] string AdvisoryId,
    [property: JsonPropertyName("chapterId")] string? ChapterId,
    [property: JsonPropertyName("stepIds")] IReadOnlyList<string> StepIds,
    [property: JsonPropertyName("mapId")] string? MapId,
    [property: JsonPropertyName("severity")] string Severity,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("message")] string Message);

public sealed record StoryStatusResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("storyIndexVersion")] string StoryIndexVersion,
    [property: JsonPropertyName("storyStatusVersion")] string StoryStatusVersion,
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("unchanged")] bool Unchanged,
    [property: JsonPropertyName("chapters")] IReadOnlyList<StoryChapterLiveStatusDto> Chapters,
    [property: JsonPropertyName("stepStatuses")] IReadOnlyDictionary<string, StoryStepLiveStatusDto> StepStatuses,
    [property: JsonPropertyName("variables")] IReadOnlyDictionary<string, int> Variables,
    [property: JsonPropertyName("completableItems")] IReadOnlyDictionary<string, string> CompletableItems,
    [property: JsonPropertyName("unlockedNoteIds")] IReadOnlyList<string> UnlockedNoteIds,
    [property: JsonPropertyName("unlockedLocations")] IReadOnlyList<string> UnlockedLocations,
    [property: JsonPropertyName("endingStates")] IReadOnlyList<StoryEndingLiveStatusDto> EndingStates,
    [property: JsonPropertyName("evidenceStates")] IReadOnlyDictionary<string, string> EvidenceStates,
    [property: JsonPropertyName("tapeStates")] IReadOnlyDictionary<string, string> TapeStates,
    [property: JsonPropertyName("activeHazards")] IReadOnlyList<StoryActiveHazardDto> ActiveHazards,
    [property: JsonPropertyName("majorEvidenceDelivered")] int MajorEvidenceDelivered,
    [property: JsonPropertyName("majorEvidenceLost")] int MajorEvidenceLost,
    [property: JsonPropertyName("majorEvidenceRequired")] int MajorEvidenceRequired,
    [property: JsonPropertyName("minorEvidenceDelivered")] int MinorEvidenceDelivered,
    [property: JsonPropertyName("armoredCaseChoice")] string ArmoredCaseChoice,
    [property: JsonPropertyName("intelCenterLevel")] int IntelCenterLevel,
    [property: JsonPropertyName("fenceStanding")] double FenceStanding,
    [property: JsonPropertyName("btrStanding")] double BtrStanding);

public sealed record StoryStatusUnchangedResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("storyIndexVersion")] string StoryIndexVersion,
    [property: JsonPropertyName("storyStatusVersion")] string StoryStatusVersion,
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("unchanged")] bool Unchanged);

public sealed record StoryChapterLiveStatusDto(
    [property: JsonPropertyName("chapterId")] string ChapterId,
    [property: JsonPropertyName("status")] int Status,
    [property: JsonPropertyName("completedSteps")] int CompletedSteps,
    [property: JsonPropertyName("activeSteps")] int ActiveSteps,
    [property: JsonPropertyName("failedSteps")] int FailedSteps,
    [property: JsonPropertyName("totalSteps")] int TotalSteps);

public sealed record StoryStepLiveStatusDto(
    [property: JsonPropertyName("stepId")] string StepId,
    [property: JsonPropertyName("status")] int Status,
    [property: JsonPropertyName("completedConditionIds")] IReadOnlyList<string> CompletedConditionIds,
    [property: JsonPropertyName("conditionProgress")] IReadOnlyDictionary<string, StoryConditionProgressDto> ConditionProgress);

public sealed record StoryConditionProgressDto(
    [property: JsonPropertyName("current")] double Current,
    [property: JsonPropertyName("target")] double Target);

public sealed record StoryEndingLiveStatusDto(
    [property: JsonPropertyName("endingId")] string EndingId,
    [property: JsonPropertyName("systemName")] string SystemName,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("reasons")] IReadOnlyList<string> Reasons,
    [property: JsonPropertyName("estimatedRoubleCost")] long? EstimatedRoubleCost,
    [property: JsonPropertyName("majorEvidenceMargin")] int? MajorEvidenceMargin);

public sealed record StoryActiveHazardDto(
    [property: JsonPropertyName("hazardId")] string HazardId,
    [property: JsonPropertyName("severity")] string Severity,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("chapterId")] string? ChapterId,
    [property: JsonPropertyName("chapterName")] string? ChapterName,
    [property: JsonPropertyName("stepId")] string? StepId,
    [property: JsonPropertyName("mapId")] string? MapId,
    [property: JsonPropertyName("relatedSideTaskId")] string? RelatedSideTaskId,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("message")] string Message);
