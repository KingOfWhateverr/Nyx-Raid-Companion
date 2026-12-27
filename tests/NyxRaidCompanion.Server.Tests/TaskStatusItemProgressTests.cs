using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using NyxRaidCompanion.Server.Status;
using Xunit;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskStatusItemProgressTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string CarBatteryTpl = "5733279d245977289b77ec24";
    private const string SparkPlugTpl = "590a3c0a86f774385a33c450";

    [Fact]
    public void TaskStatusVersionCacheForwardsTargetItemTplsForCarRepairDisjointPairing()
    {
        const string carRepairId = "59675d6c86f7740a842fc482";
        var tree = new TaskTreeIndexResponseDto(
            ApiVersion: "1.1.0",
            IndexVersion: "idx-car-repair-tree",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new TaskTreeIndexStatsDto(1, 1, 4, 0),
            Traders:
            [
                new TaskTreeTraderDto(
                    TraderId: PraporId,
                    Name: "Therapist",
                    Tasks:
                    [
                        CreateTreeTask(
                            carRepairId,
                            objectives:
                            [
                                CreateItemNode(carRepairId, "obj-0", "c-find-batt", "FindItem", CarBatteryTpl, 4),
                                CreateItemNode(carRepairId, "obj-1", "c-find-plug", "FindItem", SparkPlugTpl, 8),
                                CreateItemNode(carRepairId, "obj-2", "c-hand-batt", "HandoverItem", CarBatteryTpl, 4),
                                CreateItemNode(carRepairId, "obj-3", "c-hand-plug", "HandoverItem", SparkPlugTpl, 8),
                            ]),
                    ]),
            ]);

        var projection = new TaskStatusVersionCache().GetOrCreateProjection(tree);
        var derived = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "sv-1",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: ProfileAId,
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 25,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [carRepairId] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [carRepairId] = ["c-find-batt", "c-hand-batt"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var objectives = Assert.Single(derived.Tasks).Objectives;
        Assert.Equal(ObjectiveProgressState.Complete, objectives[0].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), objectives[0].Quantity);
        Assert.Equal(ObjectiveProgressState.InProgress, objectives[1].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 8), objectives[1].Quantity);
    }

    private static TaskConditionNodeDto CreateItemNode(
        string taskId,
        string objectiveId,
        string conditionId,
        string taskType,
        string itemTpl,
        int quantity)
        => new(
            ObjectiveId: objectiveId,
            ConditionId: conditionId,
            RootConditionId: conditionId,
            TaskId: taskId,
            Map: new MapRefDto("any", "Any Location", MapSource.RuleBased),
            TaskType: taskType,
            TargetTaskId: null,
            ConditionText: $"{taskType} {quantity}x {itemTpl}",
            RequiredCount: quantity,
            RequiredItems:
            [
                new TaskItemRequirementDto(
                    TargetItemTpls: [itemTpl],
                    TargetItemLabels: [itemTpl],
                    Quantity: quantity,
                    FoundInRaid: true,
                    TargetMatch: "Exact"),
            ],
            CompletionState: "Unknown",
            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: []);

    private static TaskBranchDto CreateTreeTask(string taskId, IReadOnlyList<TaskConditionNodeDto> objectives)
        => new(
            TaskId: taskId,
            TaskName: taskId,
            Title: "Car Repair",
            TraderId: PraporId,
            MinLevel: 1,
            RequiredSide: "any",
            PrerequisiteTaskIds: [],
            StartRequirements: [],
            StartingItems: [],
            Rewards: [],
            FailRewards: [],
            CompletionState: "Unknown",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: [],
            LinkedOtherTraderTasks: [],
            Objectives: objectives,
            FailConditions: [],
            FailRules: []);
}
