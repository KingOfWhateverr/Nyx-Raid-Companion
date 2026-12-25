using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Localization;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using Xunit;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Core.Tests;

public sealed class ConditionIdResolverTests
{
    [Fact]
    public void PreservesRawConditionIds()
    {
        using var doc = JsonDocument.Parse("""
            {
              "id": "  5967379186f77463860dadd6  ",
              "conditionType": "Kills"
            }
            """);

        var resolved = ConditionIdResolver.Resolve(doc.RootElement, "Kills");

        Assert.Equal("5967379186f77463860dadd6", resolved.ConditionId);
        Assert.Equal(ConditionIdResolver.IdSource.Id, resolved.Source);
        Assert.False(resolved.IsSynthetic);
    }

    [Fact]
    public void SupportsFallbackIdShapes()
    {
        using var mongoDoc = JsonDocument.Parse("""
            {
              "_id": "mongo-condition",
              "conditionType": "FindItem"
            }
            """);
        var fromMongo = ConditionIdResolver.Resolve(mongoDoc.RootElement, "FindItem");
        Assert.Equal("mongo-condition", fromMongo.ConditionId);
        Assert.Equal(ConditionIdResolver.IdSource.MongoId, fromMongo.Source);

        using var typedDoc = JsonDocument.Parse("""
            {
              "conditionType": "Skill",
              "skill": {
                "id": "typed-skill-condition"
              }
            }
            """);
        var fromTyped = ConditionIdResolver.Resolve(typedDoc.RootElement, "Skill");
        Assert.Equal("typed-skill-condition", fromTyped.ConditionId);
        Assert.Equal(ConditionIdResolver.IdSource.TypedSubId, fromTyped.Source);

        using var counterDoc = JsonDocument.Parse("""
            {
              "conditionType": "CounterCreator",
              "counter": {
                "id": "counter-condition"
              }
            }
            """);
        var fromCounter = ConditionIdResolver.Resolve(counterDoc.RootElement, "CounterCreator");
        Assert.Equal("counter-condition", fromCounter.ConditionId);
        Assert.Equal(ConditionIdResolver.IdSource.CounterId, fromCounter.Source);
    }

    [Fact]
    public void FailsWhenIdsAreMissing()
    {
        using var doc = JsonDocument.Parse("""
            {
              "conditionType": "FindItem",
              "target": ["tpl-a"],
              "value": 1
            }
            """);

        Assert.Throws<TaskDataBoundsException>(() => ConditionIdResolver.Resolve(doc.RootElement, "FindItem"));
    }
}

public sealed class ConditionFlattenerTests
{
    [Fact]
    public void KeepsCounterCreatorHints()
    {
        using var doc = JsonDocument.Parse(TestData.ReadFixture("condition-countercreator-kills.json"));
        var roots = doc.RootElement.EnumerateArray().ToList();
        var unknownTypes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var objectives = ConditionFlattener.BuildObjectives(roots, unknownTypes);

        Assert.Single(objectives);
        Assert.Equal("root-kill", objectives[0].RootConditionId);
        Assert.Single(objectives[0].Leaves);

        var leaf = objectives[0].Leaves[0];
        Assert.Equal("root-kill", leaf.ConditionId);
        Assert.Equal("Kills", leaf.ConditionType);
        Assert.Equal<int?>(5, leaf.RequiredCount);
        Assert.Equal("bigmap", leaf.LocationId);
        Assert.Contains("pmcBot", leaf.BotRoles ?? Array.Empty<string>());
    }

    [Fact]
    public void PreservesWeaponAssemblySpecifications()
    {
        using var doc = JsonDocument.Parse("""
            [{
              "id": "gunsmith-condition",
              "conditionType": "WeaponAssembly",
              "target": ["weapon-tpl"],
              "containsItems": ["attachment-tpl"],
              "hasItemFromCategory": ["category-id"],
              "durability": { "compareMethod": ">=", "value": 60 },
              "ergonomics": { "compareMethod": ">=", "value": 47 },
              "recoil": { "compareMethod": "<=", "value": 850 },
              "magazineCapacity": { "compareMethod": ">=", "value": 5 },
              "width": { "compareMethod": "<=", "value": 4 },
              "height": { "compareMethod": "<=", "value": 1 }
            }]
            """);
        var roots = doc.RootElement.EnumerateArray().ToList();

        var objectives = ConditionFlattener.BuildObjectives(
            roots,
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var requirement = Assert.Single(Assert.Single(objectives).Leaves).WeaponAssembly;
        Assert.NotNull(requirement);
        Assert.Equal(["weapon-tpl"], requirement.TargetItemTpls);
        Assert.Equal(["attachment-tpl"], requirement.ContainsItemTpls);
        Assert.Equal(["category-id"], requirement.RequiredCategoryIds);
        Assert.Equal(new TaskNumericComparisonDto(">=", 60), requirement.Durability);
        Assert.Equal(new TaskNumericComparisonDto(">=", 47), requirement.Ergonomics);
        Assert.Equal(new TaskNumericComparisonDto("<=", 850), requirement.Recoil);
        Assert.Equal(new TaskNumericComparisonDto(">=", 5), requirement.MagazineCapacity);
        Assert.Equal(new TaskNumericComparisonDto("<=", 4), requirement.Width);
        Assert.Equal(new TaskNumericComparisonDto("<=", 1), requirement.Height);
    }

    [Fact]
    public void PreservesMeaningfulItemHandInQualifiers()
    {
        using var doc = JsonDocument.Parse("""
            [{
              "id": "qualified-hand-in",
              "conditionType": "HandoverItem",
              "target": ["dogtag-tpl"],
              "value": 2,
              "onlyFoundInRaid": true,
              "dogtagLevel": 25,
              "minDurability": 10,
              "maxDurability": 75,
              "isEncoded": true
            }]
            """);

        var objectives = ConditionFlattener.BuildObjectives(
            doc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var requirement = Assert.Single(Assert.Single(Assert.Single(objectives).Leaves).RequiredItems!);
        Assert.True(requirement.FoundInRaid);
        Assert.Equal(25, requirement.DogtagLevel);
        Assert.Equal(10, requirement.MinDurability);
        Assert.Equal(75, requirement.MaxDurability);
        Assert.True(requirement.IsEncoded);
    }
}

public sealed class MapIdentityRegistryTests
{
    [Fact]
    public void ResolvesAliasesAndOrder()
    {
        Assert.Equal("bigmap", MapIdentityRegistry.TryResolveCanonicalId("Customs"));
        Assert.Equal("sandbox", MapIdentityRegistry.TryResolveCanonicalId("ground zero"));
        var labId = MapIdentityRegistry.TryResolveCanonicalId("5b0fc42d86f7744a585f9105");
        Assert.Equal("laboratory", labId);
        Assert.True(EnglishFallbacks.TryGetMapName(labId, out var labName));
        Assert.Equal("The Lab", labName);

        var sandboxId = MapIdentityRegistry.TryResolveCanonicalId("sandbox_high");
        Assert.Equal("sandbox", sandboxId);
        Assert.True(EnglishFallbacks.TryGetMapName(sandboxId, out var sandboxName));
        Assert.Equal("Ground Zero", sandboxName);
        Assert.Equal("Sandbox", MapIdentityRegistry.TryGetLocaleKey("sandbox"));
        Assert.True(MapIdentityRegistry.GetUiOrderIndex("customs") < MapIdentityRegistry.GetUiOrderIndex("woods"));
        Assert.Equal(int.MaxValue, MapIdentityRegistry.GetUiOrderIndex("not-a-map"));
    }
}

public sealed class TaskStatusDeriverTests
{
    private const string RespiratorTpl = "5aa7e276e5b5b000171d0647";
    private const string MedicalBloodsetTpl = "5b4335ba86f7744d2837a264";
    private const string CmsKitTpl = "5d02778e86f774203e7dedbe";
    private const string DefibrillatorTpl = "5c052e6986f7746b207bc3c9";

    [Fact]
    public void VitaminsPart2LeadingHandoverObjectivesPairForwardByMatchingItemTplWithoutCrossWiring()
    {
        const string vitaminsPart2Id = "5c112d7e86f7740d6f647486";
        var projection = new TaskStatusProjection(
            IndexVersion: "idx-vitamins-p2",
            Tasks:
            [
                new TaskStatusProjectionTask(
                    TaskId: vitaminsPart2Id,
                    Objectives:
                    [
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-respirator",
                            ConditionId: "cond-hand-respirator",
                            TaskType: "HandoverItem",
                            RequiredCount: 4,
                            TargetItemTpls: [RespiratorTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-bloodset",
                            ConditionId: "cond-hand-bloodset",
                            TaskType: "HandoverItem",
                            RequiredCount: 3,
                            TargetItemTpls: [MedicalBloodsetTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-find-respirator",
                            ConditionId: "cond-find-respirator",
                            TaskType: "FindItem",
                            RequiredCount: 4,
                            TargetItemTpls: [RespiratorTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-find-bloodset",
                            ConditionId: "cond-find-bloodset",
                            TaskType: "FindItem",
                            RequiredCount: 3,
                            TargetItemTpls: [MedicalBloodsetTpl]),
                    ]),
            ],
            TaskCount: 1,
            ObjectiveCount: 4);

        var derived = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-vitamins-1",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "pmc-1",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 24,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [vitaminsPart2Id] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [vitaminsPart2Id] = ["cond-hand-respirator"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var objectives = Assert.Single(derived.Tasks).Objectives;
        Assert.Equal(4, objectives.Count);

        // [0] Handover 4 Respirators is Complete (4/4)
        Assert.Equal(ObjectiveProgressState.Complete, objectives[0].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), objectives[0].Quantity);

        // [1] Handover 3 Medical Bloodsets remains InProgress (0/3)
        Assert.Equal(ObjectiveProgressState.InProgress, objectives[1].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 3), objectives[1].Quantity);

        // [2] Forward FindItem 4 Respirators pairs with [0] HandoverItem via RespiratorTpl -> Complete (4/4, Progress = null)
        Assert.Equal(ObjectiveProgressState.Complete, objectives[2].State);
        Assert.Null(objectives[2].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), objectives[2].Quantity);

        // [3] Forward FindItem 3 Medical Bloodsets pairs with [1] HandoverItem -> InProgress (0/3, Progress = null)
        Assert.Equal(ObjectiveProgressState.InProgress, objectives[3].State);
        Assert.Null(objectives[3].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 3), objectives[3].Quantity);
    }

    [Fact]
    public void AmbulanceLeadingUnpairedHandoverDoesNotStealForwardFindItemForDifferentTpl()
    {
        const string ambulanceId = "5d25e2c386f77443e7549029";
        var projection = new TaskStatusProjection(
            IndexVersion: "idx-ambulance",
            Tasks:
            [
                new TaskStatusProjectionTask(
                    TaskId: ambulanceId,
                    Objectives:
                    [
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-cms",
                            ConditionId: "cond-hand-cms",
                            TaskType: "HandoverItem",
                            RequiredCount: 2,
                            TargetItemTpls: [CmsKitTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-defib",
                            ConditionId: "cond-hand-defib",
                            TaskType: "HandoverItem",
                            RequiredCount: 1,
                            TargetItemTpls: [DefibrillatorTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-find-defib",
                            ConditionId: "cond-find-defib",
                            TaskType: "FindItem",
                            RequiredCount: 1,
                            TargetItemTpls: [DefibrillatorTpl]),
                    ]),
            ],
            TaskCount: 1,
            ObjectiveCount: 3);

        // Completing only Handover CMS kits (index 0) must NOT mark Find Defibrillator (index 2) Complete.
        var afterCmsOnly = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-ambulance-1",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "pmc-1",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 30,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [ambulanceId] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [ambulanceId] = ["cond-hand-cms"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var cmsOnlyObjectives = Assert.Single(afterCmsOnly.Tasks).Objectives;
        Assert.Equal(ObjectiveProgressState.Complete, cmsOnlyObjectives[0].State);
        Assert.Equal(ObjectiveProgressState.InProgress, cmsOnlyObjectives[1].State);
        Assert.Equal(ObjectiveProgressState.InProgress, cmsOnlyObjectives[2].State);
        Assert.Null(cmsOnlyObjectives[2].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 1), cmsOnlyObjectives[2].Quantity);

        // Completing Handover Defibrillator (index 1) promotes forward Find Defibrillator (index 2) to Complete.
        var afterDefibHandover = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-ambulance-2",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "pmc-1",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 30,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [ambulanceId] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [ambulanceId] = ["cond-hand-cms", "cond-hand-defib"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var defibObjectives = Assert.Single(afterDefibHandover.Tasks).Objectives;
        Assert.Equal(ObjectiveProgressState.Complete, defibObjectives[2].State);
        Assert.Null(defibObjectives[2].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(1, 1), defibObjectives[2].Quantity);
    }

    private static readonly IReadOnlyCollection<string> CompletedVisitConditionIds = new[] { "condition-visit" };
    private static readonly IReadOnlyCollection<string> CompletedHandoverConditionIds = new[] { "condition-hand" };

    [Fact]
    public void AppliesStartedProgress()
    {
        var projection = ProjectionWithSingleObjective("task-a", "task-a.kill", "condition-kill", "Kills", 5);
        var result = TaskStatusDeriver.Derive(
            projection,
            apiVersion: "1.1.0",
            statusVersion: "status-a",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<TaskStatusTraderInfoDto>(),
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = TaskStatus.Started
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-kill"] = 2
            });

        var objective = result.Tasks.Single().Objectives.Single();
        Assert.Equal(ObjectiveProgressState.InProgress, objective.State);
        Assert.NotNull(objective.Progress);
        Assert.Equal(2, objective.Progress!.Current);
        Assert.Equal(5, objective.Progress.Required);
        Assert.Equal(40, objective.Progress.Percent);
    }

    [Fact]
    public void SupportsFixtureProjections()
    {
        var projection = JsonSerializer.Deserialize<TaskStatusProjection>(
            TestData.ReadFixture("status-projection.small.json"),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(projection);

        var result = TaskStatusDeriver.Derive(
            projection!,
            apiVersion: "1.1.0",
            statusVersion: "status-fixture",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<TaskStatusTraderInfoDto>(),
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = TaskStatus.Started
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-kill"] = 5
            });

        var objective = result.Tasks.Single().Objectives.Single();
        Assert.Equal(ObjectiveProgressState.Complete, objective.State);
        Assert.Equal(100, objective.Progress!.Percent);
    }

    [Fact]
    public void AppliesCompletedConditionIds()
    {
        var projection = ProjectionWithSingleObjective("task-a", "task-a.visit", "condition-visit", "VisitPlace", 0);
        var result = TaskStatusDeriver.Derive(
            projection,
            apiVersion: "1.1.0",
            statusVersion: "status-a",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<TaskStatusTraderInfoDto>(),
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = TaskStatus.Locked
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = CompletedVisitConditionIds
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(ObjectiveProgressState.Complete, result.Tasks.Single().Objectives.Single().State);
    }

    [Fact]
    public void PairsFindAndHandoverObjectives()
    {
        var projection = new TaskStatusProjection(
            IndexVersion: "index-a",
            Tasks: new[]
            {
                new TaskStatusProjectionTask(
                    TaskId: "task-a",
                    Objectives: new[]
                    {
                        new TaskStatusProjectionObjective("task-a.find", "condition-find", "FindItem", 3),
                        new TaskStatusProjectionObjective("task-a.find.handover", "condition-hand", "HandoverItem", 3)
                    })
            },
            TaskCount: 1,
            ObjectiveCount: 2);

        var result = TaskStatusDeriver.Derive(
            projection,
            apiVersion: "1.1.0",
            statusVersion: "status-a",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<TaskStatusTraderInfoDto>(),
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = TaskStatus.Started
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = CompletedHandoverConditionIds
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-find"] = 1,
                ["condition-hand"] = 3
            });

        var objectives = result.Tasks.Single().Objectives;
        var find = objectives.Single(o => o.ConditionId == "condition-find");
        var handover = objectives.Single(o => o.ConditionId == "condition-hand");

        Assert.Equal(ObjectiveProgressState.Complete, find.State);
        Assert.Null(find.Progress);
        Assert.Equal(ObjectiveProgressState.Complete, handover.State);
    }

    [Theory]
    [InlineData("Continue exploring the icebreaker", true, "icebreaker")]
    [InlineData("Arrive at Icebreaker", true, "icebreaker")]
    [InlineData("Eliminate any target on the icebreaker", true, "icebreaker")]
    [InlineData("Break the ice with Prapor", false, "")]
    public void MapLocaleTextMatcherResolvesIcebreakerCaseInsensitively(string text, bool expectedMatch, string expectedMapId)
    {
        var matched = MapLocaleTextMatcher.TryMatchSingleCanonicalMap(text, out var mapId);
        Assert.Equal(expectedMatch, matched);
        Assert.Equal(expectedMapId, mapId);
    }

    private static TaskStatusProjection ProjectionWithSingleObjective(
        string taskId,
        string objectiveId,
        string conditionId,
        string taskType,
        int requiredCount)
        => new(
            IndexVersion: "index-a",
            Tasks: new[]
            {
                new TaskStatusProjectionTask(
                    TaskId: taskId,
                    Objectives: new[]
                    {
                        new TaskStatusProjectionObjective(objectiveId, conditionId, taskType, requiredCount)
                    })
            },
            TaskCount: 1,
            ObjectiveCount: 1);
}

internal static class TestData
{
    public static string ReadFixture(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "fixtures", name);
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Fixture not found: {name}");
    }
}
