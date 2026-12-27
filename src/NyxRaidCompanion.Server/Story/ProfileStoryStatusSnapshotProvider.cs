using System.Globalization;
using System.Text;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using NyxRaidCompanion.Core.Story;
using NyxRaidCompanion.Core.Traders;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Story;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileStoryStatusSnapshotProvider(StoryIndexProvider provider, RaidBoardSnapshotCache cache)
{
    internal StoryStatusResponseDto Get(SelectedPmcProfileResult selected)
    {
        var index = provider.Get();
        if (index.Chapters.Count == 0)
        {
            return Empty(selected.ProfileId, index.ApiVersion, index.StoryIndexVersion);
        }

        return cache.GetOrCreate("story", selected.ProfileId, TimeSpan.FromSeconds(2), () => Build(index, selected, provider.GetVariableGroupMembers()), entry => entry.StoryIndexVersion == index.StoryIndexVersion);
    }

    internal static StoryStatusResponseDto Empty(string profileId, string? apiVersion = null, string? storyIndexVersion = null)
        => new(
            ApiVersion: string.IsNullOrWhiteSpace(apiVersion) ? RaidBoardVersions.ApiVersion : apiVersion,
            StoryIndexVersion: storyIndexVersion ?? string.Empty,
            StoryStatusVersion: string.Empty,
            ProfileId: profileId,
            Unchanged: false,
            Chapters: [],
            StepStatuses: new Dictionary<string, StoryStepLiveStatusDto>(StringComparer.OrdinalIgnoreCase),
            Variables: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            CompletableItems: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            UnlockedNoteIds: [],
            UnlockedLocations: [],
            EndingStates: [],
            EvidenceStates: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            TapeStates: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            ActiveHazards: [],
            MajorEvidenceDelivered: 0,
            MajorEvidenceLost: 0,
            MajorEvidenceRequired: 0,
            MinorEvidenceDelivered: 0,
            ArmoredCaseChoice: string.Empty,
            IntelCenterLevel: 0,
            FenceStanding: 0d,
            BtrStanding: 0d);

    internal static object Response(StoryStatusResponseDto dto, string? known)
    {
        if (!string.IsNullOrEmpty(dto.StoryStatusVersion)
            && string.Equals(dto.StoryStatusVersion, known, StringComparison.OrdinalIgnoreCase))
        {
            return new StoryStatusUnchangedResponseDto(
                ApiVersion: dto.ApiVersion,
                StoryIndexVersion: dto.StoryIndexVersion,
                StoryStatusVersion: dto.StoryStatusVersion,
                ProfileId: dto.ProfileId,
                Unchanged: true);
        }

        return dto;
    }

    internal static StoryStatusResponseDto Build(
        StoryIndexResponseDto index,
        SelectedPmcProfileResult selected,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? variableGroups = null)
    {
        if (index.Chapters.Count == 0)
        {
            return Empty(selected.ProfileId, index.ApiVersion, index.StoryIndexVersion);
        }

        var ids = StringComparer.OrdinalIgnoreCase;
        var pmc = selected.PmcData as PmcData;
        var tasks = (pmc?.Quests ?? []).GroupBy(task => task.QId.ToString(), ids).ToDictionary(group => group.Key, group => group.Last(), ids);
        var status = tasks.ToDictionary(entry => entry.Key, entry => (int)entry.Value.Status, ids);
        var variables = new Dictionary<string, int>(ids);
        if (variableGroups is { Count: > 0 })
        {
            foreach (var (groupId, members) in variableGroups)
            {
                if (variables.ContainsKey(groupId)) continue;
                var sum = 0;
                foreach (var memberId in members)
                {
                    if (variables.TryGetValue(memberId, out var val)) sum += val;
                }
                if (sum > 0) variables[groupId] = sum;
            }
        }
        var inventory = selected.GetInventory();
        var owned = inventory.Items.Where(item => inventory.GetGeneralLocation(item) != InventoryLocation.Excluded).Select(item => item.TemplateId).ToHashSet(ids);
        var steps = index.Chapters.SelectMany(chapter => chapter.Steps).DistinctBy(step => step.StepId, ids).ToArray();
        var complete = new Dictionary<string, string>(ids);
        var evidence = index.EvidenceCatalog.MajorItems.Concat(index.EvidenceCatalog.MinorItems);
        var tracked = steps.SelectMany(step => step.Objectives)
            .Where(objective => objective.IsCompletableItem)
            .Select(objective => objective.TargetId)
            .Concat(index.Tapes.Select(tape => tape.TapeId))
            .Concat(evidence.Select(item => item.ItemTpl));
        foreach (var id in tracked)
        {
            if (!string.IsNullOrEmpty(id)) complete.TryAdd(id, owned.Contains(id) ? "InInventory" : "Missing");
        }

        double Standing(string id)
        {
            if (id.Length != 24 || !id.All(Uri.IsHexDigit)) return 0;
            if (pmc?.TradersInfo?.TryGetValue(id, out var trader) != true) return 0;
            return trader?.Standing ?? 0;
        }
        var level = pmc?.Hideout?.Areas?.FirstOrDefault(area => area.Type == HideoutAreas.IntelligenceCenter)?.Level ?? 0;
        var profile = new StoryProfileSnapshot(
            StepStatuses: status, SideTaskStatuses: status, Variables: variables, CompletableItems: complete,
            AchievedEndingIds: new HashSet<string>(ids), InventoryItemTpls: owned,
            IntelCenterLevel: level, FenceStanding: Standing(TraderIdentityRegistry.Fence),
            BtrStanding: Standing(TraderIdentityRegistry.BtrDriver));
        var evaluation = StoryEndingViabilityEvaluator.Evaluate(index, profile);
        var counters = (pmc?.TaskConditionCounters ?? []).ToDictionary(entry => entry.Key.ToString(), entry => entry.Value?.Value ?? 0, ids);
        var live = steps.ToDictionary(step => step.StepId, step =>
        {
            var stepStatus = status.GetValueOrDefault(step.StepId);
            // Only derive live condition completion once a step has started so locked future steps do not pre-check.
            var canEvaluateLive = stepStatus is (int)TaskStatus.Started or (int)TaskStatus.AvailableForFinish or (int)TaskStatus.Success;
            var done = (tasks.GetValueOrDefault(step.StepId)?.CompletedConditions ?? []).ToHashSet(ids);
            var progress = step.Objectives.DistinctBy(objective => objective.ConditionId, ids).ToDictionary(objective => objective.ConditionId, objective =>
            {
                var displayTarget = objective.ShowCounter ? objective.RequiredCount : 1d;
                if (done.Contains(objective.ConditionId))
                {
                    return new StoryConditionProgressDto(Current: displayTarget, Target: displayTarget);
                }

                // EFT evaluates GlobalVariableValue, Quest, CompletableItem, and TraderStanding live without mirroring them into CompletedConditions.
                switch (objective.ConditionType)
                {
                    case "GlobalVariableValue":
                        {
                            double actual = ids.Equals(objective.VariableGroupId, index.EvidenceCatalog.MajorGroupId)
                                ? evaluation.MajorEvidenceDelivered
                                : ids.Equals(objective.VariableGroupId, index.EvidenceCatalog.MinorGroupId)
                                    ? evaluation.MinorEvidenceDelivered
                                    : objective.TargetId != null
                                        ? variables.GetValueOrDefault(objective.TargetId)
                                        : 0d;
                            var eval = TaskLiveProgress.Evaluate(actual, objective.RequiredCount, objective.CompareMethod);
                            if (canEvaluateLive && eval.IsComplete)
                            {
                                done.Add(objective.ConditionId);
                            }
                            var current = !canEvaluateLive
                                ? 0d
                                : objective.ShowCounter
                                    ? eval.Current
                                    : eval.IsComplete ? 1d : 0d;
                            return new StoryConditionProgressDto(Current: current, Target: displayTarget);
                        }
                    case "Quest":
                        {
                            var linkedComplete = canEvaluateLive
                                && objective.TargetId != null
                                && tasks.TryGetValue(objective.TargetId, out var linked)
                                && (objective.RequiredStatuses is { Count: > 0 }
                                    ? objective.RequiredStatuses.Contains((int)linked.Status)
                                    : linked.Status == QuestStatusEnum.Success);
                            if (linkedComplete)
                            {
                                done.Add(objective.ConditionId);
                            }
                            return new StoryConditionProgressDto(Current: linkedComplete ? 1d : 0d, Target: 1d);
                        }
                    case "CompletableItem":
                        {
                            var itemComplete = canEvaluateLive
                                && objective.TargetId != null
                                && complete.GetValueOrDefault(objective.TargetId) == "Completed";
                            if (itemComplete)
                            {
                                done.Add(objective.ConditionId);
                            }
                            return new StoryConditionProgressDto(Current: itemComplete ? 1d : 0d, Target: 1d);
                        }
                    case "TraderStanding":
                        {
                            var actual = objective.TargetId != null ? Standing(objective.TargetId) : 0d;
                            var eval = TaskLiveProgress.Evaluate(actual, objective.RequiredCount, objective.CompareMethod);
                            if (canEvaluateLive && eval.IsComplete)
                            {
                                done.Add(objective.ConditionId);
                            }
                            var current = objective.ShowCounter
                                ? eval.Current
                                : (canEvaluateLive && eval.IsComplete ? 1d : 0d);
                            return new StoryConditionProgressDto(Current: current, Target: displayTarget);
                        }
                    default:
                        {
                            var current = objective.ShowCounter ? counters.GetValueOrDefault(objective.ConditionId) : 0d;
                            return new StoryConditionProgressDto(Current: current, Target: displayTarget);
                        }
                }
            }, ids);
            return new StoryStepLiveStatusDto(
            StepId: step.StepId,
            Status: stepStatus,
            CompletedConditionIds: done.Order(ids).ToArray(),
            ConditionProgress: progress);
        }, ids);
        var chapters = index.Chapters.Select(chapter => new StoryChapterLiveStatusDto(
            ChapterId: chapter.ChapterId,
            Status: status.GetValueOrDefault(chapter.ChapterId),
            CompletedSteps: chapter.Steps.Count(step => live[step.StepId].Status == (int)TaskStatus.Success),
            ActiveSteps: chapter.Steps.Count(step => live[step.StepId].Status is (int)TaskStatus.Started or (int)TaskStatus.AvailableForFinish),
            FailedSteps: chapter.Steps.Count(step => live[step.StepId].Status == (int)TaskStatus.Fail),
            TotalSteps: chapter.Steps.Count)).ToArray();
        var result = new StoryStatusResponseDto(
            ApiVersion: index.ApiVersion,
            StoryIndexVersion: index.StoryIndexVersion,
            StoryStatusVersion: "",
            ProfileId: selected.ProfileId,
            Unchanged: false,
            Chapters: chapters,
            StepStatuses: live,
            Variables: variables,
            CompletableItems: complete,
            UnlockedNoteIds: [],
            UnlockedLocations: [],
            EndingStates: evaluation.EndingStates,
            EvidenceStates: evaluation.EvidenceStates,
            TapeStates: evaluation.TapeStates,
            ActiveHazards: evaluation.ActiveHazards,
            MajorEvidenceDelivered: evaluation.MajorEvidenceDelivered,
            MajorEvidenceLost: evaluation.MajorEvidenceLost,
            MajorEvidenceRequired: index.EvidenceCatalog.MajorRequiredCount,
            MinorEvidenceDelivered: evaluation.MinorEvidenceDelivered,
            ArmoredCaseChoice: evaluation.ArmoredCaseChoice,
            IntelCenterLevel: level,
            FenceStanding: profile.FenceStanding,
            BtrStanding: profile.BtrStanding);
        return result with { StoryStatusVersion = Version(result) };
    }

    // Hash ordered, length-prefixed fields with SHA-256 so embedded separators and nulls stay distinct.
    private static string Version(StoryStatusResponseDto status)
    {
        var buffer = new StringBuilder();
        var ids = StringComparer.OrdinalIgnoreCase;
        void Add(string? value) => buffer.Append(value?.Length ?? -1).Append(':').Append(value);
        void Number(double value) => Add(value.ToString("R", CultureInfo.InvariantCulture));

        Add(status.StoryIndexVersion);
        Add(status.ProfileId);
        // The index fixes chapter order, objective targets and advisory text.
        foreach (var chapter in status.Chapters) Number(chapter.Status);
        foreach (var step in status.StepStatuses.Values.OrderBy(step => step.StepId, ids))
        {
            Add(step.StepId);
            Number(step.Status);
            foreach (var id in step.CompletedConditionIds) Add(id);
            buffer.Append('|');
            foreach (var (id, progress) in step.ConditionProgress.OrderBy(pair => pair.Key, ids))
            {
                Add(id);
                Number(progress.Current);
            }
            buffer.Append('|');
        }
        buffer.Append('|');
        foreach (var (id, value) in status.Variables.OrderBy(pair => pair.Key, ids)) { Add(id); Number(value); }
        foreach (var states in new[] { status.CompletableItems, status.EvidenceStates, status.TapeStates })
        {
            buffer.Append('|');
            foreach (var (id, state) in states.OrderBy(pair => pair.Key, ids)) { Add(id); Add(state); }
        }
        buffer.Append('|');
        foreach (var id in status.UnlockedNoteIds) Add(id);
        buffer.Append('|');
        foreach (var id in status.UnlockedLocations) Add(id);
        buffer.Append('|');
        foreach (var ending in status.EndingStates)
        {
            Add(ending.State);
            foreach (var reason in ending.Reasons) Add(reason);
            buffer.Append('|');
        }
        foreach (var hazard in status.ActiveHazards) { Add(hazard.HazardId); Add(hazard.StepId); Add(hazard.RelatedSideTaskId); }
        Add(status.ArmoredCaseChoice);
        Number(status.IntelCenterLevel);
        Number(status.FenceStanding);
        Number(status.BtrStanding);
        return Sha256Hex.Compute(buffer.ToString());
    }
}
