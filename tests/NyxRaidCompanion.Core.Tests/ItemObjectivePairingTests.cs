using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using Xunit;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Core.Tests;

public sealed class ItemObjectivePairingTests
{
    private const string CarBatteryTpl = "5733279d245977289b77ec24";
    private const string SparkPlugTpl = "590a3c0a86f774385a33c450";

    [Fact]
    public void CarRepairDisjointFindAndHandoverObjectivesPairByItemTplWithoutCrossWiring()
    {
        const string taskId = "59675d6c86f7740a842fc482";
        var projection = new TaskStatusProjection(
            IndexVersion: "idx-car-repair",
            Tasks:
            [
                new TaskStatusProjectionTask(
                    TaskId: taskId,
                    Objectives:
                    [
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-find-batteries",
                            ConditionId: "cond-find-batteries",
                            TaskType: "FindItem",
                            RequiredCount: 4,
                            TargetItemTpls: [CarBatteryTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-find-plugs",
                            ConditionId: "cond-find-plugs",
                            TaskType: "FindItem",
                            RequiredCount: 8,
                            TargetItemTpls: [SparkPlugTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-batteries",
                            ConditionId: "cond-hand-batteries",
                            TaskType: "HandoverItem",
                            RequiredCount: 4,
                            TargetItemTpls: [CarBatteryTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-plugs",
                            ConditionId: "cond-hand-plugs",
                            TaskType: "HandoverItem",
                            RequiredCount: 8,
                            TargetItemTpls: [SparkPlugTpl]),
                    ]),
            ],
            TaskCount: 1,
            ObjectiveCount: 4);

        var response = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-v1",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "pmc-1",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 20,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [taskId] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [taskId] = ["cond-find-batteries", "cond-hand-batteries"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var objectives = Assert.Single(response.Tasks).Objectives;
        Assert.Equal(4, objectives.Count);

        // [0] Find 4 Batteries stays Complete (4/4)
        Assert.Equal(ObjectiveProgressState.Complete, objectives[0].State);
        Assert.Null(objectives[0].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), objectives[0].Quantity);

        // [1] Find 8 Spark Plugs stays InProgress (0/8), NOT cross-wired to Hand in 4 Batteries
        Assert.Equal(ObjectiveProgressState.InProgress, objectives[1].State);
        Assert.Null(objectives[1].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 8), objectives[1].Quantity);

        // [2] Hand in 4 Batteries is Complete (4/4)
        Assert.Equal(ObjectiveProgressState.Complete, objectives[2].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), objectives[2].Quantity);

        // [3] Hand in 8 Spark Plugs is InProgress (0/8)
        Assert.Equal(ObjectiveProgressState.InProgress, objectives[3].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 8), objectives[3].Quantity);

        // Even if only Hand in 4 Batteries is marked complete in profile conditions,
        // it promotes Find 4 Batteries (4/4) without touching Find 8 Spark Plugs (0/8).
        var handoverOnlyResponse = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-v2",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "pmc-1",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 20,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [taskId] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [taskId] = ["cond-hand-batteries"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var handoverOnlyObjectives = Assert.Single(handoverOnlyResponse.Tasks).Objectives;
        Assert.Equal(ObjectiveProgressState.Complete, handoverOnlyObjectives[0].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), handoverOnlyObjectives[0].Quantity);
        Assert.Equal(ObjectiveProgressState.InProgress, handoverOnlyObjectives[1].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 8), handoverOnlyObjectives[1].Quantity);
    }
}
