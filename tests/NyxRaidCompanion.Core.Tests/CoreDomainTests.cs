using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Localization;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using Xunit;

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

        Assert.Throws<QuestDataBoundsException>(() => ConditionIdResolver.Resolve(doc.RootElement, "FindItem"));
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
        Assert.Equal(new QuestNumericComparisonDto(">=", 60), requirement.Durability);
        Assert.Equal(new QuestNumericComparisonDto(">=", 47), requirement.Ergonomics);
        Assert.Equal(new QuestNumericComparisonDto("<=", 850), requirement.Recoil);
        Assert.Equal(new QuestNumericComparisonDto(">=", 5), requirement.MagazineCapacity);
        Assert.Equal(new QuestNumericComparisonDto("<=", 4), requirement.Width);
        Assert.Equal(new QuestNumericComparisonDto("<=", 1), requirement.Height);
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

public sealed class QuestStatusDeriverTests
{
    private static readonly IReadOnlyCollection<string> CompletedVisitConditionIds = new[] { "condition-visit" };
    private static readonly IReadOnlyCollection<string> CompletedHandoverConditionIds = new[] { "condition-hand" };

    [Fact]
    public void AppliesStartedProgress()
    {
        var projection = ProjectionWithSingleObjective("quest-a", "quest-a.kill", "condition-kill", "Kills", 5);
        var result = QuestStatusDeriver.Derive(
            projection,
            apiVersion: "1.0.0",
            statusVersion: "status-a",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<QuestStatusTraderInfoDto>(),
            questStatusById: new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = QuestStatus.Started
            },
            completedConditionIdsByQuestId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-kill"] = 2
            });

        var objective = result.Quests.Single().Objectives.Single();
        Assert.Equal(ObjectiveProgressState.InProgress, objective.State);
        Assert.NotNull(objective.Progress);
        Assert.Equal(2, objective.Progress!.Current);
        Assert.Equal(5, objective.Progress.Required);
        Assert.Equal(40, objective.Progress.Percent);
    }

    [Fact]
    public void SupportsFixtureProjections()
    {
        var projection = JsonSerializer.Deserialize<QuestStatusProjection>(
            TestData.ReadFixture("status-projection.small.json"),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(projection);

        var result = QuestStatusDeriver.Derive(
            projection!,
            apiVersion: "1.0.0",
            statusVersion: "status-fixture",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<QuestStatusTraderInfoDto>(),
            questStatusById: new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = QuestStatus.Started
            },
            completedConditionIdsByQuestId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-kill"] = 5
            });

        var objective = result.Quests.Single().Objectives.Single();
        Assert.Equal(ObjectiveProgressState.Complete, objective.State);
        Assert.Equal(100, objective.Progress!.Percent);
    }

    [Fact]
    public void AppliesCompletedConditionIds()
    {
        var projection = ProjectionWithSingleObjective("quest-a", "quest-a.visit", "condition-visit", "VisitPlace", 0);
        var result = QuestStatusDeriver.Derive(
            projection,
            apiVersion: "1.0.0",
            statusVersion: "status-a",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<QuestStatusTraderInfoDto>(),
            questStatusById: new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = QuestStatus.Locked
            },
            completedConditionIdsByQuestId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = CompletedVisitConditionIds
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(ObjectiveProgressState.Complete, result.Quests.Single().Objectives.Single().State);
    }

    [Fact]
    public void PairsFindAndHandoverObjectives()
    {
        var projection = new QuestStatusProjection(
            IndexVersion: "index-a",
            Quests: new[]
            {
                new QuestStatusProjectionQuest(
                    QuestId: "quest-a",
                    Objectives: new[]
                    {
                        new QuestStatusProjectionObjective("quest-a.find", "condition-find", "FindItem", 3),
                        new QuestStatusProjectionObjective("quest-a.find.handover", "condition-hand", "HandoverItem", 3)
                    })
            },
            QuestCount: 1,
            ObjectiveCount: 2);

        var result = QuestStatusDeriver.Derive(
            projection,
            apiVersion: "1.0.0",
            statusVersion: "status-a",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<QuestStatusTraderInfoDto>(),
            questStatusById: new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = QuestStatus.Started
            },
            completedConditionIdsByQuestId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = CompletedHandoverConditionIds
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-find"] = 1,
                ["condition-hand"] = 3
            });

        var objectives = result.Quests.Single().Objectives;
        var find = objectives.Single(o => o.ConditionId == "condition-find");
        var handover = objectives.Single(o => o.ConditionId == "condition-hand");

        Assert.Equal(ObjectiveProgressState.Complete, find.State);
        Assert.Null(find.Progress);
        Assert.Equal(ObjectiveProgressState.Complete, handover.State);
    }

    private static QuestStatusProjection ProjectionWithSingleObjective(
        string questId,
        string objectiveId,
        string conditionId,
        string questType,
        int requiredCount)
        => new(
            IndexVersion: "index-a",
            Quests: new[]
            {
                new QuestStatusProjectionQuest(
                    QuestId: questId,
                    Objectives: new[]
                    {
                        new QuestStatusProjectionObjective(objectiveId, conditionId, questType, requiredCount)
                    })
            },
            QuestCount: 1,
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
